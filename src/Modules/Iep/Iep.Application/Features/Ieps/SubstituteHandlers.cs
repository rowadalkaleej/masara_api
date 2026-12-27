using BuildingBlocks.Messaging;
using Iep.Contracts.Ieps;
using Iep.Domain;
using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using SharedKernel;

namespace Iep.Application.Features.Ieps;

/// <summary>Who is responsible for the objectives does not move by it. The substitute is told nothing.</summary>
internal sealed class SetSubstituteHandler(SessionEditWrites edits, CareTeamReads careTeams, IepReads ieps)
    : ICommandHandler<SetSubstituteCommand, IepSessionRecord>
{
    public async Task<Result<IepSessionRecord>> HandleAsync(SetSubstituteCommand command, CancellationToken ct = default)
    {
        Result<SessionToChange> found = await edits.FindToChangeAsync(
            command.SessionId, command.ExpectedVersion, s => s.SubstituteRefusal, alsoEnded: false, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        Session session = found.Value!.Session;
        (Guid? before, Guid? next) = (session.SubstituteId, command.UserId);
        if (next == session.ProviderId)
        {
            return IepErrors.SubstituteIsProvider;
        }

        if (next is { } user && !(await careTeams.WithAccessAsync(found.Value.Rights.Student!, ct)).Contains(user))
        {
            return IepErrors.SubstituteNotOnCareTeam;
        }

        if (next != before)
        {
            session.SetSubstitute(next);
            IReadOnlyDictionary<Guid, IepValue> names = await ieps.NamesAsync(new[] { before, next }.OfType<Guid>(), ct);
            await edits.LogAsync(found.Value, IepHistoryKind.SubstituteChanged, "substitute", NameOf(before), NameOf(next), ct);

            IepValue? NameOf(Guid? id) => id is { } known ? names[known] : null;
        }

        return await edits.SaveAsync(found.Value, ct);
    }
}
