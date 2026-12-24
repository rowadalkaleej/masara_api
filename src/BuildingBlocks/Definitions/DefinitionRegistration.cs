using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BuildingBlocks.Definitions;

public static class DefinitionRegistration
{
    /// <summary>
    /// Registers one module's definition engine: its type registry, its source for the shared directory, its usage
    /// provider and the <see cref="IDefinitionRule"/>s and <see cref="IDefinitionWarnings"/> found in <paramref name="rulesAssembly"/>. The module still
    /// declares its handler subclasses and calls <c>AddModuleCqrs</c>.
    /// </summary>
    public static IServiceCollection AddModuleDefinitions<TModule, TContext>(
        this IServiceCollection services, DefinitionTypeRegistry registry, Assembly rulesAssembly)
        where TContext : DbContext
    {
        services.AddDefinitionDirectory();
        services.AddSingleton(new DefinitionCatalog<TModule>(registry));
        services.AddScoped<DefinitionEngine<TModule, TContext>>();
        services.AddScoped<IDefinitionSource>(sp => new ModuleDefinitionSource<TContext>(sp.GetRequiredService<TContext>(), registry.Module));
        services.AddScoped<IDefinitionUsageProvider, ModuleDefinitionUsage<TContext>>();

        foreach (Type rule in rulesAssembly.GetTypes().Where(t => t is { IsAbstract: false, IsInterface: false } && typeof(IDefinitionRule).IsAssignableFrom(t)))
        {
            services.AddScoped(typeof(IDefinitionRule), rule);
        }

        foreach (Type source in rulesAssembly.GetTypes().Where(t => t is { IsAbstract: false, IsInterface: false } && typeof(IDefinitionWarnings).IsAssignableFrom(t)))
        {
            services.AddScoped(typeof(IDefinitionWarnings), source);
        }

        return services;
    }

    /// <summary>The shared directory over every module's <see cref="IDefinitionSource"/>, for a module that stores its
    /// definitions in its own tables (Education) and so does not use <see cref="AddModuleDefinitions{TModule, TContext}"/>.</summary>
    public static IServiceCollection AddDefinitionDirectory(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddScoped<IDefinitionDirectory, CompositeDefinitionDirectory>();
        services.TryAddScoped<IUserNameLookup, NoUserNames>();
        return services;
    }
}
