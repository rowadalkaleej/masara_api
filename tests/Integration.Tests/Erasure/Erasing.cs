using BuildingBlocks.Messaging;
using Microsoft.Extensions.DependencyInjection;
using SharedKernel;
using Students.Contracts.Erasure;

namespace Integration.Tests.Erasure;

/// <summary>Sends the command itself, for what every erasure does. The two ways to it over HTTP are in <see cref="ErasureRequestTests"/> and
/// <see cref="EndedPeriodTests"/>.</summary>
internal static class Erasing
{
    public static readonly Guid By = Guid.Parse("5b0f7a52-6e5f-4c0b-9d53-0d1f5cf5a001");

    public static async Task<Result<StudentErased>> TryEraseAsync(
        this IServiceProvider host, Guid student, ErasureParts parts, ErasureReason reason = ErasureReason.PeriodEnded)
    {
        await using AsyncServiceScope scope = host.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ICommandHandler<EraseStudentCommand, StudentErased>>()
            .HandleAsync(new EraseStudentCommand(student, parts, reason, By));
    }

    public static async Task<StudentErased> EraseAsync(this IServiceProvider host, Guid student, ErasureParts parts)
    {
        Result<StudentErased> result = await host.TryEraseAsync(student, parts);
        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Code);
        return result.Value!;
    }

    /// <summary>All that the modules keep of students was written two years earlier, and so were the entries of the audit log.</summary>
    public static Task AgeEverythingAsync(this ApiFactory factory) => factory.ExecuteAsync("""
        do $$
        declare c record;
        begin
            for c in select n.table_schema, n.table_name, n.column_name from information_schema.columns n
                join information_schema.tables t on t.table_schema = n.table_schema and t.table_name = n.table_name and t.table_type = 'BASE TABLE'
                where n.data_type = 'timestamp with time zone'
                    and (n.table_schema in ('students', 'diagnosis', 'iep', 'conversations') or n.table_schema = 'shared' and n.table_name = 'audit_logs')
            loop
                execute format('update %I.%I set %I = %I - interval ''2 years''', c.table_schema, c.table_name, c.column_name, c.column_name);
            end loop;
        end $$
        """);
}
