using BuildingBlocks.Files;
using Conversations.Contracts;
using Conversations.Domain;
using Conversations.Domain.Core;
using SharedKernel;

namespace Conversations.Application.Core;

/// <summary>Checks and stores the files of a message about to be written.</summary>
internal sealed class AttachmentWrites(IFileStorage storage)
{
    private readonly List<string> stored = [];

    /// <summary>Stores all the files, or none when one of them is refused.</summary>
    public async Task<Result<AttachmentFile[]>> StoreAsync(IReadOnlyList<AttachmentUpload> uploads, CancellationToken ct)
    {
        List<(AttachmentUpload Upload, string ContentType, AttachmentKind Kind)> accepted = [];
        foreach (AttachmentUpload upload in uploads)
        {
            byte[] header = new byte[AttachmentRules.HeaderLength];
            int read = await upload.Content.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, ct);
            upload.Content.Position = 0;
            if (AttachmentRules.Detect(header.AsSpan(0, read), upload.FileName) is not var (contentType, kind))
            {
                return ConversationsErrors.AttachmentType;
            }

            if (upload.Size > AttachmentRules.MaxBytes(kind))
            {
                return ConversationsErrors.AttachmentTooLarge.WithExtension("maxBytes", AttachmentRules.MaxBytes(kind));
            }

            accepted.Add((upload, contentType, kind));
        }

        List<AttachmentFile> files = [];
        try
        {
            foreach ((AttachmentUpload upload, string contentType, AttachmentKind kind) in accepted)
            {
                string key = await storage.SaveAsync(upload.Content, contentType, ct);
                stored.Add(key);
                files.Add(new AttachmentFile(AttachmentRules.NameFor(upload.FileName, contentType), contentType, kind, upload.Size, key));
            }
        }
        catch
        {
            await DiscardAsync();
            throw;
        }

        return files.ToArray();
    }

    /// <summary>Deletes the files stored for a message that was not written after all.</summary>
    public async Task DiscardAsync()
    {
        foreach (string key in stored)
        {
            await storage.DeleteAsync(key, CancellationToken.None);
        }

        stored.Clear();
    }
}
