namespace Diagnosis.Contracts.SupervisorWork;

/// <summary>What the diagnosis knows of who is a special education student, for the module that lists them. An IEP makes a student one too.</summary>
public interface ISpecialEducationStudents
{
    /// <summary>Those of the students with a referral that waits, with an educational diagnosis that is under way, or whose latest approved one ended Eligible or
    /// Under observation. Whoever asks decides who may see it.</summary>
    Task<IReadOnlySet<Guid>> WhichAreAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct = default);
}
