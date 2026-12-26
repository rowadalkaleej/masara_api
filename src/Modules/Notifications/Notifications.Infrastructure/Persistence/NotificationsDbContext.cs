using BuildingBlocks.Auditing;
using BuildingBlocks.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Notifications.Domain;

namespace Notifications.Infrastructure.Persistence;

/// <summary>The Notifications module's DbContext, owning the <c>notifications</c> schema (students plan,
/// notifications.md). The shared outbox and audit tables are mapped but owned by <c>SharedDbContext</c>.</summary>
internal sealed class NotificationsDbContext(DbContextOptions<NotificationsDbContext> options) : DbContext(options)
{
    public const string Schema = "notifications";

    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<Delivery> Deliveries => Set<Delivery>();
    public DbSet<Template> Templates => Set<Template>();
    public DbSet<OneTimeCode> Codes => Set<OneTimeCode>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(NotificationsDbContext).Assembly);
        modelBuilder.ConfigureOutbox(ownsMigration: false);
        modelBuilder.ConfigureAudit(ownsMigration: false);
    }
}

internal sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> b)
    {
        b.ToTable("notifications");
        b.HasKey(n => n.Id);
        b.Property(n => n.TemplateKey).HasMaxLength(100);
        b.Property(n => n.TitleAr).HasMaxLength(Notification.TitleMaxLength);
        b.Property(n => n.TitleEn).HasMaxLength(Notification.TitleMaxLength);
        b.Property(n => n.BodyAr).HasMaxLength(Notification.BodyMaxLength);
        b.Property(n => n.BodyEn).HasMaxLength(Notification.BodyMaxLength);
        b.Property(n => n.Link).HasMaxLength(300);
        b.HasIndex(n => new { n.UserId, n.CreatedAt });
        b.HasIndex(n => n.UserId).HasFilter("\"ReadAt\" IS NULL AND \"HandledAt\" IS NULL").HasDatabaseName("ix_notifications_unread");
        b.HasIndex(n => new { n.Link, n.UserId });
        b.HasIndex(n => n.StudentId).HasFilter("\"HandledAt\" IS NULL").HasDatabaseName("ix_notifications_student_not_handled");
    }
}

internal sealed class DeliveryConfiguration : IEntityTypeConfiguration<Delivery>
{
    public void Configure(EntityTypeBuilder<Delivery> b)
    {
        b.ToTable("deliveries");
        b.HasKey(d => d.Id);
        b.Property(d => d.Channel).HasConversion<short>();
        b.Property(d => d.Status).HasConversion<short>();
        b.Property(d => d.Destination).HasMaxLength(256);
        b.Property(d => d.Subject).HasMaxLength(Notification.TitleMaxLength);
        b.Property(d => d.Body).HasMaxLength(Notification.BodyMaxLength);
        b.Property(d => d.ProviderMessageId).HasMaxLength(100);
        b.Property(d => d.LastError).HasMaxLength(500);
        b.HasOne<Notification>().WithMany().HasForeignKey(d => d.NotificationId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(d => new { d.Status, d.CreatedAt });
    }
}

internal sealed class TemplateConfiguration : IEntityTypeConfiguration<Template>
{
    public void Configure(EntityTypeBuilder<Template> b)
    {
        b.ToTable("templates");
        b.HasKey(t => t.Id);
        b.Property(t => t.Key).HasMaxLength(100);
        b.Property(t => t.Channel).HasConversion<short>();
        b.Property(t => t.TitleAr).HasMaxLength(Notification.TitleMaxLength);
        b.Property(t => t.TitleEn).HasMaxLength(Notification.TitleMaxLength);
        b.Property(t => t.BodyAr).HasMaxLength(Notification.BodyMaxLength);
        b.Property(t => t.BodyEn).HasMaxLength(Notification.BodyMaxLength);
        b.Property(t => t.Version).IsRowVersion();
        b.HasIndex(t => new { t.Key, t.Channel }).IsUnique();
    }
}

internal sealed class OneTimeCodeConfiguration : IEntityTypeConfiguration<OneTimeCode>
{
    public void Configure(EntityTypeBuilder<OneTimeCode> b)
    {
        b.ToTable("one_time_codes");
        b.HasKey(c => c.Id);
        b.Property(c => c.Phone).HasMaxLength(20);
        b.Property(c => c.Purpose).HasConversion<short>();
        b.Property(c => c.CodeHash).HasMaxLength(100);
        b.HasIndex(c => new { c.Phone, c.Purpose, c.CreatedAt });
    }
}
