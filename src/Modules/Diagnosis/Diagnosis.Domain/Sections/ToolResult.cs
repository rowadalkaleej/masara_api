using Diagnosis.Domain.MedicalDiagnoses;
using SharedKernel;

namespace Diagnosis.Domain.Sections;

/// <summary>One number or result of a test, as text: "IQ" with "85", or "left ear" with "40 dB".</summary>
internal sealed record ToolScore(string Name, string Value)
{
    public const int MaxLength = 100;
    public const int Max = 30;
}

internal sealed record RecordedTool(PickedEntry Tool, DateOnly AppliedOn, IReadOnlyList<ToolScore> Scores);

/// <summary>
/// A tool applied on a date, with its scores (glossary: Tool result). Evidence only: no weak point comes from it. A result
/// that is taken off the section stays as history. The audit log leaves out the scores.
/// </summary>
internal sealed class ToolResult : IAuditable
{
    private ToolResult()
    {
    }

    public Guid Id { get; private set; }
    public Guid SectionId { get; private set; }
    public int Position { get; private set; }
    public Guid ToolId { get; private set; }
    public string ToolCode { get; private set; } = string.Empty;
    public string ToolNameAr { get; private set; } = string.Empty;
    public string ToolNameEn { get; private set; } = string.Empty;
    public DateOnly AppliedOn { get; private set; }

    [AuditIgnore]
    public IReadOnlyList<ToolScore> Scores { get; private set; } = [];
    public Guid AddedBy { get; private set; }
    public DateTimeOffset AddedAt { get; private set; }
    public Guid? RemovedBy { get; private set; }

    /// <summary>Null while it is on the section.</summary>
    public DateTimeOffset? RemovedAt { get; private set; }

    public PickedEntry Tool => new(ToolId, ToolCode, ToolNameAr, ToolNameEn);

    public static ToolResult Record(Guid sectionId, int position, RecordedTool recorded, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        SectionId = sectionId,
        Position = position,
        ToolId = recorded.Tool.Id,
        ToolCode = recorded.Tool.Code,
        ToolNameAr = recorded.Tool.NameAr,
        ToolNameEn = recorded.Tool.NameEn,
        AppliedOn = recorded.AppliedOn,
        Scores = recorded.Scores,
        AddedBy = by,
        AddedAt = now,
    };

    public void Change(int position, IReadOnlyList<ToolScore> scores)
    {
        Position = position;
        Scores = scores;
    }

    public void Remove(Guid by, DateTimeOffset now)
    {
        RemovedBy = by;
        RemovedAt = now;
    }
}
