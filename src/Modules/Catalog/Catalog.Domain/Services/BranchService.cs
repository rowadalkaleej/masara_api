using SharedKernel;

namespace Catalog.Domain.Services;

internal enum ServiceKind
{
    AssessmentType = 0,
    PlanType = 1,
    InterventionType = 2,
    Specialization = 3,
    AssistiveToolCategory = 4,
    AssistiveTool = 5,
}

internal enum ServiceStatus
{
    Available = 0,
    TemporarilyUnavailable = 1,
    Discontinued = 2,
}

/// <summary>A specialized service a branch offers (BR-SEC-015). Declaring it verifies no staff or capacity
/// (FR-SEC-152); an unavailable one never blocks recording a student need (v2:BR-030). Never deleted.</summary>
internal sealed class BranchService : IAuditable
{
    private BranchService()
    {
    }

    public Guid Id { get; private set; }
    public Guid BranchId { get; private set; }
    public ServiceKind Kind { get; private set; }
    public Guid DefinitionId { get; private set; }
    public ServiceStatus Status { get; private set; }
    public DateOnly? UnavailableUntil { get; private set; }
    public string? NoteAr { get; private set; }
    public string? NoteEn { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public Guid? UpdatedBy { get; private set; }
    public uint Version { get; private set; }

    internal static BranchService Create(Guid branchId, ServiceKind kind, Guid definitionId) => new()
    {
        Id = Guid.CreateVersion7(),
        BranchId = branchId,
        Kind = kind,
        DefinitionId = definitionId,
    };

    internal void Set(ServiceStatus status, DateOnly? until, string? noteAr, string? noteEn, DateTimeOffset now, Guid? by)
    {
        Status = status;
        UnavailableUntil = status == ServiceStatus.TemporarilyUnavailable ? until : null;
        NoteAr = string.IsNullOrWhiteSpace(noteAr) ? null : noteAr.Trim();
        NoteEn = string.IsNullOrWhiteSpace(noteEn) ? null : noteEn.Trim();
        UpdatedAt = now;
        UpdatedBy = by;
    }
}

internal static class CatalogErrors
{
    public static readonly Error ServiceDefinitionInvalid = Error.BadRequest("catalog.branch_services.definition_invalid", "The definition does not exist or is not of that kind.");
    public static readonly Error ServiceDefinitionInactive = Error.BadRequest("catalog.branch_services.definition_inactive", "Only active definitions can be selected.");
}
