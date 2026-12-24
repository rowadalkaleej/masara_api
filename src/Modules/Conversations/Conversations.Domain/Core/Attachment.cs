namespace Conversations.Domain.Core;

internal enum AttachmentKind : short
{
    Image = 1,
    Pdf = 2,
    Audio = 3,
    Video = 4,
}

/// <summary>A checked and stored file, for a message about to be written.</summary>
internal sealed record AttachmentFile(string FileName, string ContentType, AttachmentKind Kind, long Size, string StorageKey);

/// <summary>A file on a message. Only this module knows its <see cref="StorageKey"/>, so it is in no list of the
/// student's files. Like the message it is on, it is never erased.</summary>
internal sealed class Attachment
{
    public const int FileNameMaxLength = 200;
    public const int ContentTypeMaxLength = 100;
    public const int StorageKeyMaxLength = 200;

    private Attachment()
    {
    }

    public Guid Id { get; private set; }
    public Guid MessageId { get; private set; }

    /// <summary>The order the files were given in.</summary>
    public short Position { get; private set; }

    public string FileName { get; private set; } = string.Empty;
    public string ContentType { get; private set; } = string.Empty;
    public AttachmentKind Kind { get; private set; }
    public long Size { get; private set; }
    public string StorageKey { get; private set; } = string.Empty;

    public static Attachment Create(Guid messageId, short position, AttachmentFile file) => new()
    {
        Id = Guid.CreateVersion7(),
        MessageId = messageId,
        Position = position,
        FileName = file.FileName,
        ContentType = file.ContentType,
        Kind = file.Kind,
        Size = file.Size,
        StorageKey = file.StorageKey,
    };
}
