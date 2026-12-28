using BuildingBlocks.Erasure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SharedKernel;

namespace BuildingBlocks.UnitTests;

/// <summary>What is read to say when something about a student changed last. The data of an applicant goes a year after it, so a table that is left out can take
/// a new record along. What the query answers is shown over the database in <c>EndedPeriodTests</c>.</summary>
public class StudentLastChangeTests
{
    private sealed class School(DbContextOptions<School> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.HasDefaultSchema("school");
            modelBuilder.Entity<Record>().ToTable("records");
            modelBuilder.Entity<Attachment>().ToTable("attachments").HasOne<Record>().WithMany().HasForeignKey(a => a.RecordId);
            modelBuilder.Entity<Opening>().ToTable("openings").HasOne<Attachment>().WithMany().HasForeignKey(o => o.AttachmentId);
            modelBuilder.Entity<Opening>().Property(o => o.AttachmentId).HasColumnName("FileId");
            modelBuilder.Entity<Mark>().ToTable("marks").HasOne<Record>().WithMany().HasForeignKey(m => m.RecordId);
            modelBuilder.Entity<Hidden>(b =>
            {
                b.ToTable("hidden");
                b.HasOne<Record>().WithMany().HasForeignKey(h => h.RecordId);
                b.HasOne<Attachment>().WithMany().HasForeignKey(h => h.AttachmentId);
            });
            modelBuilder.Entity<Move>().ToTable("moves").HasOne<Record>().WithMany().HasForeignKey(m => m.RecordId);
            modelBuilder.Entity<Room>().ToTable("rooms");
            modelBuilder.Entity<Hold>().ToTable("holds");
        }
    }

    private sealed class Record : IAuditable
    {
        public Guid Id { get; set; }
        public Guid StudentId { get; set; }
    }

    /// <summary>Names its record and not the student, like a file on a medical diagnosis.</summary>
    private sealed class Attachment
    {
        public Guid Id { get; set; }
        public Guid RecordId { get; set; }
        public DateTimeOffset AttachedAt { get; set; }
    }

    private sealed class Opening
    {
        public Guid Id { get; set; }
        public Guid AttachmentId { get; set; }
        public DateTimeOffset OpenedAt { get; set; }
    }

    /// <summary>Says nowhere when it was made.</summary>
    private sealed class Mark
    {
        public Guid Id { get; set; }
        public Guid RecordId { get; set; }
        public DateTimeOffset? RemovedAt { get; set; }
    }

    /// <summary>Of one of the two.</summary>
    private sealed class Hidden
    {
        public Guid Id { get; set; }
        public Guid? RecordId { get; set; }
        public Guid? AttachmentId { get; set; }
        public DateTimeOffset HiddenAt { get; set; }
    }

    /// <summary>Names the student only sometimes, and its record always.</summary>
    private sealed class Move
    {
        public Guid Id { get; set; }
        public Guid? FromStudentId { get; set; }
        public Guid RecordId { get; set; }
        public DateTimeOffset At { get; set; }
    }

    private sealed class Room
    {
        public Guid Id { get; set; }
    }

    private sealed class Hold
    {
        public Guid Id { get; set; }
        public Guid StudentId { get; set; }
    }

    private static (IStudentLastChange Change, string Sql) Of(StudentFileTables options)
    {
        ServiceProvider services = new ServiceCollection().AddDbContext<School>(o => o.UseNpgsql("Host=nowhere")).AddStudentLastChange<School>(options).BuildServiceProvider();
        IServiceProvider scope = services.CreateScope().ServiceProvider;
        return (scope.GetRequiredService<IStudentLastChange>(), scope.GetRequiredService<StudentLastChangeQuery<School>>().Of(scope.GetRequiredService<School>().Model).Sql);
    }

    [Fact]
    public void EveryTableThatHangsOnTheStudent_IsRead_HoweverFarAway()
    {
        (IStudentLastChange change, _) = Of(new StudentFileTables(NotCounted: ["holds"]));
        Assert.Equal(["school.attachments", "school.hidden", "school.marks", "school.moves", "school.openings", "school.records"], change.Tables);
    }

    [Fact]
    public void ATableThatDoesNotSayWhen_MakesTheStudentUnsure_UnlessItsRowsComeWithAnother()
    {
        // The time in it is null as long as the mark stands.
        Assert.Equal(["school.marks"], Of(new StudentFileTables(NotCounted: ["holds"])).Change.TablesWithoutTime);
        Assert.Empty(Of(new StudentFileTables(NotCounted: ["holds"], WithAnother: ["marks"])).Change.TablesWithoutTime);
        Assert.Equal(["school.holds", "school.marks"], Of(new StudentFileTables()).Change.TablesWithoutTime);
    }

    [Fact]
    public void TheLogIsAskedByTheIdOfTheRow_AndNeverSearched()
    {
        string sql = Of(new StudentFileTables(NotCounted: ["holds"])).Sql;
        Assert.Contains("JOIN shared.audit_logs a ON a.entity_name = 'Record' AND a.entity_id = t1.\"Id\"::text", sql, StringComparison.Ordinal);
        Assert.Single(sql.Split("audit_logs").Skip(1));
        Assert.DoesNotContain("_values", sql, StringComparison.Ordinal);
    }

    /// <summary>Each table is reached by a key from the one before, and the first by the student. A condition over several tables would read them as a whole.</summary>
    [Fact]
    public void TheWay_StartsWithTheStudents_AndGoesByKeysOnly()
    {
        string sql = Of(new StudentFileTables(NotCounted: ["holds"])).Sql;
        Assert.Contains(
            "FROM unnest({0}) s(id) JOIN \"school\".\"records\" t1 ON t1.\"StudentId\" = s.id JOIN \"school\".\"attachments\" t2 ON t2.\"RecordId\" = t1.\"Id\""
                + " JOIN \"school\".\"openings\" t3 ON t3.\"FileId\" = t2.\"Id\"",
            sql, StringComparison.Ordinal);
        Assert.DoesNotContain("EXISTS", sql, StringComparison.Ordinal);
        Assert.DoesNotContain(" OR ", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void ARowThatHangsOnOneOfSeveral_IsFoundByEach()
    {
        string sql = Of(new StudentFileTables(NotCounted: ["holds"])).Sql;
        Assert.Contains("\"hidden\" t2 ON t2.\"RecordId\" = t1.\"Id\"", sql, StringComparison.Ordinal);
        Assert.Contains("\"hidden\" t3 ON t3.\"AttachmentId\" = t2.\"Id\"", sql, StringComparison.Ordinal);
        Assert.Contains("\"moves\" t1 ON t1.\"FromStudentId\" = s.id", sql, StringComparison.Ordinal);
        Assert.Contains("\"moves\" t2 ON t2.\"RecordId\" = t1.\"Id\"", sql, StringComparison.Ordinal);
    }
}
