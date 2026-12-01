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

/// <summary>Academic calendar (BR-EDU-001/002): company years and terms, and each branch's calendar.</summary>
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

        g.MapPost("/academic-years/{id:guid}/terms", async (Guid id, [FromBody] TermInput body, ICommandHandler<CreateCompanyTermCommand, TermItem> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new CreateCompanyTermCommand(id, body), ct)))
            .RequirePermission(EducationPermissions.CalendarManage).WithName("Education.CreateCompanyTerm");

        g.MapPut("/terms/{termId:guid}", async (Guid termId, HttpContext http, [FromBody] TermInput body, ICommandHandler<UpdateCompanyTermCommand, TermItem> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new UpdateCompanyTermCommand(termId, body, IfMatch.Read(http.Request)), ct)))
            .RequirePermission(EducationPermissions.CalendarManage).WithName("Education.UpdateCompanyTerm");

        g.MapDelete("/terms/{termId:guid}", async (Guid termId, ICommandHandler<DeleteCompanyTermCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new DeleteCompanyTermCommand(termId), ct)))
            .RequirePermission(EducationPermissions.CalendarManage).WithName("Education.DeleteCompanyTerm");

        g.MapGet("/branches/{branchId:guid}/calendar", async (Guid branchId, IQueryHandler<GetBranchCalendarQuery, BranchCalendar> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetBranchCalendarQuery(branchId), ct)))
            .RequireBranchPermission(EducationPermissions.CalendarView).WithName("Education.GetBranchCalendar");

        g.MapPost("/branches/{branchId:guid}/academic-years/{yearId:guid}/start", async (Guid branchId, Guid yearId, [FromQuery] bool? closeCurrent,
                ICommandHandler<StartBranchYearCommand, BranchCalendar> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new StartBranchYearCommand(branchId, yearId, closeCurrent ?? false), ct)))
            .RequireBranchPermission(EducationPermissions.CalendarManageBranch).WithName("Education.StartBranchYear");

        g.MapPost("/branches/{branchId:guid}/academic-years/{yearId:guid}/close", async (Guid branchId, Guid yearId,
                ICommandHandler<CloseBranchYearCommand, BranchCalendar> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new CloseBranchYearCommand(branchId, yearId), ct)))
            .RequireBranchPermission(EducationPermissions.CalendarManageBranch).WithName("Education.CloseBranchYear");

        g.MapPost("/branches/{branchId:guid}/academic-years/{yearId:guid}/reopen", async (Guid branchId, Guid yearId,
                ICommandHandler<ReopenBranchYearCommand, BranchCalendar> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ReopenBranchYearCommand(branchId, yearId), ct)))
            .RequirePermission(EducationPermissions.CalendarManage).WithName("Education.ReopenBranchYear");

        g.MapPost("/branches/{branchId:guid}/academic-years/{yearId:guid}/terms", async (Guid branchId, Guid yearId, [FromBody] TermInput body,
                ICommandHandler<CreateBranchTermCommand, TermItem> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new CreateBranchTermCommand(branchId, yearId, body), ct)))
            .RequireBranchPermission(EducationPermissions.CalendarManageBranch).WithName("Education.CreateBranchTerm");

        g.MapPut("/branches/{branchId:guid}/terms/{termId:guid}", async (Guid branchId, Guid termId, HttpContext http, [FromBody] TermInput body,
                ICommandHandler<UpdateBranchTermCommand, TermItem> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new UpdateBranchTermCommand(branchId, termId, body, IfMatch.Read(http.Request)), ct)))
            .RequireBranchPermission(EducationPermissions.CalendarManageBranch).WithName("Education.UpdateBranchTerm");

        g.MapDelete("/branches/{branchId:guid}/terms/{termId:guid}", async (Guid branchId, Guid termId, ICommandHandler<DeleteBranchTermCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new DeleteBranchTermCommand(branchId, termId), ct)))
            .RequireBranchPermission(EducationPermissions.CalendarManageBranch).WithName("Education.DeleteBranchTerm");
    }
}

