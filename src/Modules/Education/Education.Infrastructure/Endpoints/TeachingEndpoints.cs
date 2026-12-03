using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Education.Contracts;
using Education.Contracts.Teaching;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Education.Infrastructure.Endpoints;

/// <summary>Teachers (teachers plan T2): users who hold <c>education.teaching.assignable</c> in the branch and their
/// specialization. Profile fields are edited on the user (Identity).</summary>
internal sealed class TeacherEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/education/branches/{branchId:guid}/teachers").WithTags("Education: teachers");

        g.MapGet("/", async (Guid branchId, [FromQuery] string? search, [FromQuery] Guid? subjectId, [FromQuery] Guid? gradeId,
                [FromQuery] int? page, [FromQuery] int? pageSize, IQueryHandler<ListTeachersQuery, PageResponse<TeacherItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListTeachersQuery(branchId, search, subjectId, gradeId, page ?? 1, pageSize ?? 20), ct)))
            .RequireBranchPermission(EducationPermissions.TeachersView).WithName("Education.ListTeachers");

        g.MapGet("/lookup", async (Guid branchId, [FromQuery] Guid? gradeSubjectId, [FromQuery] Guid? gradeId, [FromQuery] Guid? subjectId,
                [FromQuery] string? search, IQueryHandler<TeacherLookupQuery, IReadOnlyList<TeacherOption>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new TeacherLookupQuery(branchId, gradeSubjectId, gradeId, subjectId, search), ct)))
            .RequireBranchPermission(EducationPermissions.AssignmentsView).WithName("Education.TeacherLookup");

        g.MapPost("/", async (Guid branchId, [FromBody] CreateTeacherRequest body, HttpContext http,
                ICommandHandler<CreateTeacherCommand, TeacherDetails> h, CancellationToken ct) =>
            {
                Result<TeacherDetails> result = await h.HandleAsync(new CreateTeacherCommand(branchId,
                    body.Person ?? new TeacherPersonInput(null, null, null, null, null, null, null, null, null, null, null),
                    body.Specialization ?? new TeacherSpecializationInput(null, null, null, null),
                    body.OtherBranchIds, body.RoleId, body.SendInvitation ?? true), ct);
                if (result.IsSuccess)
                {
                    // The temporary password, when there is one, is shown once: keep it out of every cache.
                    http.Response.Headers.CacheControl = "no-store";
                }

                return R.Created(result, t => $"/api/v1/education/branches/{branchId}/teachers/{t.UserId}");
            })
            .RequireBranchPermission(EducationPermissions.TeachersManage).WithName("Education.CreateTeacher");

        g.MapGet("/{userId:guid}", async (Guid branchId, Guid userId, IQueryHandler<GetTeacherQuery, TeacherDetails> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetTeacherQuery(branchId, userId), ct)))
            .RequireBranchPermission(EducationPermissions.TeachersView).WithName("Education.GetTeacher");

        g.MapPut("/{userId:guid}/specialization", async (Guid branchId, Guid userId, [FromBody] TeacherSpecializationInput body,
                ICommandHandler<SetTeacherSpecializationCommand, TeacherDetails> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new SetTeacherSpecializationCommand(branchId, userId, body), ct)))
            .RequireBranchPermission(EducationPermissions.TeachersManage).WithName("Education.SetTeacherSpecialization");
    }

    internal sealed record CreateTeacherRequest(
        TeacherPersonInput? Person,
        TeacherSpecializationInput? Specialization,
        IReadOnlyList<Guid>? OtherBranchIds,
        Guid? RoleId,
        bool? SendInvitation);
}
