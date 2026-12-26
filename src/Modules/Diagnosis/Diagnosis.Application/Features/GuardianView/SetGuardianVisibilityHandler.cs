using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using Diagnosis.Contracts;
using Diagnosis.Contracts.GuardianView;
using Diagnosis.Domain;
using Diagnosis.Domain.GuardianView;
using Diagnosis.Infrastructure.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Diagnosis.Application.Features.GuardianView;

internal sealed class SetGuardianVisibilityValidator : AbstractValidator<SetGuardianVisibilityCommand>
{
    public SetGuardianVisibilityValidator() => RuleFor(c => c.IsHidden).NotNull();
}

/// <summary>Hides a part from the guardians or shows it again, in whatever state it is. The part itself is not written, so
/// nobody who has it open is in conflict. The guardians are told of what is shown only when they see it now, and of the parent
/// items in it when they are asked them now and nobody answered.</summary>
internal sealed class SetGuardianVisibilityHandler(DiagnosisDbContext db, DiagnosisAccess access, IGuardianVisibility visibility, TimeProvider clock)
    : ICommandHandler<SetGuardianVisibilityCommand>
{
    /// <param name="EducationalDiagnosisId">Null for a medical part.</param>
    /// <param name="MedicalDiagnosisId">Null for an educational one.</param>
    private sealed record Place(Guid StudentId, Guid? EducationalDiagnosisId, Guid? MedicalDiagnosisId);

    public async Task<Result> HandleAsync(SetGuardianVisibilityCommand command, CancellationToken ct = default)
    {
        if (await PlaceOfAsync(command.Part, command.Id, ct) is not { } place)
        {
            return NotFound(command.Part);
        }

        MedicalRights may = await access.ToMedicalDiagnosesAsync(place.StudentId, ct);
        if (may.Access == StudentAccess.None || command.Part == DiagnosisPart.MedicalFile && !may.MayOpenFiles)
        {
            return NotFound(command.Part);
        }

        if (may.Access != StudentAccess.Change)
        {
            return DiagnosisErrors.VisibilitySupervisorOnly;
        }

        // One after the other, and not beside the approval, which tells the guardians too.
        await (place.EducationalDiagnosisId is { } diagnosisId
            ? db.LockDiagnosisAsync(diagnosisId, ct) : db.LockMedicalDiagnosisAsync(place.MedicalDiagnosisId!.Value, ct));
        HiddenPart? hidden = await db.HiddenOf([command.Id]).SingleOrDefaultAsync(ct);
        if (command.IsHidden == hidden is not null)
        {
            return Result.Success();
        }

        DateTimeOffset now = clock.GetUtcNow();
        if (hidden is null)
        {
            db.HiddenParts.Add(Hide(command.Part, command.Id, access.UserId, now));
            await db.SaveChangesAsync(ct);

            // A guardian who has items of the section open to answer gets a conflict, as when they are no longer chosen.
            if (command.Part == DiagnosisPart.Section
                && await db.ParentItemsRequests.SingleOrDefaultAsync(r => r.Items.Any(
                    i => i.IsChosen && db.SectionItems.Any(s => s.Id == i.SectionItemId && s.SectionId == command.Id)), ct) is { } parentItems)
            {
                await db.RenewVersionAsync(parentItems, ct);
            }

            return Result.Success();
        }

        hidden.Show(access.UserId, now);
        await db.SaveChangesAsync(ct);
        if ((await visibility.GetShownAsync([command.Id], ct)).Count > 0)
        {
            db.Outbox().Enqueue(new HiddenPartShown(Guid.CreateVersion7(), now, command.Id, place.StudentId, place.EducationalDiagnosisId, access.UserId));
            await db.SaveChangesAsync(ct);
        }

        // A section or a diagnosis; of a diagnosis every item was hidden until now.
        if (place.EducationalDiagnosisId is { } shownIn
            && await db.AskedItems().AnyAsync(i => i.AnsweredBy == null && i.EducationalDiagnosisId == shownIn
                && (command.Id == shownIn || db.SectionItems.Any(s => s.Id == i.SectionItemId && s.SectionId == command.Id)), ct))
        {
            db.Outbox().Enqueue(new GuardiansAskedQuestions(Guid.CreateVersion7(), now, shownIn, place.StudentId, access.UserId));
            await db.SaveChangesAsync(ct);
        }

        return Result.Success();
    }

    private Task<Place?> PlaceOfAsync(DiagnosisPart part, Guid id, CancellationToken ct) => (part switch
    {
        DiagnosisPart.MedicalDiagnosis => db.MedicalDiagnoses.Where(d => d.Id == id).Select(d => new Place(d.StudentId, null, d.Id)),
        DiagnosisPart.MedicalFile => db.MedicalFiles.Where(f => f.Id == id)
            .Join(db.MedicalDiagnoses, f => f.MedicalDiagnosisId, d => d.Id, (_, d) => new Place(d.StudentId, null, d.Id)),
        DiagnosisPart.EducationalDiagnosis => db.EducationalDiagnoses.Where(d => d.Id == id).Select(d => new Place(d.StudentId, d.Id, null)),
        _ => db.Sections.Where(s => s.Id == id)
            .Join(db.EducationalDiagnoses, s => s.EducationalDiagnosisId, d => d.Id, (_, d) => new Place(d.StudentId, d.Id, null)),
    }).SingleOrDefaultAsync(ct);

    private static HiddenPart Hide(DiagnosisPart part, Guid id, Guid by, DateTimeOffset now) => part switch
    {
        DiagnosisPart.MedicalDiagnosis => HiddenPart.MedicalDiagnosis(id, by, now),
        DiagnosisPart.MedicalFile => HiddenPart.MedicalFile(id, by, now),
        DiagnosisPart.EducationalDiagnosis => HiddenPart.EducationalDiagnosis(id, by, now),
        _ => HiddenPart.Section(id, by, now),
    };

    private static Error NotFound(DiagnosisPart part) => part switch
    {
        DiagnosisPart.MedicalDiagnosis => DiagnosisErrors.MedicalDiagnosisNotFound,
        DiagnosisPart.MedicalFile => DiagnosisErrors.MedicalFileNotFound,
        DiagnosisPart.EducationalDiagnosis => DiagnosisErrors.DiagnosisNotFound,
        _ => DiagnosisErrors.SectionNotFound,
    };
}
