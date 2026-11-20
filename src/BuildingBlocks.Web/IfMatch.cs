using System.Globalization;
using Microsoft.AspNetCore.Http;

namespace BuildingBlocks.Web;

/// <summary>Reads the <c>If-Match</c> concurrency token (<c>"42"</c> or <c>W/"42"</c>). Absent or unparsable
/// means "no precondition".</summary>
public static class IfMatch
{
    public static uint? Read(HttpRequest request)
    {
        string? value = request.Headers.IfMatch.ToString();
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string trimmed = value.Trim();
        if (trimmed.StartsWith("W/", StringComparison.Ordinal))
        {
            trimmed = trimmed[2..];
        }

        return uint.TryParse(trimmed.Trim('"'), NumberStyles.None, CultureInfo.InvariantCulture, out uint version)
            ? version
            : null;
    }

    /// <summary>Writes the <c>ETag</c> for a response carrying <paramref name="version"/>.</summary>
    public static void WriteETag(HttpResponse response, uint version) =>
        response.Headers.ETag = $"\"{version.ToString(CultureInfo.InvariantCulture)}\"";
}
