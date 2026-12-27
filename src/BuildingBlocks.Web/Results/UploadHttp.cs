using Microsoft.AspNetCore.Http;

namespace BuildingBlocks.Web.Results;

/// <summary>An uploaded file on its way in and out.</summary>
public static class UploadHttp
{
    /// <summary>A file served to the one who may open it, never kept by a cache on the way.</summary>
    public static IResult PrivateFile(HttpContext http, Stream content, string contentType, string fileName)
    {
        http.Response.Headers.CacheControl = "private, no-cache";
        http.Response.Headers.XContentTypeOptions = "nosniff";
        return TypedResults.Stream(content, contentType, fileName);
    }

    /// <summary>The bytes of the file, none when there is no file. Its size was checked before.</summary>
    public static async Task<byte[]> ReadAsync(IFormFile? file, CancellationToken ct)
    {
        byte[] content = new byte[file?.Length ?? 0];
        if (file is not null)
        {
            await using Stream stream = file.OpenReadStream();
            await stream.ReadExactlyAsync(content, ct);
        }

        return content;
    }
}
