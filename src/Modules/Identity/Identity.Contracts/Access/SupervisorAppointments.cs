using BuildingBlocks.Events;
using BuildingBlocks.Messaging;

namespace Identity.Contracts.Access;

/// <summary>An appointment of a Supervisor that a Branch Manager of the branch has not decided yet. The user holds nothing of
/// the role there until then. While <see cref="UserIsActive"/> is false it is not approved. <see cref="BranchHasManager"/>: whether an active user
/// is Branch Manager there now, who decides it once the branch is active too.</summary>
public sealed record WaitingAppointment(
    Guid Id, AppointmentPerson User, bool UserIsActive, SupervisorBranch Branch, bool BranchHasManager, AppointmentPerson AppointedBy, DateTimeOffset AppointedAt);

public sealed record AppointmentPerson(Guid Id, string FullName, string? FullNameEn);

/// <summary>The waiting appointments in the branches where the caller is Branch Manager, the oldest first. Empty for anyone else.</summary>
public sealed record ListAppointmentsToDecideQuery : IQuery<IReadOnlyList<WaitingAppointment>>;

/// <summary>For a Branch Manager of the branch, by the role itself: no permission opens it.</summary>
public sealed record ApproveAppointmentCommand(Guid Id) : ICommand;

/// <summary>As <see cref="ApproveAppointmentCommand"/>. The reason is required.</summary>
public sealed record DeclineAppointmentCommand(Guid Id, string? Reason) : ICommand;

/// <summary>For whoever may appoint a Supervisor in the branch.</summary>
public sealed record WithdrawAppointmentCommand(Guid UserId, Guid AppointmentId) : ICommand;

public sealed record SupervisorAppointmentMade(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid AppointmentId, Guid UserId, Guid BranchId, Guid AppointedBy) : IIntegrationEvent;

/// <summary><see cref="Reason"/>: of a decline.</summary>
public sealed record SupervisorAppointmentDecided(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid AppointmentId, Guid UserId, Guid BranchId, Guid AppointedBy, Guid DecidedBy, bool IsApproved, string? Reason)
    : IIntegrationEvent;

public sealed record SupervisorAppointmentWithdrawn(Guid EventId, DateTimeOffset OccurredAtUtc, Guid AppointmentId) : IIntegrationEvent;
