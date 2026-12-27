using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using Iep.Contracts.Ieps;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Iep.Infrastructure.Endpoints;

/// <summary>The optional sections of an IEP, by the access rules of the other routes of the IEP.</summary>
internal sealed class IepSectionEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/iep/ieps/{id:guid}").WithTags("Iep: Optional sections").RequireAuthorization();

        g.MapPost("/sections", async (Guid id, [FromBody] SectionRequest b, HttpContext http, ICommandHandler<AddIepSectionCommand, IepItem> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new AddIepSectionCommand(id, b.Section, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.AddIepSection");

        g.MapDelete("/sections/{section}", async (Guid id, string section, HttpContext http, ICommandHandler<RemoveIepSectionCommand, IepItem> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new RemoveIepSectionCommand(id, section, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.RemoveIepSection");

        MapBehaviourPlan(g.MapGroup("/behaviour-plan"));
        MapTransitionPlan(g.MapGroup("/transition-plan"));
        MapFamilyRole(g.MapGroup("/family-role"));
        MapConsultations(g.MapGroup("/consultations"));
    }

    private static void MapBehaviourPlan(RouteGroupBuilder g)
    {
        g.MapPost("/", async (Guid id, [FromBody] BehaviourRequest b, HttpContext http, ICommandHandler<AddIepBehaviourCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new AddIepBehaviourCommand(
                    id, b.Behaviour, b.LikelyReason, b.StrategyIds, b.ResponsibleId, b.ReplacementBehaviour, b.WhatToDo, b.ObjectiveId,
                    IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.AddIepBehaviour");

        g.MapPut("/{behaviourId:guid}", async (Guid id, Guid behaviourId, [FromBody] BehaviourRequest b, HttpContext http,
                ICommandHandler<ChangeIepBehaviourCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new ChangeIepBehaviourCommand(
                    id, behaviourId, b.Behaviour, b.LikelyReason, b.StrategyIds, b.ResponsibleId, b.ReplacementBehaviour, b.WhatToDo, b.ObjectiveId,
                    IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.ChangeIepBehaviour");

        g.MapDelete("/{behaviourId:guid}", async (Guid id, Guid behaviourId, HttpContext http, ICommandHandler<RemoveIepBehaviourCommand, IepItem> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new RemoveIepBehaviourCommand(id, behaviourId, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.RemoveIepBehaviour");
    }

    private static void MapTransitionPlan(RouteGroupBuilder g)
    {
        g.MapPut("/", async (Guid id, [FromBody] TransitionRequest b, HttpContext http, ICommandHandler<ChangeTransitionPlanCommand, IepItem> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new ChangeTransitionPlanCommand(id, b.Type, b.ExpectedDate, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.ChangeTransitionPlan");

        g.MapDelete("/", async (Guid id, HttpContext http, ICommandHandler<RemoveTransitionPlanCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new RemoveTransitionPlanCommand(id, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.RemoveTransitionPlan");

        g.MapPost("/actions", async (Guid id, [FromBody] ActionRequest b, HttpContext http, ICommandHandler<AddTransitionActionCommand, IepItem> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(
                    new AddTransitionActionCommand(id, b.Description, b.ResponsibleId, b.DueDate, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.AddTransitionAction");

        g.MapPut("/actions/{actionId:guid}", async (Guid id, Guid actionId, [FromBody] ActionRequest b, HttpContext http,
                ICommandHandler<ChangeTransitionActionCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(
                    new ChangeTransitionActionCommand(id, actionId, b.Description, b.ResponsibleId, b.DueDate, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.ChangeTransitionAction");

        g.MapPut("/actions/{actionId:guid}/done", async (Guid id, Guid actionId, [FromBody] DoneRequest b, HttpContext http,
                ICommandHandler<TickTransitionActionCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new TickTransitionActionCommand(id, actionId, b.IsDone, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.TickTransitionAction");

        g.MapDelete("/actions/{actionId:guid}", async (Guid id, Guid actionId, HttpContext http, ICommandHandler<RemoveTransitionActionCommand, IepItem> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new RemoveTransitionActionCommand(id, actionId, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.RemoveTransitionAction");
    }

    private static void MapFamilyRole(RouteGroupBuilder g)
    {
        g.MapPut("/", async (Guid id, [FromBody] FamilyRoleRequest b, HttpContext http, ICommandHandler<ChangeFamilyRoleCommand, IepItem> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(
                    new ChangeFamilyRoleCommand(id, b.ContactHow, b.ContactHowOften, b.Guidance, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.ChangeFamilyRole");

        g.MapPost("/practices", async (Guid id, [FromBody] NewPracticeRequest b, HttpContext http, ICommandHandler<AddFamilyPracticeCommand, IepItem> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new AddFamilyPracticeCommand(id, b.ObjectiveId, b.Instruction, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.AddFamilyPractice");

        g.MapPut("/practices/{practiceId:guid}", async (Guid id, Guid practiceId, [FromBody] PracticeRequest b, HttpContext http,
                ICommandHandler<ChangeFamilyPracticeCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new ChangeFamilyPracticeCommand(id, practiceId, b.Instruction, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.ChangeFamilyPractice");

        g.MapDelete("/practices/{practiceId:guid}", async (Guid id, Guid practiceId, HttpContext http, ICommandHandler<RemoveFamilyPracticeCommand, IepItem> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new RemoveFamilyPracticeCommand(id, practiceId, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.RemoveFamilyPractice");

        g.MapGet("/done-marks/{doneMarkId:guid}/photo", async (Guid id, Guid doneMarkId, HttpContext http,
                IQueryHandler<OpenDoneMarkPhotoQuery, IepFileContent> h, CancellationToken ct) =>
                IepFileHttp.Serve(http, await h.HandleAsync(new OpenDoneMarkPhotoQuery(id, doneMarkId), ct)))
            .WithName("Iep.OpenDoneMarkPhoto");
    }

    private static void MapConsultations(RouteGroupBuilder g)
    {
        g.MapPost("/", async (Guid id, [FromBody] ConsultationRequest b, HttpContext http, ICommandHandler<AddConsultationCommand, IepItem> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new AddConsultationCommand(
                    id, b.HeldOn, b.Participants, b.Topic, b.Outcome, b.Notes, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.AddConsultation");

        g.MapPut("/{consultationId:guid}", async (Guid id, Guid consultationId, [FromBody] ConsultationRequest b, HttpContext http,
                ICommandHandler<CorrectConsultationCommand, IepItem> h, CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new CorrectConsultationCommand(
                    id, consultationId, b.HeldOn, b.Participants, b.Topic, b.Outcome, b.Notes, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.CorrectConsultation");

        g.MapDelete("/{consultationId:guid}", async (Guid id, Guid consultationId, HttpContext http, ICommandHandler<RemoveConsultationCommand, IepItem> h,
                CancellationToken ct) =>
                R.OkWithETag(http, await h.HandleAsync(new RemoveConsultationCommand(id, consultationId, IfMatch.Read(http.Request)), ct), i => i.Version))
            .WithName("Iep.RemoveConsultation");
    }

    internal sealed record SectionRequest(string? Section);

    internal sealed record BehaviourRequest(
        string? Behaviour, string? LikelyReason, IReadOnlyList<Guid>? StrategyIds, Guid? ResponsibleId, string? ReplacementBehaviour, string? WhatToDo,
        Guid? ObjectiveId);

    internal sealed record TransitionRequest(string? Type, DateOnly? ExpectedDate);

    internal sealed record ActionRequest(string? Description, Guid? ResponsibleId, DateOnly? DueDate);

    internal sealed record DoneRequest(bool? IsDone);

    internal sealed record FamilyRoleRequest(string? ContactHow, string? ContactHowOften, string? Guidance);

    internal sealed record NewPracticeRequest(Guid? ObjectiveId, IepText? Instruction);

    internal sealed record PracticeRequest(IepText? Instruction);

    internal sealed record ConsultationRequest(DateOnly? HeldOn, string? Participants, string? Topic, string? Outcome, string? Notes);
}
