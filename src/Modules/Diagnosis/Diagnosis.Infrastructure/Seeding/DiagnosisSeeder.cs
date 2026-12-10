namespace Diagnosis.Infrastructure.Seeding;

/// <summary>The starter catalogue (plan A9).</summary>
internal static class DiagnosisSeeder
{
    public static Task SeedAsync(IServiceProvider services, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ct.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }
}
