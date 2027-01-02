using BuildingBlocks.Auditing;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Education.Contracts;
using Education.Contracts.Calendar;
using Education.Contracts.Operations;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Education.Infrastructure.Endpoints;

/// <summary>Academic calendar (BR-EDU-001/002): one calendar of years and terms for every branch.</summary>
internal sealed class CalendarEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/education").WithTags("Education: calendar");

        g.MapGet("/academic-years", async ([FromQuery] bool? includeArchived, IQueryHandler<ListAcademicYearsQuery, IReadOnlyList<AcademicYearItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListAcademicYearsQuery(includeArchived ?? false), ct)))
            .RequirePermission(EducationPermissions.CalendarView).WithName("Education.ListAcademicYears");

        g.MapGet("/academic-years/{id:guid}", async (Guid id, HttpContext http, IQueryHandler<GetAcademicYearQuery, AcademicYearDetails> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new GetAcademicYearQuery(id), ct), y => y.Version))
            .RequirePermission(EducationPermissions.CalendarView).WithName("Education.GetAcademicYear");

        g.MapPost("/academic-years", async ([FromBody] AcademicYearInput body, ICommandHandler<CreateAcademicYearCommand, AcademicYearDetails> h, CancellationToken ct) =>
                R.Created(await h.HandleAsync(new CreateAcademicYearCommand(body), ct), y => $"/api/v1/education/academic-years/{y.Id}"))
            .RequirePermission(EducationPermissions.CalendarManage).WithName("Education.CreateAcademicYear");

        g.MapPut("/academic-years/{id:guid}", async (Guid id, HttpContext http, [FromBody] AcademicYearInput body,
                ICommandHandler<UpdateAcademicYearCommand, AcademicYearDetails> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new UpdateAcademicYearCommand(id, body, IfMatch.Read(http.Request)), ct), y => y.Version))
            .RequirePermission(EducationPermissions.CalendarManage).WithName("Education.UpdateAcademicYear");

        g.MapPost("/academic-years/{id:guid}/{action:regex(^(activate|complete|archive)$)}", async (Guid id, string action, HttpContext http,
                ICommandHandler<ChangeAcademicYearStatusCommand, AcademicYearDetails> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new ChangeAcademicYearStatusCommand(id, action), ct), y => y.Version))
            .RequirePermission(EducationPermissions.CalendarManage).WithName("Education.ChangeAcademicYearStatus");

        g.MapPost("/academic-years/{id:guid}/terms", async (Guid id, [FromBody] TermInput body, ICommandHandler<CreateTermCommand, TermItem> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new CreateTermCommand(id, body), ct)))
            .RequirePermission(EducationPermissions.CalendarManage).WithName("Education.CreateTerm");

        g.MapPut("/terms/{termId:guid}", async (Guid termId, HttpContext http, [FromBody] TermInput body, ICommandHandler<UpdateTermCommand, TermItem> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new UpdateTermCommand(termId, body, IfMatch.Read(http.Request)), ct)))
            .RequirePermission(EducationPermissions.CalendarManage).WithName("Education.UpdateTerm");

        g.MapDelete("/terms/{termId:guid}", async (Guid termId, ICommandHandler<DeleteTermCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new DeleteTermCommand(termId), ct)))
            .RequirePermission(EducationPermissions.CalendarManage).WithName("Education.DeleteTerm");
    }
}

