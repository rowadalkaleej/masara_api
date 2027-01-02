using System.Text.RegularExpressions;
using BuildingBlocks;
using BuildingBlocks.Definitions;
using Catalog.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.SpecialEducation;

/// <summary>
/// An entry that nothing counts can be deleted, so each place that stores the id of a catalog entry must be counted
/// (FR-DEF-04). These tests read the places from the models of all modules: a new one fails here until it is counted, or is
/// named as something else.
/// </summary>
[Collection(ApiCollection.Name)]
[Trait("Category", "Lists")]
public sealed class CatalogUsageCoverageTests(ApiFactory factory)
{
    /// <summary>The columns that name a catalog entry in use, and the columns a count of them may filter on.</summary>
    private static readonly Dictionary<string, string[]> Counted = new()
    {
        ["catalog.definitions.ParentId"] = [],
        ["catalog.definitions.Attributes"] = ["Type"], // the mastery criteria of a skill
        ["catalog.definition_links.TargetId"] = [],
        ["catalog.definition_links.SourceId"] = ["Name"], // the link sets that the other entry lists too
        ["catalog.branch_services.DefinitionId"] = [],
        ["catalog.standard_set_entries.DefinitionId"] = [],
        ["catalog.age_range_default_templates.TemplateId"] = [],
        ["catalog.own_text_objectives.SkillItemId"] = ["ObjectiveId"],
        ["catalog.own_text_objectives.ObjectiveId"] = ["SkillItemId"],
        ["catalog.checklist_versions.Items"] = [],
        ["catalog.checklist_versions.ChecklistId"] = ["UsedAt"], // the versions no diagnosis used go with the checklist
        ["education.program_domains.DomainId"] = [],
        ["education.program_specializations.SpecializationId"] = [],
        ["education.group_domains.DomainId"] = [],
        ["education.teacher_specializations.SpecializationId"] = [],
        ["diagnosis.medical_diagnoses.DiagnosisId"] = ["CategoryId"],
        ["diagnosis.medical_diagnoses.CategoryId"] = ["DiagnosisId"],
        ["diagnosis.educational_diagnoses.CategoryId"] = [],
        ["diagnosis.sections.DisciplineId"] = [],
        ["diagnosis.section_checklists.ChecklistId"] = [],
        ["diagnosis.section_items.SkillItemId"] = ["SkillAreaId"],
        ["diagnosis.section_items.SkillAreaId"] = ["SkillItemId"],
        ["diagnosis.section_tool_results.ToolId"] = [],
        ["iep.ieps.AgeRangeId"] = ["TemplateId"],
        ["iep.ieps.TemplateId"] = ["AgeRangeId"],
        ["iep.iep_goals.DomainId"] = ["SubjectId"],
        ["iep.iep_goals.SubjectId"] = ["DomainId"], // an entry of Education, which asks the same providers
        ["iep.iep_points.SkillItemId"] = [],
        ["iep.iep_objectives.CatalogObjectiveId"] = ["StrategyId"],
        ["iep.iep_objectives.StrategyId"] = ["CatalogObjectiveId"],
        ["iep.iep_objective_sources.DiagnosisId"] = [],
        ["iep.iep_present_levels.DomainId"] = [],
        ["iep.iep_session_services.ServiceId"] = [],
        ["iep.iep_support_services.ServiceId"] = [],
        ["iep.iep_accommodations.AccommodationId"] = [],
        ["iep.iep_accommodation_subjects.SubjectId"] = [], // an entry of Education, like that of a goal
        ["iep.iep_session_forms.SessionFormId"] = [],
        ["iep.iep_behaviour_strategies.StrategyId"] = [],
        // What stays of erased students.
        ["iep.anonymous_goals.DomainId"] = ["SubjectId"],
        ["iep.anonymous_goals.SubjectId"] = ["DomainId"],
        ["iep.anonymous_objectives.CatalogObjectiveId"] = [],
        ["iep.anonymous_session_results.ServiceId"] = [],
        ["students.anonymous_students.DiagnosisIds"] = ["CategoryIds"],
        ["students.anonymous_students.CategoryIds"] = ["DiagnosisIds"],
        ["students.anonymous_marks.SubjectId"] = [], // an entry of Education
        ["students.anonymous_enrolments.StageId"] = ["GradeId", "ProgramId"], // an entry of Education
    };

