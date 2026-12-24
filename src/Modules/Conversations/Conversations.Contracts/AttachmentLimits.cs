namespace Conversations.Contracts;

/// <summary>
/// The limits on the files of a message, all in this one place. They are meant to be those of session attachments, which
/// do not exist yet: align the two when they do.
/// </summary>
public static class AttachmentLimits
{
    public const long ImageMaxBytes = 5 * MB;
    public const long PdfMaxBytes = 10 * MB;
    public const long AudioMaxBytes = 20 * MB;
    public const long VideoMaxBytes = 50 * MB;
    public const int MaxFilesPerMessage = 5;

    /// <summary>The largest request a message within the limits can make, its text and the form around it included.</summary>
    public const long MaxRequestBytes = MaxFilesPerMessage * VideoMaxBytes + MB;

    private const long MB = 1024 * 1024;
}
