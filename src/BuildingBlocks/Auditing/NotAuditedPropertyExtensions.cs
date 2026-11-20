using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BuildingBlocks.Auditing;

/// <summary>
/// Marks a property of an <see cref="SharedKernel.IAuditable"/> entity as security noise that the audit
/// trail leaves out entirely (failed-attempt counters, lockout ends, last sign-in). Unlike redaction, the
/// property does not appear in the row at all, and an update that changes only such properties writes no
/// audit row: those moments are recorded as security events instead.
/// </summary>
public static class NotAuditedPropertyExtensions
{
    internal const string AnnotationName = "Masara:NotAudited";

    public static PropertyBuilder<TProperty> IsNotAudited<TProperty>(this PropertyBuilder<TProperty> builder) =>
        builder.HasAnnotation(AnnotationName, true);

    internal static bool IsNotAudited(this IProperty property) =>
        property.FindAnnotation(AnnotationName)?.Value is true;
}
