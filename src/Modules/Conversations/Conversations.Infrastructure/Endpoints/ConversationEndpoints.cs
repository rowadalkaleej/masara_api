using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Conversations.Contracts;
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
                R.Created(await h.HandleAsync(new OpenQuestionCommand(body.StudentId ?? Guid.Empty, body.Title ?? string.Empty, body.Message ?? string.Empty), ct),
                    c => $"/api/v1/conversations/{c.Id}"))
            .RequirePermission(StudentsPermissions.MyChildrenView).WithName("Conversations.OpenQuestion");

        g.MapGet("/{id:guid}", async (Guid id, IQueryHandler<GetConversationQuery, ConversationDetails> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetConversationQuery(id), ct)))
            .WithName("Conversations.Get");

        g.MapPost("/{id:guid}/messages", async (Guid id, [FromBody] WriteMessageRequest body, ICommandHandler<WriteMessageCommand, ConversationMessageItem> h,
                CancellationToken ct) =>
                R.Created(await h.HandleAsync(new WriteMessageCommand(id, body.Text ?? string.Empty), ct), _ => $"/api/v1/conversations/{id}"))
            .WithName("Conversations.WriteMessage");

        g.MapGet("/mine", async ([FromQuery] int? page, [FromQuery] int? pageSize, IQueryHandler<ListMyConversationsQuery, PageResponse<ConversationItem>> h,
                CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListMyConversationsQuery(page ?? 1, pageSize ?? 20), ct)))
            .RequirePermission(StudentsPermissions.MyChildrenView).WithName("Conversations.Mine");

        g.MapGet("/branches/{branchId:guid}/inbox", async (Guid branchId, [FromQuery] int? page, [FromQuery] int? pageSize,
                IQueryHandler<GetBranchInboxQuery, PageResponse<ConversationItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetBranchInboxQuery(branchId, page ?? 1, pageSize ?? 20), ct)))
            .WithName("Conversations.BranchInbox");
    }

    internal sealed record OpenQuestionRequest(Guid? StudentId, string? Title, string? Message);

    internal sealed record WriteMessageRequest(string? Text);
}

internal static class R
{
    public static IResult Ok<T>(Result<T> result) => result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();

    public static IResult Created<T>(Result<T> result, Func<T, string> location) =>
        result.IsSuccess ? TypedResults.Created(location(result.Value!), result.Value) : result.ToProblem();
}
