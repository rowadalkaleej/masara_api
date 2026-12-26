using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using Diagnosis.Application.Features.MedicalDiagnoses;
using Diagnosis.Contracts.MedicalDiagnoses;
using Diagnosis.Contracts.Sections;
using Diagnosis.Domain;
using Diagnosis.Domain.MedicalDiagnoses;
using Diagnosis.Domain.Sections;
using Diagnosis.Infrastructure.Persistence;
using FluentValidation;
using SharedKernel;

namespace Diagnosis.Application.Features.Sections;

internal sealed class GetSectionHandler(SectionReads sections) : IQueryHandler<GetSectionQuery, SectionDetails>
{
    public async Task<Result<SectionDetails>> HandleAsync(GetSectionQuery query, CancellationToken ct = default)
    {
        Result<FoundSection> found = await sections.FindAsync(query.Id, ct);
        return found.IsFailure ? found.Error : await sections.DetailsAsync(found.Value!, ct);
    }
}

internal sealed class SaveSectionValidator : AbstractValidator<SaveSectionCommand>
{
    public SaveSectionValidator()
    {
        RuleFor(c => c.Observations).MaximumLength(DiagnosisSection.TextMaxLength);
        RuleFor(c => c.Strengths).MaximumLength(DiagnosisSection.TextMaxLength);
        RuleFor(c => c.Needs).MaximumLength(DiagnosisSection.TextMaxLength);
        RuleFor(c => c.Note).MaximumLength(DiagnosisSection.NoteMaxLength);
        RuleFor(c => c.IsNoteInternal).NotNull();
        RuleFor(c => c.Tools).NotNull();
        RuleForEach(c => c.Tools).NotNull().SetValidator(new ToolValidator());
        RuleFor(c => c.Answers).NotNull();
        RuleFor(c => c.Answers).Must(OncePerItem).WithErrorCode(ValidationErrorCodes.Invalid).WithMessage("Answer each item once.");
        RuleForEach(c => c.Answers).NotNull().SetValidator(new AnswerValidator());
    }

    private static bool OncePerItem(IReadOnlyList<AnswerInput>? answers)
    {
        Guid[] items = [.. (answers ?? []).Select(a => a?.ItemId).OfType<Guid>()];
        return items.Distinct().Count() == items.Length;
    }

    private sealed class ToolValidator : AbstractValidator<ToolResultInput>
    {
        public ToolValidator()
        {
            RuleFor(t => t.ToolId).NotEmpty();
            RuleFor(t => t.AppliedOn).NotNull();
            RuleFor(t => t.Scores).NotEmpty();
            RuleFor(t => t.Scores).Must(s => s is null || s.Count <= ToolScore.Max).WithErrorCode(ValidationErrorCodes.MaxLength)
                .WithMessage($"At most {ToolScore.Max} scores.");
            RuleForEach(t => t.Scores).NotNull().SetValidator(new ScoreValidator());
        }
    }

    private sealed class ScoreValidator : AbstractValidator<ToolScoreInput>
    {
        public ScoreValidator()
        {
            RuleFor(s => s.Name).NotEmpty().MaximumLength(ToolScore.MaxLength);
            RuleFor(s => s.Value).NotEmpty().MaximumLength(ToolScore.MaxLength);
        }
    }

    private sealed class AnswerValidator : AbstractValidator<AnswerInput>
    {
        public AnswerValidator()
        {
            RuleFor(a => a.ItemId).NotEmpty();
            RuleFor(a => a.Answer).Must(EnumNames.Has<YesNoAnswer>).WithErrorCode(ValidationErrorCodes.Invalid);
            RuleFor(a => a.Note).MaximumLength(DiagnosisSection.NoteMaxLength);
            RuleFor(a => a.IsNoteInternal).NotNull();
        }
    }
}

