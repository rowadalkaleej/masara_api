using System.Reflection;
using Microsoft.Extensions.DependencyInjection;

namespace BuildingBlocks.Erasure;

/// <summary>
/// What one module does when a student is erased (masara_docs, ADR 1): it copies its results to its anonymous tables, deletes its
/// rows, and says which ids and files went. Every module that keeps data of a student has one in its Application project. All of them
/// run in the transaction of the command, so an eraser that throws leaves everything as it was.
/// <para>It deletes with set-based commands, which write no audit entries with the old values. Those do not join the transaction by
/// themselves: call <see cref="Persistence.AmbientTransactions.EnlistAsync"/> first.</para>
/// </summary>
public interface IStudentEraser
{
    /// <summary>The lower ones run first. A module that finds its rows by the ids of another one runs after it.</summary>
    int Order => 0;

    Task EraseAsync(StudentErasure erasure, CancellationToken ct);
}

/// <summary>An account of a guardian that goes with the student.</summary>
public sealed record ErasedGuardian(Guid UserId, string? Email, string? Phone);

/// <summary>Who received data of the student, as far as the platform knows. They are asked to destroy it too.</summary>
public enum RecipientKind
{
    Guardian,
    OutsideCentre,
    PrintedIep,
}

/// <summary>What is erased, and what the erasers tell each other and the command.</summary>
/// <param name="medical">Also the diagnoses, the medical support, and the student. Without it only everything else goes.</param>
/// <param name="at">For every day that an eraser sets. A student whom a restored backup brought back was erased earlier than now.</param>
public sealed class StudentErasure(Guid studentId, bool medical, IReadOnlyList<ErasedGuardian> guardians, DateTimeOffset at)
{
    private readonly HashSet<Guid> ids = [studentId];
    private readonly HashSet<string> files = new(StringComparer.Ordinal);
    private readonly HashSet<string> keptLogs = new(StringComparer.Ordinal);
    private readonly HashSet<(RecipientKind Kind, Guid? UserId, string? Name)> recipients = [];

    public Guid StudentId { get; } = studentId;
    public bool Medical { get; } = medical;
    public DateTimeOffset At { get; } = at;

    /// <summary>What the anonymous rows of all modules have in common. Not one with the time in it, which would lead back to the erasure.</summary>
    public Guid AnonymousId { get; } = Guid.NewGuid();

    /// <summary>Whether the Students module kept an anonymous student. Without one the results of the other modules would belong to nobody, and go too.</summary>
    public bool LeavesResults { get; set; }

    /// <summary>Whether the diagnosis of that student was too rare to be told. Then nothing that is offered for a diagnosis may stay either.</summary>
    public bool HidesDiagnosis { get; set; }

    public IReadOnlyList<ErasedGuardian> Guardians { get; } = guardians;

    /// <summary>The student, and every row that went.</summary>
    public IReadOnlySet<Guid> Ids => ids;

    public IReadOnlySet<string> Files => files;

    /// <summary>The schemas whose audit entries stay as they are, because their rows stay.</summary>
    public IReadOnlySet<string> KeptLogs => keptLogs;

    public IReadOnlySet<(RecipientKind Kind, Guid? UserId, string? Name)> Recipients => recipients;

    public void Removed(IEnumerable<Guid> rows) => ids.UnionWith(rows);

    public void RemovedFiles(IEnumerable<string?> keys) => files.UnionWith(keys.OfType<string>());

    public void KeepsLogOf(string schema) => keptLogs.Add(schema);

    public void Received(RecipientKind kind, Guid userId) => recipients.Add((kind, userId, null));

    public void Received(RecipientKind kind, string name) => recipients.Add((kind, null, name));
}

public static class StudentEraserRegistration
{
    /// <summary>Registers the erasers of a module's Application assembly.</summary>
    public static IServiceCollection AddStudentErasers(this IServiceCollection services, Assembly application) =>
        services.Scan(scan => scan.FromAssemblies(application)
            .AddClasses(classes => classes.AssignableTo<IStudentEraser>(), publicOnly: false)
            .As<IStudentEraser>()
            .WithScopedLifetime());
}
