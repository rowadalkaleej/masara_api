using Catalog.Contracts.SessionForms;
using Iep.Contracts.Ieps;
using Iep.Domain.Ieps;
using Iep.Domain.Sessions;
using Iep.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Iep.Application.Features.Ieps;

/// <summary>What a session asks by the session forms of its IEP and by a Supervisor, and its files.</summary>
/// <param name="Files">The oldest first.</param>
internal sealed record FormOfSession(AskedOfSession Form, IReadOnlyList<SessionFile> Files);

/// <summary>The questions stay in the catalog, which says what an IEP asks by the versions of the forms that it holds. The one place where they are
/// read.</summary>
internal sealed class SessionFormReads(IepDbContext db, ISessionFormDirectory forms)
{
    /// <param name="session">With its answers.</param>
    public async Task<FormOfSession> OfAsync(Session session, Guid iepId, CancellationToken ct) => (await OfAsync([(session, iepId)], ct))[session.Id];

    /// <summary>For many sessions, by their id.</summary>
    /// <param name="sessions">With their answers.</param>
    public async Task<IReadOnlyDictionary<Guid, FormOfSession>> OfAsync(IReadOnlyCollection<(Session Session, Guid IepId)> sessions, CancellationToken ct)
    {
        Guid[] ids = [.. sessions.Select(s => s.Session.Id)];
        ILookup<Guid, SessionForm> asked = await OfIepsAsync([.. sessions.Where(s => s.Session.AsksItsForm).Select(s => s.IepId).Distinct()], ct);
        ILookup<Guid, RequiredFile> required = (await db.RequiredFiles.AsNoTracking().Where(f => ids.Contains(f.SessionId))
            .OrderBy(f => f.RequiredAt).ThenBy(f => f.Id).ToListAsync(ct)).ToLookup(f => f.SessionId);
        ILookup<Guid, SessionFile> files = (await db.SessionFiles.AsNoTracking().Where(SessionFile.IsThere).Where(f => ids.Contains(f.SessionId))
            .OrderBy(f => f.AddedAt).ThenBy(f => f.Id).ToListAsync(ct)).ToLookup(f => f.SessionId);
        return sessions.ToDictionary(s => s.Session.Id, s =>
        {
            SessionFile[] own = [.. files[s.Session.Id]];
            return new FormOfSession(
                AskedOfSession.Of(
                    s.Session, [.. asked[s.IepId].SelectMany(f => f.Questions).Select(QuestionOf)],
                    [.. asked[s.IepId].SelectMany(f => f.RequiredAttachments).Select(a => Enum.Parse<SessionFileKind>(a.FileKind))],
                    [.. required[s.Session.Id]], own.Select(f => f.Kind)),
                own);
        });
    }

    public static IepSessionQuestion ItemOf(AskedQuestion question, Session session, AskedOfSession form)
    {
        // An answer shows with the question as it was asked.
        SessionAnswer? answer = session.AnswerTo(question.Id);
        return new IepSessionQuestion(
            question.Id, answer is null ? new IepText(question.TextAr, question.TextEn) : new IepText(answer.QuestionAr, answer.QuestionEn),
            question.Timing.ToString(), question.IsRequired, answer?.Text, form.MissingQuestions.Contains(question));
    }

    /// <summary>The forms of each IEP, in the order in which they came to it.</summary>
    private async Task<ILookup<Guid, SessionForm>> OfIepsAsync(Guid[] iepIds, CancellationToken ct)
    {
        List<IepSessionForm> attached = iepIds.Length == 0 ? []
            : await db.SessionForms.AsNoTracking().Where(f => iepIds.Contains(f.IepId)).OrderBy(f => f.AddedAt).ThenBy(f => f.Id).ToListAsync(ct);
        IReadOnlyDictionary<HeldSessionForm, SessionForm> asked = await forms.GetManyAsync([.. attached.Select(HeldOf)], ct);
        return attached.Where(f => asked.ContainsKey(HeldOf(f))).ToLookup(f => f.IepId, f => asked[HeldOf(f)]);
    }

    /// <summary>An IEP that becomes Active holds the latest version of each of its forms from then on.</summary>
    public async Task HoldLatestAsync(IndividualPlan iep, CancellationToken ct)
    {
        IReadOnlyDictionary<HeldSessionForm, SessionForm> latest =
            await forms.GetManyAsync([.. iep.SessionForms.Select(f => new HeldSessionForm(f.SessionFormId, null))], ct);
        foreach (IepSessionForm form in iep.SessionForms)
        {
            form.Hold(latest[new HeldSessionForm(form.SessionFormId, null)].VersionNumber);
        }
    }

    private static HeldSessionForm HeldOf(IepSessionForm form) => new(form.SessionFormId, form.Version);

    private static AskedQuestion QuestionOf(SessionFormQuestion q) => new(q.Id, q.Text.Ar!, q.Text.En!, Enum.Parse<QuestionTiming>(q.Timing), q.Required);
}
