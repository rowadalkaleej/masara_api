using BuildingBlocks;
using BuildingBlocks.Messaging;
using SharedKernel;
using Students.Application.Features.Students;
using Students.Contracts.Erasure;
using Students.Domain.Erasure;
using Students.Domain.Students;

namespace Students.Application.Features.Erasure;

/// <summary>What the two ways to erase a student share: the approval of a request, and the end of a period.</summary>
internal sealed class ErasureWrites(ICommandHandler<EraseStudentCommand, StudentErased> erase, ICurrentUser currentUser)
{
    /// <summary>The command itself refuses a student who is Active or on hold.</summary>
    public async Task<Result<ErasedStudent>> EraseAsync(Student student, StudentKeeping keeping, ErasureParts parts, ErasureReason reason, CancellationToken ct)
    {
        Result<StudentErased> erased = await erase.HandleAsync(new EraseStudentCommand(student.Id, parts, reason, currentUser.UserId), ct);
        return erased.IsFailure
            ? erased.Error
            : new ErasedStudent(student.Id, NamesOf(parts), erased.Value!.ErasedAt, parts.HasFlag(ErasureParts.Medical) ? null : keeping.Until.Medical,
                BackupExpiresOn(keeping.Today), [.. erased.Value.Recipients.Select(r => new RecipientItem(r.Kind.ToString(), r.Name, r.NameEn))]);
    }

    public static DateOnly BackupExpiresOn(DateOnly erasedOn) => erasedOn.AddDays(KeptUntil.BackupDays);

    public static IReadOnlyList<string> NamesOf(ErasureParts parts) =>
        [.. new[] { ErasureParts.Rest, ErasureParts.Medical }.Where(p => parts.HasFlag(p)).Select(p => p.ToString())];

    /// <summary>For a validator: at least one part, and each by its own name.</summary>
    public static bool AreParts(IReadOnlyList<string>? names) => names is { Count: > 0 } && names.All(n => TryRead(n, out _));

    /// <summary>Whether what goes now is what was confirmed. A period can end, or a setting change, between the page and the confirmation.</summary>
    public static bool AreConfirmed(ErasureParts parts, IReadOnlyList<string>? names) =>
        (names ?? []).Aggregate(default(ErasureParts), (all, n) => TryRead(n, out ErasureParts part) ? all | part : all) == parts;

    private static bool TryRead(string? name, out ErasureParts part) => StudentMapping.TryParse(name, out part) && part is ErasureParts.Rest or ErasureParts.Medical;
}