/// <summary>A branch's school days, school day length and days off. A Day off is added with the time-off action of the host,
/// which an absence shares.</summary>
internal sealed class BranchCalendarEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/education/branches/{branchId:guid}").WithTags("Education: branch calendar");

        g.MapGet("/calendar-settings", async (Guid branchId, HttpContext http,
                IQueryHandler<GetBranchCalendarSettingsQuery, BranchCalendarSettingsDetails> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new GetBranchCalendarSettingsQuery(branchId), ct), s => s.Version))
            .RequireBranchPermission(EducationPermissions.BranchCalendarManage).WithName("Education.GetBranchCalendarSettings");

        g.MapPut("/calendar-settings/school-days", async (Guid branchId, HttpContext http, [FromBody] SchoolDaysRequest body,
                ICommandHandler<SetSchoolDaysCommand, BranchCalendarSettingsDetails> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new SetSchoolDaysCommand(branchId, body.Days, IfMatch.Read(http.Request)), ct), s => s.Version))
            .RequireBranchPermission(EducationPermissions.BranchCalendarManage).WithName("Education.SetSchoolDays");

        g.MapPut("/calendar-settings/school-day-length", async (Guid branchId, HttpContext http, [FromBody] SchoolDayLengthRequest body,
                ICommandHandler<SetSchoolDayLengthCommand, BranchCalendarSettingsDetails> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new SetSchoolDayLengthCommand(branchId, body.Minutes, IfMatch.Read(http.Request)), ct), s => s.Version))
            .RequireBranchPermission(EducationPermissions.BranchCalendarManage).WithName("Education.SetSchoolDayLength");

        g.MapGet("/days-off", async (Guid branchId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to,
                IQueryHandler<ListDaysOffQuery, IReadOnlyList<DayOffItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListDaysOffQuery(branchId, from, to), ct)))
            .RequireBranchPermission(EducationPermissions.BranchCalendarManage).WithName("Education.ListDaysOff");

        g.MapPut("/days-off/{id:guid}", async (Guid branchId, Guid id, HttpContext http, [FromBody] DayOffRequest body,
                ICommandHandler<UpdateDayOffCommand, DayOffItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(
                    new UpdateDayOffCommand(branchId, id, body.NameAr, body.NameEn, body.StartDate, body.EndDate, IfMatch.Read(http.Request)), ct), d => d.Version))
            .RequireBranchPermission(EducationPermissions.BranchCalendarManage).WithName("Education.UpdateDayOff");

        g.MapDelete("/days-off/{id:guid}", async (Guid branchId, Guid id, ICommandHandler<RemoveDayOffCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new RemoveDayOffCommand(branchId, id), ct)))
            .RequireBranchPermission(EducationPermissions.BranchCalendarManage).WithName("Education.RemoveDayOff");
    }

    internal sealed record SchoolDaysRequest(IReadOnlyList<string>? Days);

    internal sealed record SchoolDayLengthRequest(int? Minutes);

    internal sealed record DayOffRequest(string? NameAr, string? NameEn, DateOnly? StartDate, DateOnly? EndDate);
}

/// <summary>Grade subjects (BR-EDU-006).</summary>
internal sealed class StructureEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/education").WithTags("Education: structure");

        g.MapGet("/grade-subjects", async ([FromQuery] Guid? gradeId, [FromQuery] Guid? subjectId, [FromQuery] Guid? programId, [FromQuery] bool? allPrograms,
                [FromQuery] Guid? termId, IQueryHandler<ListGradeSubjectsQuery, IReadOnlyList<GradeSubjectItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListGradeSubjectsQuery(gradeId, subjectId, programId, allPrograms ?? false, termId), ct)))
            .RequirePermission(EducationPermissions.StructureView).WithName("Education.ListGradeSubjects");

        g.MapGet("/grade-subjects/terms", async (IQueryHandler<ListGradeSubjectTermsQuery, IReadOnlyList<GradeSubjectTermItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListGradeSubjectTermsQuery(), ct)))
            .RequirePermission(EducationPermissions.StructureView).WithName("Education.ListGradeSubjectTerms");

        g.MapPut("/grade-subjects/grades/{gradeId:guid}", async (Guid gradeId, [FromQuery] Guid? programId, [FromQuery] Guid? termId,
                [FromBody] IReadOnlyList<GradeSubjectCell> body, ICommandHandler<SetGradeSubjectsCommand, IReadOnlyList<GradeSubjectItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new SetGradeSubjectsCommand(gradeId, programId, body, termId), ct)))
            .RequirePermission(EducationPermissions.StructureManage).WithName("Education.SetGradeSubjects");

        g.MapPut("/grade-subjects/subjects/{subjectId:guid}", async (Guid subjectId, [FromQuery] Guid? programId, [FromQuery] Guid? termId,
                [FromBody] IReadOnlyList<SubjectGradeCell> body, ICommandHandler<SetSubjectGradesCommand, IReadOnlyList<GradeSubjectItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new SetSubjectGradesCommand(subjectId, programId, body, termId), ct)))
            .RequirePermission(EducationPermissions.StructureManage).WithName("Education.SetSubjectGrades");

        // Students plan S15: the subject scale and its term components.
        g.MapGet("/grade-subjects/{id:guid}/scale", async (Guid id, HttpContext http, IQueryHandler<GetGradeSubjectScaleQuery, GradeSubjectScale> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new GetGradeSubjectScaleQuery(id), ct), s => s.Version))
            .RequirePermission(EducationPermissions.StructureView).WithName("Education.GetGradeSubjectScale");

        g.MapPut("/grade-subjects/{id:guid}/scale", async (Guid id, [FromBody] ScaleRequest body, HttpContext http,
                ICommandHandler<SetGradeSubjectScaleCommand, GradeSubjectScale> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new SetGradeSubjectScaleCommand(id, body.MaxMark, body.PassMark, body.CreditHours, body.Weight,
                    body.ResultLayout, body.Components ?? [], IfMatch.Read(http.Request)), ct), s => s.Version))
            .RequirePermission(EducationPermissions.StructureManage).WithName("Education.SetGradeSubjectScale");
    }

    internal sealed record ScaleRequest(
        decimal MaxMark, decimal PassMark, decimal? CreditHours, decimal? Weight, string? ResultLayout, IReadOnlyList<ScaleComponentInput>? Components);
}

