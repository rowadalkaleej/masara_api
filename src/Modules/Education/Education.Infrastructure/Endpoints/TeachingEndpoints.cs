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
                [FromQuery] int? page, [FromQuery] int? pageSize, [FromQuery] string? sort,
                IQueryHandler<ListTeachersQuery, PageResponse<TeacherItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListTeachersQuery(branchId, search, subjectId, gradeId, page ?? 1, pageSize ?? 20, sort), ct)))
            .RequireBranchPermission(EducationPermissions.TeachersView).WithName("Education.ListTeachers");

        g.MapGet("/lookup", async (Guid branchId, [FromQuery] Guid? gradeSubjectId, [FromQuery] Guid? gradeId, [FromQuery] Guid? subjectId,
                [FromQuery] string? search, [FromQuery] string? sort, IQueryHandler<TeacherLookupQuery, IReadOnlyList<TeacherOption>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new TeacherLookupQuery(branchId, gradeSubjectId, gradeId, subjectId, search, sort), ct)))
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

/// <summary>The specialists of a branch and their professional specializations. They need not be teachers.</summary>
internal sealed class SpecialistEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/education/branches/{branchId:guid}/specialists").WithTags("Education: specialists");

        g.MapGet("/", async (Guid branchId, [FromQuery] string? search, [FromQuery] int? page, [FromQuery] int? pageSize,
                [FromQuery] string? sort, IQueryHandler<ListSpecialistsQuery, PageResponse<SpecialistItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListSpecialistsQuery(branchId, search, page ?? 1, pageSize ?? 20, sort), ct)))
            .RequireBranchPermission(EducationPermissions.TeachersView).WithName("Education.ListSpecialists");

        g.MapPut("/{userId:guid}/specializations", async (Guid branchId, Guid userId, [FromBody] SetSpecializationsRequest body,
                ICommandHandler<SetSpecialistSpecializationsCommand, SpecialistItem> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new SetSpecialistSpecializationsCommand(branchId, userId, body.SpecializationIds), ct)))
            .RequireBranchPermission(EducationPermissions.TeachersManage).WithName("Education.SetSpecialistSpecializations");

        // Of both lists, so that it holds exactly the people the home page counts.
        app.MapGet("/api/v1/education/branches/{branchId:guid}/staff-without-specialization", async (Guid branchId,
                IQueryHandler<ListStaffWithoutSpecializationQuery, IReadOnlyList<StaffWithoutSpecialization>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListStaffWithoutSpecializationQuery(branchId), ct)))
            .WithTags("Education: specialists")
            .RequireBranchPermission(EducationPermissions.TeachersView).WithName("Education.ListStaffWithoutSpecialization");
    }

    internal sealed record SetSpecializationsRequest(IReadOnlyList<Guid>? SpecializationIds);
}

/// <summary>Teaching assignments (teachers plan T3): who teaches which grade subject or group, term by term.</summary>
internal sealed class TeachingAssignmentEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/education/branches/{branchId:guid}/assignments").WithTags("Education: teaching assignments");

        g.MapGet("/", async (Guid branchId, [FromQuery] Guid? academicYearId, [FromQuery] Guid? termId, [FromQuery] Guid? userId, [FromQuery] Guid? gradeId,
                [FromQuery] Guid? subjectId, [FromQuery] Guid? groupId, [FromQuery] string? kind,
                IQueryHandler<ListTeachingAssignmentsQuery, IReadOnlyList<TeachingAssignmentItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListTeachingAssignmentsQuery(branchId, academicYearId, termId, userId, gradeId, subjectId, groupId, kind), ct)))
            .RequireBranchPermission(EducationPermissions.AssignmentsView).WithName("Education.ListTeachingAssignments");

        g.MapGet("/coverage", async (Guid branchId, [FromQuery] Guid? academicYearId, [FromQuery] Guid? termId, [FromQuery] Guid? programId,
                IQueryHandler<GetTeachingCoverageQuery, TeachingCoverage> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetTeachingCoverageQuery(branchId, academicYearId, termId, programId), ct)))
            .RequireBranchPermission(EducationPermissions.AssignmentsView).WithName("Education.TeachingCoverage");

        g.MapPost("/", async (Guid branchId, [FromBody] TeachingAssignmentInput body,
                ICommandHandler<CreateTeachingAssignmentCommand, TeachingAssignmentSaved> h, CancellationToken ct) =>
                R.Created(await h.HandleAsync(new CreateTeachingAssignmentCommand(branchId, body), ct),
                    s => $"/api/v1/education/branches/{branchId}/assignments/{s.Assignment.Id}"))
            .RequireBranchPermission(EducationPermissions.AssignmentsManage).WithName("Education.CreateTeachingAssignment");

        g.MapPost("/copy", async (Guid branchId, [FromBody] CopyAssignmentsRequest body,
                ICommandHandler<CopyTeachingAssignmentsCommand, CopyTeachingAssignmentsResult> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new CopyTeachingAssignmentsCommand(branchId, body.FromAcademicYearId, body.ToAcademicYearId, body.Ids), ct)))
            .RequireBranchPermission(EducationPermissions.AssignmentsManage).WithName("Education.CopyTeachingAssignments");

        g.MapPut("/{id:guid}", async (Guid branchId, Guid id, HttpContext http, [FromBody] UpdateAssignmentRequest body,
                ICommandHandler<UpdateTeachingAssignmentCommand, TeachingAssignmentItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new UpdateTeachingAssignmentCommand(branchId, id, body.Role, body.Note, body.EndTermId,
                    IfMatch.Read(http.Request)), ct), a => a.Version))
            .RequireBranchPermission(EducationPermissions.AssignmentsManage).WithName("Education.UpdateTeachingAssignment");

        g.MapPost("/{id:guid}/end", async (Guid branchId, Guid id, [FromBody] EndAssignmentRequest body,
                ICommandHandler<EndTeachingAssignmentCommand, EndTeachingAssignmentResult> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new EndTeachingAssignmentCommand(branchId, id, body.TermId), ct)))
            .RequireBranchPermission(EducationPermissions.AssignmentsManage).WithName("Education.EndTeachingAssignment");

        g.MapDelete("/{id:guid}", async (Guid branchId, Guid id, ICommandHandler<DeleteTeachingAssignmentCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new DeleteTeachingAssignmentCommand(branchId, id), ct)))
            .RequireBranchPermission(EducationPermissions.AssignmentsManage).WithName("Education.DeleteTeachingAssignment");
    }

    internal sealed record CopyAssignmentsRequest(Guid FromAcademicYearId, Guid ToAcademicYearId, IReadOnlyList<Guid>? Ids);

    internal sealed record UpdateAssignmentRequest(string? Role, string? Note, Guid? EndTermId);

    internal sealed record EndAssignmentRequest(Guid TermId);
}

/// <summary>"My teaching" (teachers plan T4): the caller's own specialization and assignments in a branch.</summary>
internal sealed class MyTeachingEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app) =>
        app.MapGet("/api/v1/education/me/teaching", async ([FromQuery] Guid branchId, [FromQuery] Guid? academicYearId, [FromQuery] Guid? termId,
                IQueryHandler<GetMyTeachingQuery, MyTeaching> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetMyTeachingQuery(branchId, academicYearId, termId), ct)))
            .WithTags("Education: teaching assignments")
            .RequirePermission(EducationPermissions.AssignmentsViewAssigned).WithName("Education.MyTeaching");
}
