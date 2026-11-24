using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BuildingBlocks.Definitions;

public static class DefinitionRegistration
{
    /// <summary>
    /// Registers one module's definition engine: its type registry, its source for the shared directory, its usage
    /// provider and the <see cref="IDefinitionRule"/>s found in <paramref name="rulesAssembly"/>. The module still
    /// declares its handler subclasses and calls <c>AddModuleCqrs</c>.
    /// </summary>
    public static IServiceCollection AddModuleDefinitions<TModule, TContext>(
        this IServiceCollection services, DefinitionTypeRegistry registry, Assembly rulesAssembly)
        where TContext : DbContext
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddScoped<IDefinitionDirectory, CompositeDefinitionDirectory>();
        services.TryAddScoped<IUserNameLookup, NoUserNames>();
        services.AddSingleton(new DefinitionCatalog<TModule>(registry));
        services.AddScoped<DefinitionEngine<TModule, TContext>>();
        services.AddScoped<IDefinitionSource>(sp => new ModuleDefinitionSource<TContext>(sp.GetRequiredService<TContext>(), registry.Module));
        services.AddScoped<IDefinitionUsageProvider, ModuleDefinitionUsage<TContext>>();

        foreach (Type rule in rulesAssembly.GetTypes().Where(t => t is { IsAbstract: false, IsInterface: false } && typeof(IDefinitionRule).IsAssignableFrom(t)))
        {
            services.AddScoped(typeof(IDefinitionRule), rule);
        }

        return services;
    }
}
