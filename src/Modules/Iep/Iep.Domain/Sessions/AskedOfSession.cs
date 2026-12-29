namespace Iep.Domain.Sessions;

/// <summary>A file that a session asks for.</summary>
/// <param name="ById">Of the <see cref="RequiredFile"/> when a Supervisor asks for it in this session alone; null when a session form does.</param>
/// <param name="IsMissing">No file of its kind is left for it.</param>
internal sealed record AskedFile(SessionFileKind Kind, Guid? ById, bool IsMissing);

/// <summary>What the session forms of the IEP and a Supervisor ask of a session, and what of it is there.</summary>
/// <param name="Questions">In the order in which they are asked. One that was answered and is no longer asked stays among them.</param>
/// <param name="Files">Each needs a file of its own: two photos that are asked for are two files.</param>
/// <param name="MissingQuestions">The required ones without an answer.</param>
internal sealed record AskedOfSession(
    IReadOnlyList<AskedQuestion> Questions, IReadOnlyList<AskedFile> Files, IReadOnlyList<AskedQuestion> MissingQuestions)
{
    public static readonly AskedOfSession Empty = new([], [], []);

    public IReadOnlyList<SessionFileKind> MissingFiles => [.. Files.Where(f => f.IsMissing).Select(f => f.Kind)];

    /// <param name="session">With its answers. One that was not held asks nothing. A Complete one had all that it needed when it became that, so what is asked
    /// by now is not held against it: it only shows its answers.</param>
    /// <param name="questions">Of the session forms, in the versions that the IEP asks now.</param>
    /// <param name="byForms">The files that these forms ask for.</param>
    /// <param name="bySupervisor">Those of this session.</param>
    /// <param name="files">The kinds of the files that it has.</param>
    public static AskedOfSession Of(
        Session session, IReadOnlyList<AskedQuestion> questions, IReadOnlyList<SessionFileKind> byForms, IReadOnlyList<RequiredFile> bySupervisor,
        IEnumerable<SessionFileKind> files)
    {
        AskedQuestion[] asked = session.AsksItsForm ? [.. questions.DistinctBy(q => q.Id)] : [];
        IEnumerable<AskedQuestion> only = session.Answers.Where(a => asked.All(q => q.Id != a.QuestionId))
            .OrderBy(a => a.Timing).ThenBy(a => a.QuestionEn, StringComparer.Ordinal).ThenBy(a => a.QuestionId)
            .Select(a => new AskedQuestion(a.QuestionId, a.QuestionAr, a.QuestionEn, a.Timing, IsRequired: false));
        var there = files.GroupBy(k => k).ToDictionary(k => k.Key, k => k.Count());
        IEnumerable<(SessionFileKind Kind, Guid? Id)> wanted = session.AsksItsForm
            ? byForms.Select(k => (k, (Guid?)null)).Concat(bySupervisor.Select(r => (r.Kind, (Guid?)r.Id)))
            : [];
        return new AskedOfSession(
            [.. asked, .. only],
            [.. wanted.GroupBy(w => w.Kind).SelectMany(k => k.Select((w, i) => new AskedFile(w.Kind, w.Id, i >= there.GetValueOrDefault(w.Kind))))],
            [.. asked.Where(q => q.IsRequired && session.AnswerTo(q.Id) is null)]);
    }
}
