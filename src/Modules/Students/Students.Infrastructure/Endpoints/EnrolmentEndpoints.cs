using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Students.Contracts;
using Students.Contracts.Enrolments;

namespace Students.Infrastructure.Endpoints;

/// <summary>Enrolments, moves, withdrawal and transfer (students plan ST3).</summary>
internal sealed class EnrolmentEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder s = app.MapGroup("/api/v1/students/{id:guid}").WithTags("Students: enrolment").RequireAuthorization();

        s.MapGet("/enrolments", async (Guid id, IQueryHandler<ListEnrolmentsQuery, IReadOnlyList<EnrolmentItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListEnrolmentsQuery(id), ct)))
            .WithName("Students.ListEnrolments");

        s.MapPost("/enrolments", async (Guid id, [FromBody] EnrolmentInput body, ICommandHandler<EnrolStudentCommand, EnrolmentItem> h, CancellationToken ct) =>
                R.Created(await h.HandleAsync(new EnrolStudentCommand(id, body), ct), e => $"/api/v1/students/enrolments/{e.Id}"))
            .WithName("Students.Enrol");

        s.MapPost("/transfer", async (Guid id, [FromBody] TransferRequest body, ICommandHandler<TransferStudentCommand, EnrolmentItem> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new TransferStudentCommand(id, body.ToBranchId ?? Guid.Empty, body.FromTermId, body.GradeId, body.GroupId, body.ProgramId), ct)))
            .WithName("Students.Transfer");

        RouteGroupBuilder e = app.MapGroup("/api/v1/students/enrolments").WithTags("Students: enrolment").RequireAuthorization();

        e.MapPost("/{enrolmentId:guid}/move", async (Guid enrolmentId, [FromBody] MoveRequest body, ICommandHandler<MoveEnrolmentCommand, EnrolmentItem> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new MoveEnrolmentCommand(enrolmentId, body.GroupId, body.GradeId, body.ProgramId, body.FromTermId), ct)))
            .WithName("Students.MoveEnrolment");

        e.MapPost("/{enrolmentId:guid}/withdraw", async (Guid enrolmentId, [FromBody] WithdrawRequest body, ICommandHandler<WithdrawEnrolmentCommand, EnrolmentItem> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new WithdrawEnrolmentCommand(enrolmentId, body.LastTermId), ct)))
            .WithName("Students.WithdrawEnrolment");

        app.MapGet("/api/v1/students/branches/{branchId:guid}/enrolment-groups", async (Guid branchId, [FromQuery] Guid academicYearId,
                IQueryHandler<ListEnrolmentGroupsQuery, IReadOnlyList<EnrolmentGroupOption>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListEnrolmentGroupsQuery(branchId, academicYearId), ct)))
            .WithTags("Students: enrolment").RequireBranchPermission(StudentsPermissions.EnrolmentsManage).WithName("Students.EnrolmentGroups");
    }

    internal sealed record TransferRequest(Guid? ToBranchId, Guid? FromTermId, Guid? GradeId, Guid? GroupId, Guid? ProgramId);

    internal sealed record MoveRequest(Guid? GroupId, Guid? GradeId, Guid? ProgramId, Guid? FromTermId);

    internal sealed record WithdrawRequest(Guid? LastTermId);
}
