using BuildingBlocks.Files;

namespace Conversations.Contracts;

/// <summary>The limits on a message. Those on each of its files are <see cref="FileSizeLimits"/>.</summary>
public static class AttachmentLimits
{
    public const int MaxFilesPerMessage = 5;

    /// <summary>The largest request a message within the limits can make, its text and the form around it included.</summary>
    public const long MaxRequestBytes = MaxFilesPerMessage * FileSizeLimits.VideoMaxBytes + 1024 * 1024;
}
