using BuildingBlocks;
using Configuration.Contracts.Settings;

namespace Diagnosis.Contracts;

/// <summary>The permission codes the Diagnosis module owns (diagnosis plan, implementation.md §6).</summary>
public static class DiagnosisPermissions
{
    public const string Module = "diagnosis";

    /// <summary>Diagnosis categories, diagnoses, codes, sub-types, scales, report fields, metrics; Platform level.</summary>
    public const string DefinitionsManage = "diagnosis.definitions.manage";

    public const string RecordsView = "diagnosis.records.view";

    /// <summary>Only the students on the holder's care team or in the groups they teach (R10, R12).</summary>
    public const string RecordsViewAssigned = "diagnosis.records.view_assigned";

    public const string RecordsManage = "diagnosis.records.manage";
    public const string RecordsVerify = "diagnosis.records.verify";

    /// <summary>Record a suspected diagnosis only (DX20).</summary>
    public const string RecordsSuggest = "diagnosis.records.suggest";

    public const string AttachmentsView = "diagnosis.attachments.view";
    public const string CareTeamManage = "diagnosis.care_team.manage";
    public const string EvaluationsView = "diagnosis.evaluations.view";
    public const string EvaluationsManage = "diagnosis.evaluations.manage";
    public const string EvaluationsFill = "diagnosis.evaluations.fill";
    public const string EvaluationsApprove = "diagnosis.evaluations.approve";

    public static IReadOnlyList<PermissionDefinition> All { get; } =
    [
        new(DefinitionsManage, PermissionLevel.Platform),
        new(RecordsView, PermissionLevel.Branch),
        new(RecordsViewAssigned, PermissionLevel.Branch),
        new(RecordsManage, PermissionLevel.Branch),
        new(RecordsVerify, PermissionLevel.Branch),
        new(RecordsSuggest, PermissionLevel.Branch),
        new(AttachmentsView, PermissionLevel.Branch),
        new(CareTeamManage, PermissionLevel.Branch),
        new(EvaluationsView, PermissionLevel.Branch),
        new(EvaluationsManage, PermissionLevel.Branch),
        new(EvaluationsFill, PermissionLevel.Branch),
        new(EvaluationsApprove, PermissionLevel.Branch),
    ];
}

/// <summary>Settings of the Diagnosis module (DX7, DX10).</summary>
public sealed class DiagnosisSettings : ISettingDefinitionProvider
{
    public const string AttachmentMaxMegabytes = "diagnosis.attachmentMaxMegabytes";
    public const string ReminderDays = "diagnosis.reevaluationReminderDays";

    public IEnumerable<SettingDefinitionSpec> GetDefinitions() =>
    [
        SettingDefinitionSpec.Integer(AttachmentMaxMegabytes, SettingCategory.SpecialEducation, 10, min: 1, max: 50),
        SettingDefinitionSpec.Integer(ReminderDays, SettingCategory.SpecialEducation, 30, min: 1, max: 180),
    ];
}