/// <summary>Groups (BR-EDU-010). Branch routes are scope checked: another branch answers 404.</summary>
internal sealed class GroupEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/education").WithTags("Education: groups");

        g.MapGet("/groups", async ([FromQuery] Guid? branchId, [FromQuery] Guid? academicYearId, [FromQuery] string? status, [FromQuery] string? search,
                [FromQuery] int? page, [FromQuery] int? pageSize, IQueryHandler<ListGroupsQuery, PageResponse<GroupItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListGroupsQuery(branchId, academicYearId, status, search, page ?? 1, pageSize ?? 50), ct)))
            .RequirePermission(EducationPermissions.GroupsView).WithName("Education.ListGroups");

        g.MapGet("/groups/names", async ([FromQuery] Guid[]? ids, IQueryHandler<NameGroupsQuery, IReadOnlyList<GroupName>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new NameGroupsQuery(ids ?? []), ct)))
            .RequirePermission(EducationPermissions.GroupsView).WithName("Education.NameGroups");

        // The address names no branch: the handler checks the permissions in that of the group, and answers 404 without them.
        g.MapGet("/groups/{id:guid}/history", async (Guid id, [FromQuery] int? page, [FromQuery] int? pageSize,
                IQueryHandler<ListGroupHistoryQuery, PageResponse<AuditEntry>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListGroupHistoryQuery(id, page ?? 1, pageSize ?? 20), ct)))
            .RequireAuthorization().WithName("Education.ListGroupHistory");

        g.MapPost("/branches/{branchId:guid}/groups", async (Guid branchId, [FromBody] GroupInput body,
                ICommandHandler<CreateGroupCommand, GroupDetails> h, CancellationToken ct) =>
                R.Created(await h.HandleAsync(new CreateGroupCommand(branchId, body), ct), x => $"/api/v1/education/branches/{branchId}/groups/{x.Id}"))
            .RequireBranchPermission(EducationPermissions.GroupsManage).WithName("Education.CreateGroup");

        g.MapPost("/branches/{branchId:guid}/groups/copy", async (Guid branchId, [FromBody] CopyGroupsRequest body,
                ICommandHandler<CopyGroupsCommand, CopyGroupsResult> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new CopyGroupsCommand(branchId, body.TargetAcademicYearId, body.GroupIds ?? []), ct)))
            .RequireBranchPermission(EducationPermissions.GroupsManage).WithName("Education.CopyGroups");

        g.MapGet("/branches/{branchId:guid}/groups/{id:guid}", async (Guid branchId, Guid id, HttpContext http,
                IQueryHandler<GetGroupQuery, GroupDetails> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new GetGroupQuery(branchId, id), ct), x => x.Version))
            .RequireBranchPermission(EducationPermissions.GroupsView).WithName("Education.GetGroup");

        g.MapPut("/branches/{branchId:guid}/groups/{id:guid}", async (Guid branchId, Guid id, HttpContext http, [FromBody] GroupInput body,
                ICommandHandler<UpdateGroupCommand, GroupDetails> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new UpdateGroupCommand(branchId, id, body, IfMatch.Read(http.Request)), ct), x => x.Version))
            .RequireBranchPermission(EducationPermissions.GroupsManage).WithName("Education.UpdateGroup");

        g.MapPost("/branches/{branchId:guid}/groups/{id:guid}/status", async (Guid branchId, Guid id, HttpContext http, [FromBody] GroupStatusRequest body,
                ICommandHandler<SetGroupStatusCommand, GroupDetails> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new SetGroupStatusCommand(branchId, id, body.Status), ct), x => x.Version))
            .RequireBranchPermission(EducationPermissions.GroupsManage).WithName("Education.SetGroupStatus");
    }

    internal sealed record GroupStatusRequest(string? Status);

    internal sealed record CopyGroupsRequest(Guid TargetAcademicYearId, IReadOnlyList<Guid>? GroupIds);
}

internal static class R
{
    public static IResult Ok<T>(Result<T> result) => result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();

    public static IResult NoContent(Result result) => result.IsSuccess ? TypedResults.NoContent() : result.ToProblem();

    public static IResult Created<T>(Result<T> result, Func<T, string> location) =>
        result.IsSuccess ? TypedResults.Created(location(result.Value!), result.Value) : result.ToProblem();

    public static IResult OkWithETag<T>(HttpContext http, Result<T> result, Func<T, uint> version)
    {
        if (result.IsSuccess)
        {
            IfMatch.WriteETag(http.Response, version(result.Value!));
        }

        return Ok(result);
    }
}
