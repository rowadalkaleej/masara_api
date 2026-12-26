using Conversations.Application.Core;
using Conversations.Domain.BranchInbox;
using SharedKernel;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

/// <summary>The care team of the student. Nobody takes part because of it alone: each participant with this source is one member,
/// whom a Supervisor added to that conversation.</summary>
internal sealed class CareTeamMembersSource(CareTeamReads careTeam) : IParticipantSource
{
    public string Key => ParticipantSources.CareTeamMembers;

    public string AuthorRole => "CareTeamMember";

    public async Task<bool> IncludesCallerAsync(Guid studentId, CancellationToken ct) =>
        (await careTeam.StudentsOfCallerAsync([studentId], ct)).Contains(studentId);

    /// <summary>Nothing about the student stands in the way; whether they only read is on the participant.</summary>
    public Task<Result> MayWriteAsync(Guid studentId, CancellationToken ct) => Task.FromResult(Result.Success());

    public async Task<IReadOnlyCollection<Guid>> GetUsersAsync(StudentSummary student, CancellationToken ct) => await careTeam.OfAsync(student, ct);

    public Task<IReadOnlyCollection<Guid>> GetUsersToTellAsync(StudentSummary student, CancellationToken ct) => GetUsersAsync(student, ct);
}