    /// <summary>Columns that keep no entry: they go with it, copy what is counted elsewhere, or hold other things.</summary>
    private static readonly HashSet<string> NoUse =
    [
        // Deleted with the entry.
        "catalog.age_range_default_templates.AgeRangeId", "catalog.definition_revisions.DefinitionId", "catalog.definition_revisions.Content",
        "catalog.session_form_versions.SessionFormId", "catalog.session_form_versions.Content",
        // Copies of link rows, for the history.
        "catalog.definitions.Links", "education.groups.Domains", "education.programs.Links",
        // What a version was at the time, for the history. Its items are counted.
        "catalog.checklist_versions.Content",
        // The checklist of an item is on its section too, where it is counted.
        "diagnosis.section_item_places.ChecklistId",
        // No entries of the catalog.
        "diagnosis.section_tool_results.Scores", "diagnosis.sections.RatingMeanings", // the wording of the rating scale at signing
        "configuration.setting_changes.NewValue", "configuration.setting_changes.OldValue", "configuration.setting_values.Value",
        "configuration.setting_definitions.Constraints", "configuration.setting_definitions.DefaultValue", "identity.security_events.Details",
        "shared.audit_logs.changed_columns", "shared.audit_logs.new_values", "shared.audit_logs.old_values", "shared.outbox_messages.content",
        "notifications.notifications.SubjectId", // a message of a conversation
        "education.days_off.AddedLater", // dates
        "iep.iep_history.Changes", // the names of entries as they were, without their ids
        "iep.iep_objectives.StoppedPoints", // points of the IEP
        "conversations.requested_activities.ObjectiveId", // an objective of the IEP
        "iep.iep_deletions.PrintedBy", // users
        "iep.iep_session_changes.Before", "iep.iep_session_changes.After", // the record of a session, with the objectives of the IEP
        "iep.iep_session_answers.QuestionId", // a question within a session form, kept with its wording: it can go from the form
        "iep.progress_reports.RootId", // the first version of the same report
        "iep.progress_reports.ReportRequestId", // a conversation
        "iep.progress_reports.Snapshot", // what the guardians read: names as they were, and the objectives of the IEP
    ];

    /// <summary>What an id column of any table is called when it names something other than a catalog entry. A name that ends in
    /// "By" is a user.</summary>
    private static readonly HashSet<string> OtherIds =
    [
        "BranchId", "ScopeId",
        "UserId", "ActorUserId", "TargetUserId", "ManagerUserId", "HeadUserId", "AuthorId", "TeacherId", "TeacherBeforeId", "AssigneeId", "ResponsibleId", "SessionId", "FamilyId",
        "GuardianId", // a user
        "ReportId", // a progress report
        "AppointmentId", // of a Supervisor
        "ProviderId", // of a session service
        "SubstituteId", // of a session
        "DraftSessionId", // the session that a line of the history is about
        "FormerGroupId", // the group that a session was in
        "FileId", "SessionFileId", // a file of a session, also one that is gone
        "AccessStamp",
        "StudentId", "FromStudentId", "ToStudentId", "NationalityId", "EducationLevelId",
        "AcademicYearId", "TermId", "StartTermId", "EndTermId", "GradeId", "ProgramId", "GroupId", "GradeSubjectId", "ComponentId",
        "IepId", "EducationalDiagnosisId",
        "event_id",
        "AnonymousStudentId",
    ];

    /// <summary>The free JSON attributes that name no other entry. A reference attribute is a link, and needs no line here.</summary>
    private static readonly HashSet<string> JsonWithoutEntries =
    [
        "catalog.evaluation_scale.levels", "catalog.medical_diagnosis.subtypes", "catalog.objective.masteryRule",
        "catalog.session_form.questions", "catalog.session_form.requiredAttachments", "catalog.iep_template.masteryRule",
        "catalog.checklist.masteryRule",
    ];

    [Fact]
    public void EveryColumnWithAnId_IsCounted_OrNamesNoCatalogEntry()
    {
        string[] columns = Columns();
        string[] unknown = [.. columns.Where(c => !Counted.ContainsKey(c) && !NoUse.Contains(c))];
        Assert.True(unknown.Length == 0, $"""
            These columns can hold the id of a catalog entry, and nothing says whether they do: {string.Join(", ", unknown)}.
            If one does, count it in an IDefinitionUsageProvider and add it to {nameof(Counted)}: without that the entry can be deleted while it is in use.
            If not, add it to {nameof(NoUse)}, or its name to {nameof(OtherIds)}.
            See "Deleting an entry" in masara_docs/api/modules/catalog.md.
            """);

        string[] gone = [.. Counted.Keys.Concat(NoUse).Except(columns)];
        Assert.True(gone.Length == 0, $"No longer in a model, take them out of this test: {string.Join(", ", gone)}.");
    }

