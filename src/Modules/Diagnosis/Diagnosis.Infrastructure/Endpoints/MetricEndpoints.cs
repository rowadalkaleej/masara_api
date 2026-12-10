using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using Diagnosis.Contracts.Metrics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using P = Diagnosis.Contracts.DiagnosisPermissions;

namespace Diagnosis.Infrastructure.Endpoints;

/// <summary>The evaluation metrics of a diagnosis and the core metrics (plan A3).</summary>
internal sealed class MetricEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/v1/diagnosis").WithTags("Diagnosis: metrics");

        g.MapGet("/diagnoses/{id:guid}/metrics", async (Guid id, IQueryHandler<ListMetricsQuery, IReadOnlyList<MetricItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListMetricsQuery(id), ct)))
            .RequireAnyPermission(DefinitionEndpoints.Readers).WithName("Diagnosis.ListMetrics");

        g.MapPut("/diagnoses/{id:guid}/metrics", async (Guid id, [FromBody] MetricsRequest body, ICommandHandler<SetMetricsCommand, IReadOnlyList<MetricItem>> h,
                CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new SetMetricsCommand(id, body.Metrics ?? []), ct)))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.SetMetrics");

        g.MapGet("/core-metrics", async (IQueryHandler<ListMetricsQuery, IReadOnlyList<MetricItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new ListMetricsQuery(null), ct)))
            .RequireAnyPermission(DefinitionEndpoints.Readers).WithName("Diagnosis.ListCoreMetrics");

        g.MapPut("/core-metrics", async ([FromBody] MetricsRequest body, ICommandHandler<SetMetricsCommand, IReadOnlyList<MetricItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new SetMetricsCommand(null, body.Metrics ?? []), ct)))
            .RequirePermission(P.DefinitionsManage).WithName("Diagnosis.SetCoreMetrics");

        g.MapGet("/metric-bank", async ([FromQuery] string? search, [FromQuery] Guid? domainId, [FromQuery] int? limit,
                IQueryHandler<SearchMetricBankQuery, IReadOnlyList<BankItem>> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new SearchMetricBankQuery(search, domainId, limit ?? 50), ct)))
            .RequireAnyPermission(DefinitionEndpoints.Readers).WithName("Diagnosis.SearchMetricBank");

        g.MapGet("/metric-options", async (IQueryHandler<GetMetricOptionsQuery, MetricOptions> h, CancellationToken ct) =>
                R.Ok(await h.HandleAsync(new GetMetricOptionsQuery(), ct)))
            .RequireAnyPermission(DefinitionEndpoints.Readers).WithName("Diagnosis.MetricOptions");
    }

    internal sealed record MetricsRequest(IReadOnlyList<MetricInput>? Metrics);
}
