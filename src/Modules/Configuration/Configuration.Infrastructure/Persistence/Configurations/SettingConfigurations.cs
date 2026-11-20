using Configuration.Contracts.Settings;
using Configuration.Domain.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Configuration.Infrastructure.Persistence.Configurations;

internal sealed class SettingDefinitionConfiguration : IEntityTypeConfiguration<SettingDefinition>
{
    public void Configure(EntityTypeBuilder<SettingDefinition> builder)
    {
        builder.ToTable("setting_definitions", t =>
        {
            t.HasCheckConstraint("ck_setting_definitions_key", $"\"Key\" ~ '{SettingDefinition.KeyPattern}'");
            t.HasCheckConstraint("ck_setting_definitions_category", InList("Category", Enum.GetNames<SettingCategory>()));
            t.HasCheckConstraint("ck_setting_definitions_value_type", InList("ValueType", Enum.GetNames<SettingValueType>()));
            t.HasCheckConstraint("ck_setting_definitions_editable_from", InList("EditableFrom", Enum.GetNames<SettingLevel>()));
        });
        builder.HasKey(d => d.Key);
        builder.Property(d => d.Key).HasMaxLength(SettingDefinition.KeyMaxLength);
        builder.Property(d => d.Category).HasMaxLength(30).IsRequired();
        builder.Property(d => d.Module).HasMaxLength(30).IsRequired();
        builder.Property(d => d.ValueType).HasMaxLength(20).IsRequired();
        builder.Property(d => d.DefaultValue).HasColumnType("jsonb");
        builder.Property(d => d.Constraints).HasColumnType("jsonb");
        builder.Property(d => d.EditableFrom).HasMaxLength(10).IsRequired();
    }

    internal static string InList(string column, IEnumerable<string> values) =>
        $"\"{column}\" in ({string.Join(", ", values.Select(v => $"'{v}'"))})";
}

internal sealed class SettingValueConfiguration : IEntityTypeConfiguration<SettingValue>
{
    public void Configure(EntityTypeBuilder<SettingValue> builder)
    {
        builder.ToTable("setting_values", t =>
        {
            t.HasCheckConstraint("ck_setting_values_scope_level",
                SettingDefinitionConfiguration.InList("ScopeLevel", Enum.GetNames<ScopeLevel>()));
            t.HasCheckConstraint("ck_setting_values_scope_id", "(\"ScopeLevel\" = 'Global') = (\"ScopeId\" IS NULL)");
        });
        builder.HasKey(v => v.Id);
        builder.Property(v => v.Id).ValueGeneratedNever();
        builder.Property(v => v.DefinitionKey).HasMaxLength(SettingDefinition.KeyMaxLength).IsRequired();
        builder.Property(v => v.ScopeLevel).HasConversion<string>().HasMaxLength(10);
        builder.Property(v => v.Value).HasColumnType("jsonb").IsRequired();
        builder.Property(v => v.Version).IsRowVersion();

        builder.HasOne<SettingDefinition>().WithMany().HasForeignKey(v => v.DefinitionKey).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(v => new { v.DefinitionKey, v.ScopeLevel, v.ScopeId }).IsUnique().AreNullsDistinct(false)
            .HasDatabaseName("ux_setting_values_key_scope");
        builder.HasIndex(v => new { v.ScopeLevel, v.ScopeId }).HasDatabaseName("ix_setting_values_scope");
    }
}

internal sealed class SettingChangeConfiguration : IEntityTypeConfiguration<SettingChange>
{
    public void Configure(EntityTypeBuilder<SettingChange> builder)
    {
        builder.ToTable("setting_changes", t =>
        {
            t.HasCheckConstraint("ck_setting_changes_scope_level",
                SettingDefinitionConfiguration.InList("ScopeLevel", Enum.GetNames<ScopeLevel>()));
            t.HasCheckConstraint("ck_setting_changes_change_type",
                SettingDefinitionConfiguration.InList("ChangeType", Enum.GetNames<SettingChangeType>()));
            t.HasCheckConstraint("ck_setting_changes_masked", "NOT \"Masked\" OR (\"OldValue\" IS NULL AND \"NewValue\" IS NULL)");
        });
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.DefinitionKey).HasMaxLength(SettingDefinition.KeyMaxLength).IsRequired();
        builder.Property(c => c.Category).HasMaxLength(30).IsRequired();
        builder.Property(c => c.ScopeLevel).HasConversion<string>().HasMaxLength(10);
        builder.Property(c => c.ChangeType).HasConversion<string>().HasMaxLength(20);
        builder.Property(c => c.OldValue).HasColumnType("jsonb");
        builder.Property(c => c.NewValue).HasColumnType("jsonb");
        builder.Property(c => c.ChangedByEmail).HasMaxLength(256);

        builder.HasIndex(c => c.ChangedAt).IsDescending().HasDatabaseName("ix_setting_changes_changed_at");
        builder.HasIndex(c => new { c.DefinitionKey, c.ChangedAt }).IsDescending(false, true).HasDatabaseName("ix_setting_changes_key");
        builder.HasIndex(c => new { c.ScopeLevel, c.ScopeId, c.ChangedAt }).IsDescending(false, false, true).HasDatabaseName("ix_setting_changes_scope");
    }
}
