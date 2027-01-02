using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Results;
using Education.Contracts.Calendar;
using Iep.Contracts.Absences;
using Microsoft.AspNetCore.Mvc;
using SharedKernel;

namespace Api;

/// <summary>
/// One action for a Day off and an absence: who (a teacher or a specialist, or the whole branch), then which day or days. Days
/// off belong to Education and absences to Iep, and a module neither writes to another nor sends another's commands, so the action sits
/// in the composition root, which only passes the request to the module that owns it. That module checks it, permission
/// included: the route asks for a signed-in caller only, and the command for its own permission in the branch (404 without
/// it), so a Day off does not need the permission for absences, nor the other way round.
/// </summary>
internal sealed class TimeOffEndpoint : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app) =>
        app.MapPost("/api/v1/branches/{branchId:guid}/time-off", async (Guid branchId, [FromBody] TimeOffRequest body,
                ICommandHandler<AddDayOffCommand, DayOffItem> addDayOff,
                ICommandHandler<MarkTeacherAbsentCommand, AbsenceItem> markAbsent,
                CancellationToken ct) => body switch
                {
                    { WholeBranch: true, TeacherId: null } => Created(
                        await addDayOff.HandleAsync(new AddDayOffCommand(branchId, body.NameAr, body.NameEn, body.StartDate, body.EndDate), ct),
                        d => $"/api/v1/education/branches/{branchId}/days-off/{d.Id}", d => new TimeOffAdded(d, null)),
                    { WholeBranch: false, TeacherId: { } teacherId } => Created(
                        await markAbsent.HandleAsync(new MarkTeacherAbsentCommand(branchId, teacherId, body.StartDate, body.EndDate), ct),
                        a => $"/api/v1/iep/branches/{branchId}/absences/{a.Id}", a => new TimeOffAdded(null, a)),
                    _ => Result.Failure(new ValidationError([new("who", "validation.invalid", "Choose a teacher, a specialist or the whole branch.")])).ToProblem(),
                })
            .WithTags("Branch time off")
            .RequireAuthorization()
            .WithName("Branches.AddTimeOff");

    private static IResult Created<T>(Result<T> result, Func<T, string> location, Func<T, TimeOffAdded> added) =>
        result.IsSuccess ? TypedResults.Created(location(result.Value!), added(result.Value!)) : result.ToProblem();

    /// <summary>Who: <paramref name="TeacherId"/> (a teacher or a specialist), or <paramref name="WholeBranch"/>
    /// with <paramref name="NameAr"/> and <paramref name="NameEn"/> of the Day off. Which days: the start date alone, or up to and including the end date.</summary>
    internal sealed record TimeOffRequest(Guid? TeacherId, string? NameAr, string? NameEn, DateOnly? StartDate, DateOnly? EndDate, bool WholeBranch = false);

    /// <summary>What was added: one of the two.</summary>
    internal sealed record TimeOffAdded(DayOffItem? DayOff, AbsenceItem? Absence);
}
