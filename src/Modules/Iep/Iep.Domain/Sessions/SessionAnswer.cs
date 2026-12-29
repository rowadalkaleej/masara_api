namespace Iep.Domain.Sessions;

/// <summary>When a question of a session form is asked, by the names of the catalog. Stored and sent by name.</summary>
internal enum QuestionTiming
{
    BeforeSession,
    DuringOrAfterSession,
}

/// <summary>A question that a session asks, as the session forms of the IEP have it now.</summary>
/// <param name="Id">Within its form. It stays when the question is worded anew.</param>
internal sealed record AskedQuestion(Guid Id, string TextAr, string TextEn, QuestionTiming Timing, bool IsRequired);

/// <summary>Another answer to a question than the session has.</summary>
/// <param name="Text">Null to clear it.</param>
internal sealed record AnswerEdit(AskedQuestion Question, string? Text, DateTimeOffset At);

/// <summary>What was answered to a question of a session form in one session (glossary: Session form). It keeps the question as it was asked: the catalog can
/// word it anew or drop it. Not audited, for the reasons of <see cref="Session"/>.</summary>
internal sealed class SessionAnswer
{
    private SessionAnswer()
    {
    }

    public Guid SessionId { get; private set; }
    public Guid QuestionId { get; private set; }
    public string QuestionAr { get; private set; } = string.Empty;
    public string QuestionEn { get; private set; } = string.Empty;
    public QuestionTiming Timing { get; private set; }
    public string Text { get; private set; } = string.Empty;
    public DateTimeOffset AnsweredAt { get; private set; }

    public static SessionAnswer Of(Guid sessionId, AnswerEdit edit)
    {
        SessionAnswer answer = new() { SessionId = sessionId, QuestionId = edit.Question.Id };
        answer.Take(edit);
        return answer;
    }

    /// <param name="edit">With a text.</param>
    public void Take(AnswerEdit edit) => (QuestionAr, QuestionEn, Timing, Text, AnsweredAt) =
        (edit.Question.TextAr, edit.Question.TextEn, edit.Question.Timing, edit.Text!, edit.At);
}
