using Identity.Domain.Access;
using SharedKernel;

namespace Identity.Domain.Roles;

/// <summary>
/// A named set of permissions (BR-IAM-003, BR-IAM-004). Never deleted, only deactivated: a deactivated
/// role keeps its assignments for history but grants nothing. <see cref="Level"/> is fixed at creation and
/// limits which permissions the role may hold (checked against the catalog by the handlers, since the
/// catalog is not domain data). System roles are seeded; release 1's custom roles belong to the organization
/// (decision D5).
/// </summary>
internal sealed class Role : IAuditable
{
    public const int NameMaxLength = 100;
    public const int DescriptionMaxLength = 500;

    private readonly List<RolePermission> permissions = [];

    // EF Core.
    private Role()
    {
    }

    public Guid Id { get; private set; }
    public string NameAr { get; private set; } = string.Empty;
    public string NameEn { get; private set; } = string.Empty;
    public string NormalizedName { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public ScopeType Level { get; private set; }
    public bool IsSystem { get; private set; }

    /// <summary>The seeded role key (<c>platform_admin</c>, …) for system roles; null for custom ones.</summary>
    public string? SystemKey { get; private set; }

    public bool IsActive { get; private set; }
    public DateTimeOffset? DeactivatedAt { get; private set; }
    public Guid? DeactivatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }

    /// <summary>When the permission set last changed. Writing it also moves <see cref="Version"/>, so two
    /// administrators editing the same role's permissions cannot silently overwrite each other.</summary>
    public DateTimeOffset? PermissionsUpdatedAt { get; private set; }

    /// <summary>PostgreSQL <c>xmin</c>; the API's <c>version</c>.</summary>
    public uint Version { get; private set; }

    public IReadOnlyCollection<RolePermission> Permissions => permissions;

    public bool IsPlatformAdministrator => SystemKey == SystemRoleKeys.PlatformAdministrator;

    public bool IsOrganizationAdministrator => SystemKey == SystemRoleKeys.OrganizationAdministrator;

    /// <summary>Given and removed only by the Students module (students plan): never on the access screens.</summary>
    public bool IsSystemManaged => SystemKey == SystemRoleKeys.Parent;

    /// <summary>The branch Supervisor, given and removed with <c>identity.supervisors.appoint</c> instead of
    /// <c>identity.access.assign</c> (owner's decision, masara_docs issue 56): the Head Supervisor and the
    /// administrators appoint supervisors, a Branch Manager does not.</summary>
    public bool IsSpecialEducationSupervisor => SystemKey == SystemRoleKeys.SpecialEducationSupervisor;

    /// <summary>The Supervisor or the Head Supervisor: the only roles an administrator gives supervisor-only permissions.</summary>
    public bool IsSupervisorRole => IsSpecialEducationSupervisor || SystemKey == SystemRoleKeys.HeadSpecialEducationSupervisor;

    public static string Normalize(string nameEn) => nameEn.Trim().ToUpperInvariant();

    public static Role CreateSystem(string key, string nameAr, string nameEn, ScopeType level, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        SystemKey = key,
        NameAr = nameAr,
        NameEn = nameEn,
        NormalizedName = Normalize(nameEn),
        Level = level,
        IsSystem = true,
        IsActive = true,
        CreatedAt = now,
    };

