using BuildingBlocks.Web;
using BuildingBlocks.Web.Results;
using Iep.Contracts.Ieps;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SharedKernel;

namespace Iep.Infrastructure.Endpoints;

/// <summary>What the routes of every file of an IEP share.</summary>
internal static class IepFileHttp
{
    /// <summary>A multipart form with one file, a little more than the file itself.</summary>
    public static RouteHandlerBuilder TakesIepFile(this RouteHandlerBuilder route) =>
        route.DisableAntiforgery().WithMetadata(new RequestSizeLimitAttribute(IepFileItem.MaxBytes + 1024 * 1024));

    /// <param name="file">The file field <c>file</c>. One that is too large is refused before it is read.</param>
    /// <param name="attach">The content and the version of <c>If-Match</c>.</param>
    public static async Task<IResult> AttachAsync(
        HttpContext http, IFormFile? file, Error tooLarge, Func<byte[], uint?, Task<Result<IepItem>>> attach, CancellationToken ct) =>
        file?.Length > IepFileItem.MaxBytes
            ? Result.Failure(tooLarge).ToProblem()
            : R.OkWithETag(http, await attach(await UploadHttp.ReadAsync(file, ct), IfMatch.Read(http.Request)), i => i.Version);

    public static IResult Serve(HttpContext http, Result<IepFileContent> opened) => opened.IsSuccess
        ? UploadHttp.PrivateFile(http, opened.Value!.Content, opened.Value.ContentType, opened.Value.FileName)
        : opened.ToProblem();
}
