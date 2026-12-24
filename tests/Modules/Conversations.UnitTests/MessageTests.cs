using Conversations.Domain;
using Conversations.Domain.Core;
using SharedKernel;

namespace Conversations.UnitTests;

public class MessageTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 8, 0, 0, TimeSpan.Zero);
    private static readonly Guid Author = Guid.CreateVersion7();
    private static readonly AttachmentFile Report = new("report.pdf", "application/pdf", AttachmentKind.Pdf, 1, "key");

    [Fact]
    public void SomeoneWhoMayOnlyReadNow_NeitherWritesEditsNorDeletes_AlsoTheirOwnMessage()
    {
        Conversation conversation = Open();
        Participant reader = Participant(conversation, "readers");
        Message message = Written("text");

        Assert.Equal(ConversationsErrors.ReadOnly, conversation.Write(reader, Author, "text", [], Now).Error);
        Assert.Equal(ConversationsErrors.ReadOnly, message.Edit(reader, Author, "new", Now).Error);
        Assert.Equal(ConversationsErrors.ReadOnly, message.Delete(reader, Author, Now).Error);

        Assert.Equal("text", message.Text);
        Assert.Equal(MessageState.Normal, message.State);
        Assert.True(message.Edit(Participant(conversation, "writers"), Author, "new", Now).IsSuccess);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void AMessage_HasTextOrFiles(string text)
    {
        Conversation conversation = Open();
        Participant writer = Participant(conversation, "writers");

        Assert.Equal(ConversationsErrors.TextRequired, conversation.Write(writer, Author, text, [], Now.AddDays(1)).Error);
        Assert.Equal(Now, conversation.LastMessageAt);
        Assert.True(conversation.Write(writer, Author, text, [Report], Now.AddDays(1)).IsSuccess);
    }

    [Fact]
    public void AnEntry_HoldsTheMessageAsItWasBefore()
    {
        Participant writer = Participant(Open(), "writers");
        Message message = Written("first", Report);

        ConversationAuditEntry edited = message.Edit(writer, Author, "second", Now).Value!;
        ConversationAuditEntry deleted = message.Delete(writer, Author, Now).Value!;

        Assert.Equal(("first", "second"), (edited.OldText, edited.NewText));
        Assert.Equal(("second", null), (deleted.OldText, deleted.NewText));
        Assert.Equal(["report.pdf"], deleted.FileNames);
    }

    private static Conversation Open() => Conversation.Open(Guid.CreateVersion7(), "title",
    [
        new ParticipantRule("writers", ParticipantPermission.ReadAndWrite, ParticipantNotification.InApp, ParticipantModeration.None),
        new ParticipantRule("readers", ParticipantPermission.Read, ParticipantNotification.InApp, ParticipantModeration.None),
    ], Author, Now);

    private static Participant Participant(Conversation conversation, string source) => conversation.Participants.Single(p => p.Source == source);

    private static Message Written(string text, params AttachmentFile[] files)
    {
        Conversation conversation = Open();
        Result<Message> written = conversation.Write(Participant(conversation, "writers"), Author, text, files, Now);
        return written.Value!;
    }
}
