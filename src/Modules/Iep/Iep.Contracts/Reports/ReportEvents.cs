using BuildingBlocks.Events;

namespace Iep.Contracts.Reports;

/// <summary><see cref="By"/> published a progress report: from now on the guardians read it.</summary>
public sealed record ProgressReportPublished(Guid EventId, DateTimeOffset OccurredAtUtc, Guid ReportId, Guid IepId, Guid StudentId, Guid By) : IIntegrationEvent;

/// <summary>A guardian opened a published report for the first time.</summary>
public sealed record ProgressReportOpened(Guid EventId, DateTimeOffset OccurredAtUtc, Guid ReportId, Guid StudentId, Guid GuardianId) : IIntegrationEvent;
