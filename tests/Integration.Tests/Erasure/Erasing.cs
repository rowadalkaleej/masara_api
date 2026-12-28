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
}
