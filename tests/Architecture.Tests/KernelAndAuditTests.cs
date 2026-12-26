using BuildingBlocks.Auditing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using SharedKernel;

namespace Architecture.Tests;

/// <summary>
/// The shared kernel is a fixed list of types (rule 7), and a module that audits also maps the audit log (rule 13).
/// </summary>
public class KernelAndAuditTests
{
    /// <summary>A type is added here only when every layer of every module needs it.</summary>
    private static readonly string[] KernelTypes =
    [
        "SharedKernel.AuditIgnoreAttribute", "SharedKernel.Entity", "SharedKernel.Error", "SharedKernel.FieldError",
        "SharedKernel.IAuditable", "SharedKernel.IDomainEvent", "SharedKernel.IDomainEventDispatcher",
        "SharedKernel.IDomainEventHandler`1", "SharedKernel.IDomainEventQueue", "SharedKernel.People.NationalAddress",
        "SharedKernel.People.PhoneNumbers", "SharedKernel.Result", "SharedKernel.Result`1", "SharedKernel.ValidationError",
    ];

    [Fact]
    public void SharedKernel_ContainsExactlyTheAgreedTypes() =>
        Assert.Equal(KernelTypes, typeof(Result).Assembly.GetExportedTypes().Select(t => t.FullName!).Order(StringComparer.Ordinal));

    [Fact]
    public void EveryContextWithAuditableEntities_MapsTheAuditLog_WithoutOwningItsTable()
    {
        Type[] contexts = [.. ModuleAssemblies.WithSuffix(".Infrastructure").SelectMany(a => a.GetTypes())
            .Where(t => !t.IsAbstract && t.IsSubclassOf(typeof(DbContext)))];

        Assert.Equal(ModuleAssemblies.ModuleNames.Count, contexts.Length);
        Assert.Empty(contexts.Select(AuditProblem).OfType<string>());
    }

    [Fact]
    public void AContextThatForgetsTheAuditLog_OrOwnsItsTable_IsFound()
    {
        Assert.Equal("ForgetsAudit does not call ConfigureAudit.", AuditProblem(typeof(ForgetsAudit)));
        Assert.Equal("OwnsAudit would create the audit table in its own migration.", AuditProblem(typeof(OwnsAudit)));
    }

    /// <summary>Builds the context's model; no database is contacted.</summary>
    private static string? AuditProblem(Type contextType)
    {
        var builder = (DbContextOptionsBuilder)Activator.CreateInstance(typeof(DbContextOptionsBuilder<>).MakeGenericType(contextType))!;
        using var context = (DbContext)Activator.CreateInstance(contextType, builder.UseNpgsql("Host=unused").Options)!;
        IModel model = context.GetService<IDesignTimeModel>().Model;
        if (!model.GetEntityTypes().Any(e => e.ClrType.IsAssignableTo(typeof(IAuditable))))
        {
            return null;
        }

        return model.FindEntityType(typeof(AuditLog)) is not { } audit ? $"{contextType.Name} does not call ConfigureAudit."
            : audit.IsTableExcludedFromMigrations() ? null
            : $"{contextType.Name} would create the audit table in its own migration.";
    }

    private sealed class Audited : IAuditable
    {
        public Guid Id { get; set; }
    }

    private sealed class ForgetsAudit(DbContextOptions<ForgetsAudit> options) : DbContext(options)
    {
        public DbSet<Audited> Rows => Set<Audited>();
    }

    private sealed class OwnsAudit(DbContextOptions<OwnsAudit> options) : DbContext(options)
    {
        public DbSet<Audited> Rows => Set<Audited>();

        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ConfigureAudit(ownsMigration: true);
    }
}
