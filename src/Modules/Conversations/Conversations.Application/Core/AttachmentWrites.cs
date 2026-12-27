using BuildingBlocks.Behaviors;
using BuildingBlocks.Files;
using Conversations.Contracts;
using Conversations.Domain;
using Conversations.Domain.Core;
using Microsoft.Extensions.Logging;
using SharedKernel;

namespace Conversations.Application.Core;

/// <summary>
/// Checks and stores the files of what is about to be written, such as a message. The files are the request's until its command commits:
/// when the request ends without that, whatever the reason, they are deleted here. Nobody has to ask for it.
/// </summary>
internal sealed partial class AttachmentWrites(IFileStorage storage, AfterCommit afterCommit, ILogger<AttachmentWrites> logger) : IAsyncDisposable
{
    private readonly List<string> uncommitted = [];

    /// <summary>Stores all the files, or none when one of them is refused.</summary>
    /// <param name="onlyImages">Refuses the other kinds that a message may carry.</param>
    public async Task<Result<AttachmentFile[]>> StoreAsync(IReadOnlyList<AttachmentUpload> uploads, CancellationToken ct, bool onlyImages = false)
    {
        List<(AttachmentUpload Upload, string ContentType, AttachmentKind Kind)> accepted = [];
        foreach (AttachmentUpload upload in uploads)
        {
            byte[] header = new byte[AttachmentRules.HeaderLength];
            int read = await upload.Content.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, ct);
            upload.Content.Position = 0;
            if (AttachmentRules.Detect(header.AsSpan(0, read), upload.FileName) is not var (contentType, kind)
                || onlyImages && kind != AttachmentKind.Image)
            {
                return onlyImages ? ConversationsErrors.ImageRequired : ConversationsErrors.AttachmentType;
            }

            if (upload.Size > AttachmentRules.MaxBytes(kind))
            {
                return ConversationsErrors.AttachmentTooLarge.WithExtension("maxBytes", AttachmentRules.MaxBytes(kind));
            }

            accepted.Add((upload, contentType, kind));
        }

        afterCommit.Add(uncommitted.Clear);
        List<AttachmentFile> files = [];
        foreach ((AttachmentUpload upload, string contentType, AttachmentKind kind) in accepted)
        {
            string key = await storage.SaveAsync(upload.Content, contentType, ct);
            uncommitted.Add(key);
            files.Add(new AttachmentFile(AttachmentRules.NameFor(upload.FileName, contentType), contentType, kind, upload.Size, key));
        }

        return files.ToArray();
    }

    /// <summary>The end of the request.</summary>
    public async ValueTask DisposeAsync()
    {
        foreach (string key in uncommitted)
        {
            try
            {
                await storage.DeleteAsync(key, CancellationToken.None);
            }
            catch (Exception ex)
            {
                LogNotDeleted(logger, ex, key);
            }
        }

        uncommitted.Clear();
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The file {Key} of a message that was not committed could not be deleted.")]
    private static partial void LogNotDeleted(ILogger logger, Exception ex, string key);
}
