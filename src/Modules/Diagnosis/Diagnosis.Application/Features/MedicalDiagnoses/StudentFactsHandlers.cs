using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using Diagnosis.Contracts.MedicalDiagnoses;
using Diagnosis.Domain;
using Diagnosis.Domain.MedicalDiagnoses;
using Diagnosis.Infrastructure.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharedKernel;

namespace Diagnosis.Application.Features.MedicalDiagnoses;

internal sealed class StudentFactsReads(DiagnosisDbContext db, PeopleReads people)
{
    public async Task<StudentFactsItem> OfAsync(Guid studentId, CancellationToken ct) =>
        await db.StudentFacts.AsNoTracking().SingleOrDefaultAsync(f => f.StudentId == studentId, ct) is { } facts
            ? await ItemAsync(facts, ct)
            : new StudentFactsItem(null, null, null, null, null, null);

    public async Task<StudentFactsItem> ItemAsync(StudentFacts facts, CancellationToken ct) => new(
        facts.NoorCategory, facts.DisabilityCardNumber, facts.DisabilityCardExpiry,
        (await people.ActorsAsync([facts.UpdatedBy], ct))[facts.UpdatedBy], facts.UpdatedAt, facts.Version);
}

internal sealed class SaveStudentFactsValidator : AbstractValidator<SaveStudentFactsCommand>
{
    public SaveStudentFactsValidator()
    {
        RuleFor(c => c.NoorCategory).MaximumLength(StudentFacts.NoorCategoryMaxLength);
        RuleFor(c => c.DisabilityCardNumber).MaximumLength(StudentFacts.CardNumberMaxLength);
    }
}

internal sealed class SaveStudentFactsHandler(DiagnosisDbContext db, DiagnosisAccess access, StudentFactsReads reads, TimeProvider clock)
    : ICommandHandler<SaveStudentFactsCommand, StudentFactsItem>
{
    public async Task<Result<StudentFactsItem>> HandleAsync(SaveStudentFactsCommand command, CancellationToken ct = default)
    {
        switch (await access.ToStudentAsync(command.StudentId, ct))
        {
            case StudentAccess.None:
                return DiagnosisErrors.StudentNotFound;
            case StudentAccess.Read:
                return DiagnosisErrors.MedicalDiagnosisSupervisorOnly;
        }

        // No version means the client saw that nothing was saved yet. If something was since, it must not be lost.
        StudentFacts? facts = await db.StudentFacts.SingleOrDefaultAsync(f => f.StudentId == command.StudentId, ct);
        if (command.ExpectedVersion != facts?.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        if (facts is null)
        {
            facts = StudentFacts.For(command.StudentId);
            db.StudentFacts.Add(facts);
        }

        facts.Save(command.NoorCategory, command.DisabilityCardNumber, command.DisabilityCardExpiry, access.UserId, clock.GetUtcNow());
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two first saves at once.
            return ConcurrencyErrors.Conflict;
        }

        return await reads.ItemAsync(facts, ct);
    }
}