/// <summary>Saves the form, only over the version it was read in, because it replaces every text. A tool is checked against the
/// offer when it comes onto the section; one that is there already stays, whatever the catalog offers since.</summary>
internal sealed class SaveSectionHandler(
    DiagnosisDbContext db, SectionReads sections, OfferReads offer, DiagnosisAccess access, TodayReads today, TimeProvider clock)
    : ICommandHandler<SaveSectionCommand, SectionDetails>
{
    public async Task<Result<SectionDetails>> HandleAsync(SaveSectionCommand command, CancellationToken ct = default)
    {
        Result<FoundSection> found = await sections.FindToChangeAsync(command.Id, SectionRight.Fill, command.ExpectedVersion, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        if (command.ExpectedVersion is null)
        {
            return ConcurrencyErrors.Conflict;
        }

        (DiagnosisSection section, Guid studentId) = (found.Value!.Section, found.Value.Diagnosis.StudentId);
        var items = section.CurrentItems.ToDictionary(i => i.Id);
        foreach (AnswerInput answer in command.Answers!)
        {
            if (!items.TryGetValue(answer.ItemId!.Value, out SectionSkillItem? item))
            {
                return DiagnosisErrors.ItemNotOnSection;
            }

            YesNoAnswer? yesNo = answer.Answer is { } name ? Enum.Parse<YesNoAnswer>(name) : null;
            Result answered = item.Answer(answer.Rating, answer.Value, yesNo, answer.Note, answer.IsNoteInternal!.Value);
            if (answered.IsFailure)
            {
                return answered.Error;
            }
        }

        Result<IReadOnlyList<RecordedTool>> tools = await ToolsAsync(section, studentId, command.Tools!, ct);
        if (tools.IsFailure)
        {
            return tools.Error;
        }

        Result written = section.Write(new SectionTexts(command.Observations, command.Strengths, command.Needs, command.Note, command.IsNoteInternal!.Value));
        Result recorded = written.IsSuccess ? section.Record(tools.Value!, access.UserId, clock.GetUtcNow()) : written;
        if (recorded.IsFailure)
        {
            return recorded.Error;
        }

        await db.SaveChangesAsync(ct);
        await db.RenewVersionAsync(section, ct);
        return await sections.DetailsAsync(found.Value, ct);
    }

    private async Task<Result<IReadOnlyList<RecordedTool>>> ToolsAsync(
        DiagnosisSection section, Guid studentId, IReadOnlyList<ToolResultInput> sent, CancellationToken ct)
    {
        DateOnly now = await today.ForStudentAsync(studentId, ct);
        FieldError[] late =
        [
            .. sent.Index().Where(t => t.Item.AppliedOn > now)
                .Select(t => new FieldError($"tools[{t.Index}].appliedOn", ValidationErrorCodes.Range, "The date is today or earlier.")),
        ];
        if (late.Length > 0)
        {
            return new ValidationError(late);
        }

        var known = section.CurrentTools.Select(t => t.Tool).DistinctBy(t => t.Id).ToDictionary(t => t.Id);
        Guid[] added = [.. sent.Select(t => t.ToolId!.Value).Distinct().Where(id => !known.ContainsKey(id))];
        if (added.Length > 0)
        {
            var offered = (await offer.ToolsAsync(studentId, section.DisciplineId, ct)).ToDictionary(t => t.Id);
            IReadOnlySet<Guid> kept = await offer.KeepAsync(added.Where(offered.ContainsKey), ct);
            if (kept.Count < added.Length)
            {
                return DiagnosisErrors.ToolNotOffered;
            }

            foreach (Guid id in added)
            {
                known.Add(id, offered[id]);
            }
        }

        return Result.Success<IReadOnlyList<RecordedTool>>(
        [
            .. sent.Select(t => new RecordedTool(
                known[t.ToolId!.Value], t.AppliedOn!.Value, [.. t.Scores!.Select(s => new ToolScore(s.Name!.Trim(), s.Value!.Trim()))])),
        ]);
    }
}

internal sealed class ListToolOptionsHandler(SectionReads sections, OfferReads offer) : IQueryHandler<ListToolOptionsQuery, IReadOnlyList<CatalogName>>
{
    public async Task<Result<IReadOnlyList<CatalogName>>> HandleAsync(ListToolOptionsQuery query, CancellationToken ct = default)
    {
        Result<FoundSection> found = await sections.FindWithAsync(query.Id, SectionRight.Fill, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        return Result.Success<IReadOnlyList<CatalogName>>(
            [.. (await offer.ToolsAsync(found.Value!.Diagnosis.StudentId, found.Value.Section.DisciplineId, ct)).Select(SectionReads.NameOf)]);
    }
}
