using BuildingBlocks.Auditing;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;
using Students.Contracts;
using Students.Contracts.Lists;
using Students.Contracts.Students;

namespace Students.Infrastructure.Endpoints;

/// <summary>
/// Students (students plan ST1). Routes by student id need a sign-in only: the handler checks the permission in
/// the student's own branch and answers 404 outside it, so a user working in another branch is not refused by the
/// active-branch check.
/// </summary>
internal sealed class StudentEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/students").WithTags("Students").RequireAuthorization();

        g.MapGet("/", async ([FromQuery] Guid branchId, [FromQuery] string? search, [FromQuery] string? status, [FromQuery] int? page, [FromQuery] int? pageSize,
                [FromQuery] Guid? academicYearId, [FromQuery] Guid? gradeId, [FromQuery] Guid? groupId, [FromQuery] string? sort,
                IQueryHandler<ListStudentsQuery, PageResponse<StudentListItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListStudentsQuery(branchId, search, status, page ?? 1, pageSize ?? 20, academicYearId, gradeId, groupId, sort), ct)))
            .WithName("Students.List");

        g.MapGet("/assigned", async ([FromQuery] Guid branchId, [FromQuery] string? search, [FromQuery] int? page, [FromQuery] int? pageSize, [FromQuery] Guid? groupId,
                [FromQuery] string? sort, IQueryHandler<ListAssignedStudentsQuery, PageResponse<StudentListItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListAssignedStudentsQuery(branchId, search, page ?? 1, pageSize ?? 20, groupId, sort), ct)))
            .WithName("Students.ListAssigned");

        g.MapPost("/", async ([FromBody] RegisterStudentRequest body, ICommandHandler<RegisterStudentCommand, StudentDetails> h, CancellationToken ct) =>
                R.Created(await h.HandleAsync(new RegisterStudentCommand(body.BranchId ?? Guid.Empty, body.Student!, body.Status, body.Guardians), ct), s => $"/api/v1/students/{s.Id}"))
            .WithName("Students.Register");

        g.MapGet("/{id:guid}", async (Guid id, HttpContext http, IQueryHandler<GetStudentQuery, StudentDetails> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new GetStudentQuery(id), ct), s => s.Version))
            .WithName("Students.Get");

        g.MapPut("/{id:guid}", async (Guid id, [FromBody] StudentInput body, HttpContext http, ICommandHandler<UpdateStudentCommand, StudentDetails> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new UpdateStudentCommand(id, body, IfMatch.Read(http.Request)), ct), s => s.Version))
            .WithName("Students.Update");

        g.MapPut("/{id:guid}/status", async (Guid id, [FromBody] StatusRequest body, HttpContext http, ICommandHandler<SetStudentStatusCommand, StudentDetails> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new SetStudentStatusCommand(id, body.Status), ct), s => s.Version))
            .WithName("Students.SetStatus");

        // They keep the guardians out and let them in again, so unlike the other routes of a student these two ask for their permission themselves.
        g.MapPost("/{id:guid}/suspension", async (Guid id, [FromBody] SuspensionRequest body, HttpContext http, ICommandHandler<SuspendStudentCommand, StudentDetails> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new SuspendStudentCommand(id, body.Reason), ct), s => s.Version))
            .RequirePermission(StudentsPermissions.StudentsSuspend)
            .WithName("Students.Suspend");

        g.MapPost("/{id:guid}/suspension/lift", async (Guid id, HttpContext http, ICommandHandler<LiftSuspensionCommand, StudentDetails> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new LiftSuspensionCommand(id), ct), s => s.Version))
            .RequirePermission(StudentsPermissions.StudentsSuspend)
            .WithName("Students.LiftSuspension");

        g.MapGet("/{id:guid}/suspensions", async (Guid id, IQueryHandler<ListSuspensionsQuery, IReadOnlyList<SuspensionItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListSuspensionsQuery(id), ct)))
            .WithName("Students.ListSuspensions");

        g.MapGet("/{id:guid}/history", async (Guid id, [FromQuery] int? page, [FromQuery] int? pageSize,
                IQueryHandler<ListStudentHistoryQuery, PageResponse<AuditEntry>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListStudentHistoryQuery(id, page ?? 1, pageSize ?? 20), ct)))
            .WithName("Students.ListHistory");

        g.MapGet("/{id:guid}/photo", async (Guid id, HttpContext http, IQueryHandler<GetStudentPhotoQuery, StudentPhoto> h, CancellationToken ct) =>
            {
                Result<StudentPhoto> result = await h.HandleAsync(new GetStudentPhotoQuery(id), ct);
                if (result.IsFailure)
                {
                    return result.ToProblem();
                }

                http.Response.Headers.CacheControl = "private, no-cache";
                http.Response.Headers.XContentTypeOptions = "nosniff";
                return TypedResults.Stream(result.Value!.Content, result.Value.ContentType);
            })
            .WithName("Students.GetPhoto");

        g.MapPut("/{id:guid}/photo", SetPhotoAsync)
            .DisableAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(SetStudentPhotoCommand.MaxBytes + 64 * 1024))
            .WithName("Students.SetPhoto");

        g.MapDelete("/{id:guid}/photo", async (Guid id, ICommandHandler<RemoveStudentPhotoCommand, StudentDetails> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new RemoveStudentPhotoCommand(id), ct)))
            .WithName("Students.RemovePhoto");

        // Students plan G3: the ID number changes only with the code sent to the primary guardian.
        g.MapPost("/{id:guid}/id-number/code", async (Guid id, ICommandHandler<RequestStudentIdCodeCommand, StudentIdCodeSent> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new RequestStudentIdCodeCommand(id), ct)))
            .WithName("Students.RequestIdChangeCode");

        g.MapPut("/{id:guid}/id-number", async (Guid id, [FromBody] IdChangeRequest body, HttpContext http,
                ICommandHandler<ChangeStudentIdCommand, StudentDetails> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new ChangeStudentIdCommand(id, body.IdType ?? string.Empty, body.IdNumber ?? string.Empty, body.Code ?? string.Empty), ct),
                    s => s.Version))
            .WithName("Students.ChangeIdNumber");

        g.MapGet("/{id:guid}/previous-schools", async (Guid id, IQueryHandler<ListPreviousSchoolsQuery, IReadOnlyList<PreviousSchoolItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListPreviousSchoolsQuery(id), ct)))
            .WithName("Students.ListPreviousSchools");

        g.MapPost("/{id:guid}/previous-schools", async (Guid id, [FromBody] PreviousSchoolInput body, ICommandHandler<AddPreviousSchoolCommand, PreviousSchoolItem> h, CancellationToken ct) =>
                R.Created(await h.HandleAsync(new AddPreviousSchoolCommand(id, body), ct), p => $"/api/v1/students/{id}/previous-schools/{p.Id}"))
            .WithName("Students.AddPreviousSchool");

        g.MapPut("/{id:guid}/previous-schools/{rowId:guid}", async (Guid id, Guid rowId, [FromBody] PreviousSchoolInput body,
                ICommandHandler<UpdatePreviousSchoolCommand, PreviousSchoolItem> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new UpdatePreviousSchoolCommand(id, rowId, body), ct)))
            .WithName("Students.UpdatePreviousSchool");

        g.MapDelete("/{id:guid}/previous-schools/{rowId:guid}", async (Guid id, Guid rowId, ICommandHandler<RemovePreviousSchoolCommand> h, CancellationToken ct) =>
                R.NoContent(await h.HandleAsync(new RemovePreviousSchoolCommand(id, rowId), ct)))
            .WithName("Students.RemovePreviousSchool");
    }

    internal sealed record RegisterStudentRequest(Guid? BranchId, StudentInput? Student, string? Status, IReadOnlyList<Contracts.Families.NewGuardianInput>? Guardians);

    internal sealed record StatusRequest(string? Status);

    internal sealed record SuspensionRequest(string? Reason);

    internal sealed record IdChangeRequest(string? IdType, string? IdNumber, string? Code);

    /// <summary>Multipart form with one file field named <c>file</c>.</summary>
    private static async Task<IResult> SetPhotoAsync(
        Guid id,
        IFormFile? file,
        [FromServices] ICommandHandler<SetStudentPhotoCommand, StudentDetails> handler,
        CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            return Result.Failure(Domain.StudentsErrors.ImageType).ToProblem();
        }

        if (file.Length > SetStudentPhotoCommand.MaxBytes)
        {
            return Result.Failure(Domain.StudentsErrors.ImageTooLarge).ToProblem();
        }

        using MemoryStream buffer = new((int)file.Length);
        await file.CopyToAsync(buffer, ct);
        return R.Ok(await handler.HandleAsync(new SetStudentPhotoCommand(id, buffer.ToArray()), ct));
    }
}

