using BuildingBlocks.Events;

namespace Iep.Contracts.Reports;

/// <summary><see cref="By"/> published a progress report: from now on the guardians read it.</summary>
/// <param name="ReplacedId">The version that they read before; null for a first version.</param>
/// <param name="ReportRequestId">The report request that it was made for; null for none, and for every later version. The module that has the requests tells the
/// guardians of it, or publishes <see cref="RequestedReportNotTold"/>.</param>
public sealed record ProgressReportPublished(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid ReportId, Guid IepId, Guid StudentId, Guid By, Guid? ReplacedId = null,
    Guid? ReportRequestId = null) : IIntegrationEvent;

/// <summary>A report that was made for a report request was published, and the guardians are not told of it in the request: it was not linked there, or before
/// anybody was told the link was removed, the request hidden or the report withdrawn. They are to be told as of any other report, so not of a withdrawn one. Published
/// by the module that has the requests, which alone knows.</summary>
public sealed record RequestedReportNotTold(Guid EventId, DateTimeOffset OccurredAtUtc, Guid ReportId) : IIntegrationEvent;

/// <summary><see cref="By"/> withdrew a published progress report: the guardians read no version of it any more.</summary>
/// <param name="RootId">The first version, which stands for all of them.</param>
public sealed record ProgressReportWithdrawn(Guid EventId, DateTimeOffset OccurredAtUtc, Guid ReportId, Guid RootId, Guid StudentId, Guid By) : IIntegrationEvent;

/// <summary>A guardian opened a published report for the first time.</summary>
public sealed record ProgressReportOpened(Guid EventId, DateTimeOffset OccurredAtUtc, Guid ReportId, Guid StudentId, Guid GuardianId) : IIntegrationEvent;
