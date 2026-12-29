using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BuildingBlocks.Files;

public static class FileStorageRegistration
{
    /// <summary>Local disk under <c>Files:Local:Root</c> (default <c>App_Data/files</c>).</summary>
    public static IServiceCollection AddFileStorage(this IServiceCollection services, IConfiguration cfg)
    {
        services.TryAddSingleton(TimeProvider.System);
        string root = RootOf(cfg);
        services.TryAddSingleton<IFileStorage>(sp => new LocalDiskFileStorage(root, sp.GetRequiredService<TimeProvider>()));
        services.TryAddScoped<UncommittedFiles>();
        return services;
    }

    public static string RootOf(IConfiguration cfg) => cfg["Files:Local:Root"] is { Length: > 0 } configured ? configured : Path.Combine("App_Data", "files");
}
