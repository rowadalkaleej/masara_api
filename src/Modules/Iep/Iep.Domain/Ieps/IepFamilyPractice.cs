using SharedKernel;

namespace Iep.Domain.Ieps;

/// <summary>What the family role says beside the objectives to practise; each is null for none.</summary>
/// <param name="ContactHow">How the school contacts the family.</param>
/// <param name="Guidance">What the family was told.</param>
internal sealed record FamilyContact(string? ContactHow, string? ContactHowOften, string? Guidance)
{
    public const int ContactMaxLength = 200;

    public IReadOnlyList<ServiceValue> Values =>
        [ServiceValue.Of("contactHow", ContactHow), ServiceValue.Of("contactHowOften", ContactHowOften), ServiceValue.Of("guidance", Guidance)];
}

/// <summary>Something the family can be asked to do for an objective.</summary>
/// <param name="SourceId">The practice, or the objective when it is the activity suggested for it.</param>
internal sealed record ActivityAtHome(Guid SourceId, bool IsSuggested, IepObjective Objective, BilingualText Instruction);

/// <summary>An objective of the IEP that the family practises at home, once in its family role.</summary>
internal sealed class IepFamilyPractice : IAuditable
{
    private IepFamilyPractice()
    {
    }

    public Guid Id { get; private set; }
    public Guid IepId { get; private set; }
    public Guid ObjectiveId { get; private set; }

    [AuditIgnore]
    public string? InstructionAr { get; private set; }

    [AuditIgnore]
    public string? InstructionEn { get; private set; }

    /// <summary>The instruction is still the family activity that the catalog suggests: nobody wrote it.</summary>
    public bool IsPrefilled { get; private set; }
    public DateTimeOffset AddedAt { get; private set; }

    public BilingualText Instruction => new(InstructionAr, InstructionEn);

    public static IepFamilyPractice Of(IepObjective objective, BilingualText instruction, bool isPrefilled, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        IepId = objective.IepId,
        ObjectiveId = objective.Id,
        InstructionAr = instruction.Ar,
        InstructionEn = instruction.En,
        IsPrefilled = isPrefilled,
        AddedAt = now,
    };

    /// <summary>From now on it is somebody's own.</summary>
    /// <returns>Whether it changed.</returns>
    public bool Rewrite(BilingualText instruction)
    {
        if (instruction == Instruction)
        {
            return false;
        }

        (InstructionAr, InstructionEn, IsPrefilled) = (instruction.Ar, instruction.En, false);
        return true;
    }
}
