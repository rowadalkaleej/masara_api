using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Conversations.Contracts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;
using Students.Contracts;

namespace Conversations.Infrastructure.Endpoints;

/// <summary>
/// Conversations between guardians and Supervisors. The routes both sides share need a sign-in only: the handler works
/// out whether the caller takes part, and answers 404 when they do not. The branch inbox declares no route permission
/// either: it would answer 403 to those who do not hold it (a teacher, for example), where everyone outside gets 404.
/// </summary>
internal sealed class ConversationEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/conversations").WithTags("Conversations").RequireAuthorization();

        g.MapPost("/questions", async ([FromBody] OpenQuestionRequest body, ICommandHandler<OpenQuestionCommand, ConversationDetails> h, CancellationToken ct) =>
                R.Created(await h.HandleAsync(new OpenQuestionCommand(body.StudentId ?? Guid.Empty, body.Title ?? string.Empty, body.Message ?? string.Empty, []), ct),
                    c => $"/api/v1/conversations/{c.Id}"))
            .RequirePermission(StudentsPermissions.MyChildrenView).WithName("Conversations.OpenQuestion");

        // The same routes take a form when there are files: the content type of the request picks between the two.
        g.MapPost("/questions", async ([FromForm] Guid? studentId, [FromForm] string? title, [FromForm] string? message, IFormFileCollection files,
                ICommandHandler<OpenQuestionCommand, ConversationDetails> h, CancellationToken ct) =>
                R.Created(await h.HandleAsync(new OpenQuestionCommand(studentId ?? Guid.Empty, title ?? string.Empty, message ?? string.Empty, Uploads(files)), ct),
                    c => $"/api/v1/conversations/{c.Id}"))
            .AcceptsFiles()
            .RequirePermission(StudentsPermissions.MyChildrenView).WithName("Conversations.OpenQuestionWithFiles");

        // No route permission: who is a Supervisor of the student's branch follows from who they are.
        g.MapGet("/questions/to-guardians", async ([FromQuery] Guid studentId, IQueryHandler<GetStudentToWriteAboutQuery, ConversationStudent> h,
                CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetStudentToWriteAboutQuery(studentId), ct)))
            .WithName("Conversations.GetStudentToWriteAbout");

        g.MapPost("/questions/to-guardians", async ([FromBody] OpenQuestionRequest body, ICommandHandler<StartConversationCommand, ConversationDetails> h,
                CancellationToken ct) =>
                R.Created(await h.HandleAsync(
                    new StartConversationCommand(body.StudentId ?? Guid.Empty, body.Title ?? string.Empty, body.Message ?? string.Empty, []), ct),
                    c => $"/api/v1/conversations/{c.Id}"))
            .WithName("Conversations.StartConversation");

        g.MapPost("/questions/to-guardians", async ([FromForm] Guid? studentId, [FromForm] string? title, [FromForm] string? message, IFormFileCollection files,
                ICommandHandler<StartConversationCommand, ConversationDetails> h, CancellationToken ct) =>
                R.Created(await h.HandleAsync(
                    new StartConversationCommand(studentId ?? Guid.Empty, title ?? string.Empty, message ?? string.Empty, Uploads(files)), ct),
                    c => $"/api/v1/conversations/{c.Id}"))
            .AcceptsFiles()
            .WithName("Conversations.StartConversationWithFiles");

        MapActivityRequests(g);

        // No route permission: both sides open it. 200 when the discussion was there already.
        g.MapPost("/report-discussions", async ([FromBody] OpenReportDiscussionRequest body,
                ICommandHandler<OpenReportDiscussionCommand, OpenedReportDiscussion> h, CancellationToken ct) =>
            {
                Result<OpenedReportDiscussion> opened = await h.HandleAsync(
                    new OpenReportDiscussionCommand(body.ReportId ?? Guid.Empty, body.Message ?? string.Empty), ct);
                return opened.IsFailure ? opened.ToProblem()
                    : opened.Value!.IsNew
                        ? TypedResults.Created($"/api/v1/conversations/{opened.Value.Conversation.Id}", opened.Value.Conversation)
                        : TypedResults.Ok(opened.Value.Conversation);
            })
            .WithName("Conversations.OpenReportDiscussion");

        g.MapGet("/{id:guid}", async (Guid id, IQueryHandler<GetConversationQuery, ConversationDetails> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetConversationQuery(id), ct)))
            .WithName("Conversations.Get");

        g.MapPost("/{id:guid}/messages", async (Guid id, [FromBody] WriteMessageRequest body, ICommandHandler<WriteMessageCommand, ConversationMessageItem> h,
                CancellationToken ct) =>
                R.Created(await h.HandleAsync(new WriteMessageCommand(id, body.Text ?? string.Empty, []), ct), _ => $"/api/v1/conversations/{id}"))
            .WithName("Conversations.WriteMessage");

        g.MapPost("/{id:guid}/messages", async (Guid id, [FromForm] string? text, IFormFileCollection files,
                ICommandHandler<WriteMessageCommand, ConversationMessageItem> h, CancellationToken ct) =>
                R.Created(await h.HandleAsync(new WriteMessageCommand(id, text ?? string.Empty, Uploads(files)), ct), _ => $"/api/v1/conversations/{id}"))
            .AcceptsFiles()
            .WithName("Conversations.WriteMessageWithFiles");

        g.MapPut("/{id:guid}/messages/{messageId:guid}", async (Guid id, Guid messageId, [FromBody] WriteMessageRequest body,
                ICommandHandler<EditMessageCommand, ConversationMessageItem> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new EditMessageCommand(id, messageId, body.Text ?? string.Empty), ct)))
            .WithName("Conversations.EditMessage");

        // Actions, not the DELETE method: nothing in a conversation is erased.
        g.MapPost("/{id:guid}/messages/{messageId:guid}/delete", async (Guid id, Guid messageId, ICommandHandler<DeleteMessageCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new DeleteMessageCommand(id, messageId), ct)))
            .WithName("Conversations.DeleteMessage");

        g.MapPost("/{id:guid}/messages/{messageId:guid}/hide", async (Guid id, Guid messageId, ICommandHandler<HideMessageCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new HideMessageCommand(id, messageId), ct)))
            .WithName("Conversations.HideMessage");

        // Never cached (the default for the API): a file is out of reach as soon as its message is deleted or hidden.
        g.MapGet("/{id:guid}/attachments/{attachmentId:guid}", async (Guid id, Guid attachmentId, IQueryHandler<GetAttachmentQuery, AttachmentContent> h,
                CancellationToken ct) =>
            {
                Result<AttachmentContent> result = await h.HandleAsync(new GetAttachmentQuery(id, attachmentId), ct);
                return result.IsSuccess
                    ? TypedResults.Stream(result.Value!.Content, result.Value.ContentType, result.Value.FileName, enableRangeProcessing: true)
                    : result.ToProblem();
            })
            .WithName("Conversations.GetAttachment");

        g.MapGet("/{id:guid}/audit", async (Guid id, IQueryHandler<GetConversationAuditQuery, IReadOnlyList<ConversationAuditItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetConversationAuditQuery(id), ct)))
            .WithName("Conversations.GetAudit");

        // A repeat is answered before the command, which would open a transaction.
        g.MapPost("/{id:guid}/typing", async (Guid id, IQueryHandler<IsTypingJustToldQuery, bool> told, ICommandHandler<TypeInConversationCommand> h,
                CancellationToken ct) =>
                (await told.HandleAsync(new IsTypingJustToldQuery(id), ct)).Value
                    ? TypedResults.NoContent()
                    : R.NoContent(await h.HandleAsync(new TypeInConversationCommand(id), ct)))
            .WithName("Conversations.Type");

        g.MapPost("/{id:guid}/close", async (Guid id, ICommandHandler<CloseConversationCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new CloseConversationCommand(id), ct)))
            .WithName("Conversations.Close");

        g.MapPost("/{id:guid}/read", async (Guid id, [FromBody] ReadRequest body, ICommandHandler<ReadConversationCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new ReadConversationCommand(id, body.MessageId), ct)))
            .WithName("Conversations.Read");

        // Read by the browser with fetch, so the token stays in its header.
        g.MapGet("/live", async (HttpContext http, IQueryHandler<OpenLiveConnectionQuery, IAsyncEnumerable<LiveEvent>> h, CancellationToken ct) =>
            {
                // No known end is an end now: a connection never outlives its sign-in.
                DateTimeOffset signInEnds = http.Features.Get<IAuthenticateResultFeature>()?.AuthenticateResult?.Properties?.ExpiresUtc ?? DateTimeOffset.MinValue;
                Result<IAsyncEnumerable<LiveEvent>> opened = await h.HandleAsync(new OpenLiveConnectionQuery(signInEnds, http.Abort), ct);
                if (opened.IsFailure)
                {
                    return opened.ToProblem();
                }

                // A proxy that collects a response before passing it on would hold the events back.
                http.Response.Headers["X-Accel-Buffering"] = "no";
                return TypedResults.ServerSentEvents(Sent(opened.Value!, ct));
            })
            .WithName("Conversations.Live");

        g.MapGet("/mine", async ([FromQuery] int? page, [FromQuery] int? pageSize, IQueryHandler<ListMyConversationsQuery, PageResponse<ConversationItem>> h,
                CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListMyConversationsQuery(page ?? 1, pageSize ?? 20), ct)))
            .RequirePermission(StudentsPermissions.MyChildrenView).WithName("Conversations.Mine");

        g.MapGet("/mine/unopened", async (IQueryHandler<ListUnopenedConversationsQuery, IReadOnlyList<UnopenedConversation>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListUnopenedConversationsQuery(), ct)))
            .RequirePermission(StudentsPermissions.MyChildrenView).WithName("Conversations.Unopened");

        g.MapGet("/branches/{branchId:guid}/inbox", async (Guid branchId, [FromQuery] int? page, [FromQuery] int? pageSize,
                IQueryHandler<GetBranchInboxQuery, PageResponse<ConversationItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetBranchInboxQuery(branchId, page ?? 1, pageSize ?? 20), ct)))
            .WithName("Conversations.BranchInbox");

        g.MapGet("/branches/{branchId:guid}/inbox/waiting", async (Guid branchId, IQueryHandler<CountWaitingConversationsQuery, WaitingConversations> h,
                CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new CountWaitingConversationsQuery(branchId), ct)))
            .WithName("Conversations.CountWaiting");

        // Goes by who was added: empty for everyone else.
        g.MapGet("/added", async ([FromQuery] int? page, [FromQuery] int? pageSize, IQueryHandler<ListAddedConversationsQuery, PageResponse<ConversationItem>> h,
                CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListAddedConversationsQuery(page ?? 1, pageSize ?? 20), ct)))
            .WithName("Conversations.Added");

        g.MapGet("/{id:guid}/members/candidates", async (Guid id, IQueryHandler<ListMemberCandidatesQuery, IReadOnlyList<ConversationPerson>> h,
                CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListMemberCandidatesQuery(id), ct)))
            .WithName("Conversations.ListMemberCandidates");

        g.MapPost("/{id:guid}/members", async (Guid id, [FromBody] AddMemberRequest body, ICommandHandler<AddMemberCommand, ConversationMember> h,
                CancellationToken ct) =>
                R.Created(await h.HandleAsync(new AddMemberCommand(id, body.UserId ?? Guid.Empty, body.Permission ?? string.Empty), ct),
                    _ => $"/api/v1/conversations/{id}"))
            .WithName("Conversations.AddMember");

        g.MapPut("/{id:guid}/members/{userId:guid}", async (Guid id, Guid userId, [FromBody] MemberPermissionRequest body,
                ICommandHandler<SetMemberPermissionCommand, ConversationMember> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new SetMemberPermissionCommand(id, userId, body.Permission ?? string.Empty), ct)))
            .WithName("Conversations.SetMemberPermission");

        g.MapPost("/{id:guid}/members/{userId:guid}/remove", async (Guid id, Guid userId, ICommandHandler<RemoveMemberCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new RemoveMemberCommand(id, userId), ct)))
            .WithName("Conversations.RemoveMember");

        g.MapPost("/{id:guid}/hide", async (Guid id, [FromBody] HideRequest body, ICommandHandler<HideConversationCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new HideConversationCommand(id, body.Reason?.Trim() ?? string.Empty), ct)))
            .WithName("Conversations.Hide");

        g.MapGet("/{id:guid}/move/candidates", async (Guid id, IQueryHandler<ListMoveCandidatesQuery, IReadOnlyList<ConversationStudent>> h,
                CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListMoveCandidatesQuery(id), ct)))
            .WithName("Conversations.ListMoveCandidates");

        g.MapPost("/{id:guid}/move", async (Guid id, [FromBody] MoveRequest body, ICommandHandler<MoveConversationCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new MoveConversationCommand(id, body.StudentId, body.Reason?.Trim() ?? string.Empty), ct)))
            .WithName("Conversations.Move");

        // No route permission here either: it goes by who the caller is, and the Platform Administrator holds every code.
        g.MapGet("/response-time", async (HttpContext http, IQueryHandler<GetResponseTimeQuery, ResponseTime> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new GetResponseTimeQuery(), ct), t => t.Version))
            .WithName("Conversations.GetResponseTime");

        g.MapPut("/response-time", async (HttpContext http, [FromBody] ResponseTimeRequest body, ICommandHandler<SetResponseTimeCommand, ResponseTime> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new SetResponseTimeCommand(body.WorkingDays, IfMatch.Read(http.Request)), ct), t => t.Version))
            .WithName("Conversations.SetResponseTime");
    }

    private static void MapActivityRequests(RouteGroupBuilder g)
    {
        // No route permission: who is a Supervisor of the student's branch follows from who they are.
        g.MapGet("/activity-requests/offer", async ([FromQuery] Guid studentId, IQueryHandler<GetActivityOfferQuery, ActivityOffer> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetActivityOfferQuery(studentId), ct)))
            .WithName("Conversations.GetActivityOffer");

        g.MapPost("/activity-requests", async ([FromBody] OpenActivityRequestRequest body, ICommandHandler<OpenActivityRequestCommand, ConversationDetails> h,
                CancellationToken ct) =>
                R.Created(await h.HandleAsync(new OpenActivityRequestCommand(
                    body.StudentId ?? Guid.Empty, body.Title ?? string.Empty, body.Activities ?? [], body.Message ?? string.Empty), ct),
                    c => $"/api/v1/conversations/{c.Id}"))
            .WithName("Conversations.OpenActivityRequest");

        g.MapGet("/activity-requests/to-do", async (IQueryHandler<ListActivitiesToDoQuery, IReadOnlyList<ActivitiesToDo>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListActivitiesToDoQuery(), ct)))
            .RequirePermission(StudentsPermissions.MyChildrenView).WithName("Conversations.ActivitiesToDo");

        g.MapPost("/{id:guid}/activities/{activityId:guid}/done", async (Guid id, Guid activityId, [FromBody] MarkDoneRequest body,
                ICommandHandler<MarkActivityDoneCommand, ActivityItem> h, CancellationToken ct) =>
                R.Created(await h.HandleAsync(new MarkActivityDoneCommand(id, activityId, body.Note, []), ct), _ => $"/api/v1/conversations/{id}"))
            .WithName("Conversations.MarkActivityDone");

        g.MapPost("/{id:guid}/activities/{activityId:guid}/done", async (Guid id, Guid activityId, [FromForm] string? note, IFormFileCollection files,
                HttpRequest request, ICommandHandler<MarkActivityDoneCommand, ActivityItem> h, CancellationToken ct) =>
            {
                // As in the JSON body: a guardian records nothing else, such as a score.
                FieldError[] unknown =
                [
                    .. request.Form.Keys.Where(k => !k.Equals("note", StringComparison.OrdinalIgnoreCase))
                        .Select(k => new FieldError(k, "validation.invalid", "Unknown field.")),
                ];
                return unknown.Length > 0
                    ? Result.Failure(new ValidationError(unknown)).ToProblem()
                    : R.Created(await h.HandleAsync(new MarkActivityDoneCommand(id, activityId, note, Uploads(files)), ct), _ => $"/api/v1/conversations/{id}");
            })
            .AcceptsFiles()
            .WithName("Conversations.MarkActivityDoneWithPhoto");

        g.MapPost("/{id:guid}/done-marks/{doneMarkId:guid}/remove", async (Guid id, Guid doneMarkId, ICommandHandler<RemoveDoneMarkCommand> h,
                CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new RemoveDoneMarkCommand(id, doneMarkId), ct)))
            .WithName("Conversations.RemoveDoneMark");
    }

    /// <summary>The files of a form, whatever their field is called; the form disposes them.</summary>
    private static AttachmentUpload[] Uploads(IFormFileCollection files) =>
        [.. files.Select(f => new AttachmentUpload(f.FileName, f.Length, f.OpenReadStream()))];

    private static async IAsyncEnumerable<SseItem<object>> Sent(IAsyncEnumerable<LiveEvent> events, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (LiveEvent e in events.WithCancellation(ct))
        {
            yield return new SseItem<object>(e.Data, e.Name);
        }
    }

    internal sealed record OpenQuestionRequest(Guid? StudentId, string? Title, string? Message);

    internal sealed record OpenActivityRequestRequest(Guid? StudentId, string? Title, IReadOnlyList<NewActivity>? Activities, string? Message);

    /// <summary>Any other field is refused: a guardian enters no score.</summary>
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record MarkDoneRequest(string? Note);

    internal sealed record WriteMessageRequest(string? Text);

    internal sealed record AddMemberRequest(Guid? UserId, string? Permission);

    internal sealed record MemberPermissionRequest(string? Permission);

    internal sealed record HideRequest(string? Reason);

    internal sealed record OpenReportDiscussionRequest(Guid? ReportId, string? Message);

    internal sealed record MoveRequest(Guid StudentId, string? Reason);

    internal sealed record ReadRequest(Guid? MessageId);

    /// <summary>Null leaves the response time empty; leaving the field out is a mistake, and refused.</summary>
    internal sealed record ResponseTimeRequest([property: JsonRequired] int? WorkingDays);
}

internal static class R
{
    public static RouteHandlerBuilder AcceptsFiles(this RouteHandlerBuilder route) => route
        .DisableAntiforgery()
        .WithMetadata(new RequestSizeLimitAttribute(AttachmentLimits.MaxRequestBytes))
        .WithFormOptions(multipartBodyLengthLimit: AttachmentLimits.MaxRequestBytes);

    public static IResult NoContent(Result result) => result.IsSuccess ? TypedResults.NoContent() : result.ToProblem();

    public static IResult Ok<T>(Result<T> result) => result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();

    public static IResult OkWithETag<T>(HttpContext http, Result<T> result, Func<T, uint> version)
    {
        if (result.IsSuccess)
        {
            IfMatch.WriteETag(http.Response, version(result.Value!));
        }

        return Ok(result);
    }

    public static IResult Created<T>(Result<T> result, Func<T, string> location) =>
        result.IsSuccess ? TypedResults.Created(location(result.Value!), result.Value) : result.ToProblem();
}
