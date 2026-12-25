namespace Diagnosis.Contracts.CareTeam;

public sealed record CareTeamMembership(Guid StudentId, Guid UserId);

/// <summary>The care teams, for a module that tells their members something.</summary>
public interface ICareTeamDirectory
{
    /// <summary>Who is on the care teams of these students. Someone who no longer works in the student's branch is among them
    /// and has no access.</summary>
    Task<IReadOnlyList<CareTeamMembership>> GetMembersAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct = default);
}