/// <summary>Grade subjects and branch offerings (BR-EDU-006, BR-EDU-008).</summary>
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

        g.MapGet("/branches/{branchId:guid}/offerings", async (Guid branchId, [FromQuery] string? kind, [FromQuery] Guid? academicYearId,
                IQueryHandler<ListBranchOfferingsQuery, IReadOnlyList<OfferingItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListBranchOfferingsQuery(branchId, kind, academicYearId), ct)))
            .RequireBranchPermission(EducationPermissions.OfferingsView).WithName("Education.ListBranchOfferings");

        g.MapPut("/branches/{branchId:guid}/offerings", async (Guid branchId, [FromBody] OfferingInput body,
                ICommandHandler<SetBranchOfferingCommand, OfferingItem> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new SetBranchOfferingCommand(branchId, body), ct)))
            .RequireBranchPermission(EducationPermissions.OfferingsManage).WithName("Education.SetBranchOffering");

        g.MapGet("/offerings/matrix", async ([FromQuery] string? kind, [FromQuery] Guid? academicYearId,
                IQueryHandler<GetOfferingsMatrixQuery, SelectionMatrix> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetOfferingsMatrixQuery(kind ?? "Program", academicYearId), ct)))
            .RequirePermission(EducationPermissions.OfferingsView).WithName("Education.GetOfferingsMatrix");
    }
}

/// <summary>Facilities and groups (BR-EDU-009/010). Branch routes are scope checked: another branch answers 404.</summary>
internal sealed class FacilityGroupEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/education").WithTags("Education: facilities and groups");

        g.MapGet("/facilities", async ([FromQuery] Guid? branchId, [FromQuery] string? search, [FromQuery] string? status, [FromQuery] Guid? facilityTypeId,
                [FromQuery] int? page, [FromQuery] int? pageSize, IQueryHandler<ListFacilitiesQuery, PageResponse<FacilityItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListFacilitiesQuery(branchId, search, status, facilityTypeId, page ?? 1, pageSize ?? 50), ct)))
            .RequirePermission(EducationPermissions.FacilitiesView).WithName("Education.ListFacilities");

        g.MapPost("/branches/{branchId:guid}/facilities", async (Guid branchId, [FromBody] FacilityInput body,
                ICommandHandler<CreateFacilityCommand, FacilityDetails> h, CancellationToken ct) =>
                R.Created(await h.HandleAsync(new CreateFacilityCommand(branchId, body), ct), f => $"/api/v1/education/branches/{branchId}/facilities/{f.Id}"))
            .RequireBranchPermission(EducationPermissions.FacilitiesManage).WithName("Education.CreateFacility");

        g.MapGet("/branches/{branchId:guid}/facilities/{id:guid}", async (Guid branchId, Guid id, HttpContext http,
                IQueryHandler<GetFacilityQuery, FacilityDetails> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new GetFacilityQuery(branchId, id), ct), f => f.Version))
            .RequireBranchPermission(EducationPermissions.FacilitiesView).WithName("Education.GetFacility");

        g.MapPut("/branches/{branchId:guid}/facilities/{id:guid}", async (Guid branchId, Guid id, HttpContext http, [FromBody] FacilityInput body,
                ICommandHandler<UpdateFacilityCommand, FacilityDetails> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new UpdateFacilityCommand(branchId, id, body, IfMatch.Read(http.Request)), ct), f => f.Version))
            .RequireBranchPermission(EducationPermissions.FacilitiesManage).WithName("Education.UpdateFacility");

        g.MapPost("/branches/{branchId:guid}/facilities/{id:guid}/status", async (Guid branchId, Guid id, HttpContext http, [FromBody] FacilityStatusRequest body,
                ICommandHandler<SetFacilityStatusCommand, FacilityDetails> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new SetFacilityStatusCommand(branchId, id, body.Status, body.UnavailableFrom, body.UnavailableUntil,
                    body.ReasonAr, body.ReasonEn), ct), f => f.Version))
            .RequireBranchPermission(EducationPermissions.FacilitiesManage).WithName("Education.SetFacilityStatus");

        g.MapGet("/groups", async ([FromQuery] Guid? branchId, [FromQuery] Guid? academicYearId, [FromQuery] string? status, [FromQuery] string? search,
                [FromQuery] int? page, [FromQuery] int? pageSize, IQueryHandler<ListGroupsQuery, PageResponse<GroupItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListGroupsQuery(branchId, academicYearId, status, search, page ?? 1, pageSize ?? 50), ct)))
            .RequirePermission(EducationPermissions.GroupsView).WithName("Education.ListGroups");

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

    internal sealed record FacilityStatusRequest(string? Status, DateOnly? UnavailableFrom, DateOnly? UnavailableUntil, string? ReasonAr, string? ReasonEn);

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