/// <summary>Shared lists (S17 and the social research form); any signed-in user.</summary>
internal sealed class StudentListEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/students/lists").WithTags("Students: lists").RequireAuthorization();

        g.MapGet("/nationalities", async (IQueryHandler<ListNationalitiesQuery, IReadOnlyList<NationalityItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListNationalitiesQuery(), ct)))
            .WithName("Students.ListNationalities");

        g.MapGet("/education-levels", async (IQueryHandler<ListEducationLevelsQuery, IReadOnlyList<EducationLevelItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListEducationLevelsQuery(), ct)))
            .WithName("Students.ListEducationLevels");

        g.MapGet("/names", async ([FromQuery] Guid[]? ids, IQueryHandler<NameListEntriesQuery, IReadOnlyList<ListEntryName>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new NameListEntriesQuery(ids ?? []), ct)))
            .WithName("Students.NameListEntries");

        g.MapGet("/mastery-levels", async (IQueryHandler<ListMasteryLevelsQuery, IReadOnlyList<MasteryLevelItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListMasteryLevelsQuery(), ct)))
            .WithName("Students.ListMasteryLevels");

        g.MapGet("/general-grades", async (IQueryHandler<ListGeneralGradesQuery, IReadOnlyList<GeneralGradeItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListGeneralGradesQuery(), ct)))
            .WithName("Students.ListGeneralGrades");
    }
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