    [Fact]
    public async Task EveryCountedColumn_IsReadByAUsageProvider_WithNoOtherFilter()
    {
        using QueryCounter queries = new();
        await CountAllAsync();

        List<string> problems = [];
        foreach ((string column, string[] filters) in Counted)
        {
            int dot = column.LastIndexOf('.');
            (string table, string name) = (column[..dot], column[(dot + 1)..]);
            string[][] conditions = [.. queries.Commands.Select(sql => ConditionsOn(table, sql)).Where(c => c.Contains(name))];
            if (conditions.Length == 0)
            {
                problems.Add($"{column} is not counted.");
            }
            else if (!conditions.Any(c => c.All(other => other == name || filters.Contains(other))))
            {
                problems.Add($"{column} is counted only for some rows: the count filters on {string.Join(", ", conditions.SelectMany(c => c).Distinct().Where(o => o != name).Except(filters))} too.");
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public async Task EveryJsonAttributeAndInverseLink_IsCounted_OrNamesNoCatalogEntry()
    {
        HashSet<string> kinds = await CountAllAsync();

        foreach (DefinitionTypeSpec type in CatalogDefinitions.Registry.All)
        {
            foreach (string attribute in type.Attributes.Where(a => a.Kind == AttributeKind.Json).Select(a => $"{type.Key}.{a.Name}"))
            {
                Assert.True(kinds.Contains(attribute) != JsonWithoutEntries.Contains(attribute),
                    $"{attribute} is free JSON. If it can name another entry, count it as \"{attribute}\" in CatalogUsageProvider; if not, add it to {nameof(JsonWithoutEntries)}.");
            }

            foreach (LinkSpec set in type.Links.Where(l => l.IsInverse))
            {
                Assert.True(kinds.Contains($"{type.Key}.{set.Name}"), $"{type.Key} lists entries in {set.Name}, and no usage provider counts that for them.");
            }
        }
    }

    /// <summary>Every column of every module with an id or JSON, less those that by their key or name hold something else.</summary>
    private string[] Columns()
    {
        using IServiceScope scope = factory.Services.CreateScope();
        SortedSet<string> columns = new(StringComparer.Ordinal);
        foreach (ModuleDbContextType module in scope.ServiceProvider.GetServices<ModuleDbContextType>())
        {
            var db = (DbContext)scope.ServiceProvider.GetRequiredService(module.ContextType);
            foreach (IEntityType entity in db.Model.GetEntityTypes().Where(e => e.GetTableName() is not null))
            {
                foreach (IProperty property in entity.GetProperties().Where(MayNameAnEntry))
                {
                    columns.Add($"{entity.GetSchema()}.{entity.GetTableName()}.{property.GetColumnName()}");
                }
            }
        }

        return [.. columns];
    }

    private static bool MayNameAnEntry(IProperty property)
    {
        string type = property.GetColumnType();
        if (type is "jsonb" or "json" or "uuid[]")
        {
            return true;
        }

        string name = property.GetColumnName();
        IForeignKey[] keys = [.. property.GetContainingForeignKeys()];
        return type == "uuid"
            && !(property.IsPrimaryKey() && name.Equals("Id", StringComparison.OrdinalIgnoreCase))
            && !(keys.Length > 0 && keys.All(k => k.PrincipalEntityType.ClrType != typeof(ReferenceDefinition)))
            && !name.EndsWith("By", StringComparison.Ordinal)
            && !OtherIds.Contains(name);
    }

    /// <summary>Asks every module for the uses of an entry of every type, as a delete does. Answers with the kinds of use.</summary>
    private async Task<HashSet<string>> CountAllAsync()
    {
        using IServiceScope scope = factory.Services.CreateScope();
        HashSet<string> kinds = [];
        foreach (IDefinitionUsageProvider provider in scope.ServiceProvider.GetServices<IDefinitionUsageProvider>())
        {
            foreach (DefinitionTypeSpec type in CatalogDefinitions.Registry.All)
            {
                kinds.UnionWith((await provider.CountAsync(Guid.NewGuid(), type.Key)).Select(u => u.Kind));
            }
        }

        return kinds;
    }

    /// <summary>The columns of the table in the WHERE of a query on it.</summary>
    private static string[] ConditionsOn(string table, string sql)
    {
        Match from = Regex.Match(sql, $@"FROM {Regex.Escape(table)} AS (\w+)\s+WHERE (.*?)(GROUP BY|\) AS|$)", RegexOptions.Singleline);
        return from.Success
            ? [.. Regex.Matches(from.Groups[2].Value, $@"\b{from.Groups[1].Value}\.""(\w+)""").Select(m => m.Groups[1].Value).Distinct()]
            : [];
    }
}
