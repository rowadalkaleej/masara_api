using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using Identity.Contracts.Parents;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Students.Contracts;
using Students.Contracts.Families;

namespace Students.Infrastructure.Endpoints;

/// <summary>Guardians, brothers and sisters, and the relations view of a student (students plan ST2).</summary>
internal sealed class StudentFamilyEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/students/{id:guid}").WithTags("Students: family").RequireAuthorization();

        g.MapGet("/parents", async (Guid id, IQueryHandler<ListGuardiansQuery, IReadOnlyList<GuardianItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListGuardiansQuery(id), ct)))
            .WithName("Students.ListGuardians");

        g.MapPost("/parents", async (Guid id, [FromBody] AddGuardianRequest body, ICommandHandler<AddGuardianCommand, GuardianItem> h, CancellationToken ct) =>
                R.Created(await h.HandleAsync(new AddGuardianCommand(id, body.UserId, body.Parent, body.Link ?? new GuardianLinkInput(null)), ct),
                    x => $"/api/v1/students/{id}/parents/{x.UserId}"))
            .WithName("Students.AddGuardian");

        g.MapPut("/parents/{userId:guid}", async (Guid id, Guid userId, [FromBody] UpdateGuardianRequest body,
                ICommandHandler<UpdateGuardianCommand, GuardianItem> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new UpdateGuardianCommand(id, userId, body.Parent, body.ParentVersion, body.Link ?? new GuardianLinkInput(null)), ct)))
            .WithName("Students.UpdateGuardian");

        g.MapDelete("/parents/{userId:guid}", async (Guid id, Guid userId, ICommandHandler<RemoveGuardianCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new RemoveGuardianCommand(id, userId), ct)))
            .WithName("Students.RemoveGuardian");

        g.MapGet("/relations", async (Guid id, IQueryHandler<GetStudentRelationsQuery, StudentRelations> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetStudentRelationsQuery(id), ct)))
            .WithName("Students.Relations");

        g.MapPost("/siblings", async (Guid id, [FromBody] AddSiblingRequest body, ICommandHandler<AddSiblingCommand, IReadOnlyList<SiblingItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new AddSiblingCommand(id, body.StudentId ?? Guid.Empty), ct)))
            .WithName("Students.AddSibling");

        g.MapDelete("/siblings/{otherId:guid}", async (Guid id, Guid otherId, ICommandHandler<RemoveSiblingCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new RemoveSiblingCommand(id, otherId), ct)))
            .WithName("Students.RemoveSibling");
    }

    internal sealed record AddGuardianRequest(Guid? UserId, ParentAccountInput? Parent, GuardianLinkInput? Link);

    internal sealed record UpdateGuardianRequest(ParentAccountInput? Parent, uint? ParentVersion, GuardianLinkInput? Link);

    internal sealed record AddSiblingRequest(Guid? StudentId);
}

/// <summary>The Parents page of a branch and the family record (students plan ST2).</summary>
internal sealed class ParentEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/students/branches/{branchId:guid}/parents").WithTags("Students: parents");

        g.MapGet("/", async (Guid branchId, [FromQuery] string? search, [FromQuery] int? page, [FromQuery] int? pageSize,
                [FromQuery] string? sort, IQueryHandler<ListParentsQuery, PageResponse<ParentListItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListParentsQuery(branchId, search, page ?? 1, pageSize ?? 20, sort), ct)))
            .RequireBranchPermission(StudentsPermissions.ParentsManage).WithName("Students.ListParents");

        g.MapGet("/find", async (Guid branchId, [FromQuery] string? nationalId, [FromQuery] string? phone, [FromQuery] string? email,
                IQueryHandler<FindParentQuery, ParentAccount> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new FindParentQuery(branchId, nationalId, phone, email), ct)))
            .RequireBranchPermission(StudentsPermissions.ParentsManage).WithName("Students.FindParent");

        g.MapGet("/{userId:guid}", async (Guid branchId, Guid userId, IQueryHandler<GetParentQuery, ParentDetails> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetParentQuery(branchId, userId), ct)))
            .RequireBranchPermission(StudentsPermissions.ParentsManage).WithName("Students.GetParent");

        RouteGroupBuilder f = app.MapGroup("/api/v1/students/families").WithTags("Students: family").RequireAuthorization();

        f.MapGet("/names", async ([FromQuery] Guid[]? ids, IQueryHandler<NameFamiliesQuery, IReadOnlyList<FamilyName>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new NameFamiliesQuery(ids ?? []), ct)))
            .WithName("Students.NameFamilies");

        f.MapGet("/{id:guid}", async (Guid id, HttpContext http, IQueryHandler<GetFamilyQuery, FamilyDetails> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new GetFamilyQuery(id), ct), x => x.Version))
            .WithName("Students.GetFamily");

        f.MapPut("/{id:guid}", async (Guid id, [FromBody] FamilyInput body, HttpContext http, ICommandHandler<UpdateFamilyCommand, FamilyDetails> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new UpdateFamilyCommand(id, body, IfMatch.Read(http.Request)), ct), x => x.Version))
            .WithName("Students.UpdateFamily");
    }
}