    public static Role CreateCustom(
        string nameAr, string nameEn, string? description, ScopeType level, Guid? createdBy, DateTimeOffset now) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            NameAr = nameAr.Trim(),
            NameEn = nameEn.Trim(),
            NormalizedName = Normalize(nameEn),
            Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
            Level = level,
            IsSystem = false,
            IsActive = true,
            CreatedAt = now,
            CreatedBy = createdBy,
        };

    /// <summary>Custom roles only: system role names are fixed (they are translated by key in the UI and
    /// referred to by the BRD).</summary>
    public void Rename(string nameAr, string nameEn, string? description)
    {
        NameAr = nameAr.Trim();
        NameEn = nameEn.Trim();
        NormalizedName = Normalize(nameEn);
        Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
    }

    public IReadOnlySet<string> PermissionCodes => permissions.Select(p => p.PermissionCode).ToHashSet(StringComparer.Ordinal);

    /// <summary>Makes the role hold exactly <paramref name="codes"/>; returns what was added and removed.
    /// Each change is one <see cref="RolePermission"/> row, so the audit log keeps the full history.</summary>
    public PermissionDiff ReplacePermissions(IEnumerable<string> codes, DateTimeOffset? now = null)
    {
        HashSet<string> wanted = [.. codes.Select(c => c.Trim())];
        HashSet<string> current = [.. permissions.Select(p => p.PermissionCode)];

        List<string> removed = [.. current.Where(c => !wanted.Contains(c)).Order(StringComparer.Ordinal)];
        List<string> added = [.. wanted.Where(c => !current.Contains(c)).Order(StringComparer.Ordinal)];

        permissions.RemoveAll(p => removed.Contains(p.PermissionCode));
        permissions.AddRange(added.Select(code => new RolePermission(Id, code)));
        if (now is not null && (added.Count > 0 || removed.Count > 0))
        {
            PermissionsUpdatedAt = now;
        }

        return new PermissionDiff(added, removed);
    }

    public void Deactivate(Guid? by, DateTimeOffset now)
    {
        if (!IsActive)
        {
            return;
        }

        IsActive = false;
        DeactivatedAt = now;
        DeactivatedBy = by;
    }

    public void Activate()
    {
        IsActive = true;
        DeactivatedAt = null;
        DeactivatedBy = null;
    }
}

/// <summary>One permission held by a role. Auditable: an added code is a Create row, a removed one a
/// Delete row (BR-IAM-004 "changes to role permissions recorded").</summary>
internal sealed class RolePermission(Guid roleId, string permissionCode) : IAuditable
{
    public const int CodeMaxLength = 100;

    public Guid RoleId { get; private set; } = roleId;
    public string PermissionCode { get; private set; } = permissionCode;
}

internal sealed record PermissionDiff(IReadOnlyList<string> Added, IReadOnlyList<string> Removed)
{
    public bool IsEmpty => Added.Count == 0 && Removed.Count == 0;
}

/// <summary>The seeded roles.</summary>
internal static class SystemRoleKeys
{
    public const string PlatformAdministrator = "platform_admin";
    /// <summary>The organization administrator (مدير المدارس). The key keeps its first value: stored in data and used by the web app.</summary>
    public const string OrganizationAdministrator = "company_admin";
    public const string BranchManager = "branch_manager";
    public const string Teacher = "teacher";
    public const string Specialist = "specialist";
    public const string AdministrativeStaff = "administrative_staff";

    /// <summary>المشرف العام للتربية الخاصة: every branch. The key keeps its first value, from when this was the only
    /// supervisor role: whoever held it acted in every branch and still does (masara_docs issue 56).</summary>
    public const string HeadSpecialEducationSupervisor = "special_education_supervisor";

    /// <summary>مشرف التربية الخاصة: the branches where the user holds it.</summary>
    public const string SpecialEducationSupervisor = "branch_special_education_supervisor";

    public const string AcademicCoordinator = "academic_coordinator";

    /// <summary>ولي أمر (students plan): organization level, system-managed by the Students module.</summary>
    public const string Parent = "parent";
}

/// <summary>
/// A default permission the seeder has already granted to a system role. Each default is granted once: a code
/// added to a role's defaults in a later release reaches existing databases, and a default an administrator
/// later removes is not granted again. Bookkeeping only, so not audited (the grant itself is a
/// <see cref="RolePermission"/> row and is).
/// </summary>
internal sealed class SystemRoleDefaultGrant(Guid roleId, string permissionCode)
{
    public Guid RoleId { get; private set; } = roleId;
    public string PermissionCode { get; private set; } = permissionCode;
}
