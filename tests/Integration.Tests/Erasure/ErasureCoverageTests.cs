using System.Text.RegularExpressions;
using BuildingBlocks;
using BuildingBlocks.Erasure;
using Integration.Tests.Students;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Students.Contracts.Erasure;

namespace Integration.Tests.Erasure;

/// <summary>
/// An erasure that forgets a table leaves data of a child behind, and nobody would see it. These tests read the tables from the models of all
/// modules: a new one fails here until somebody says what an erasure does with it.
/// </summary>
[Trait("Category", "Lists")]
public sealed class ErasureCoverageTests(ApiFactory factory) : ErasureTestBase(factory)
{
    /// <summary>The rows of the student go: by a DELETE, or with the row they belong to.</summary>
    private static readonly HashSet<string> Erased =
    [
        "students.students", "students.enrolments", "students.student_guardians", "students.student_relatives", "students.student_previous_schools", "students.student_suspensions",
        "students.subject_scores", "students.subject_term_levels", "students.year_results", "students.families", "students.file_changes",
        "diagnosis.student_care_team_members", "diagnosis.consents_on_file", "diagnosis.consent_openings", "diagnosis.educational_diagnoses",
        "diagnosis.re_diagnosis_due_dates", "diagnosis.re_diagnosis_reminders", "diagnosis.review_reminders", "diagnosis.hidden_parts", "diagnosis.parent_items",
        "diagnosis.parent_items_requests", "diagnosis.guardian_uploads", "diagnosis.medical_diagnoses", "diagnosis.medical_files", "diagnosis.medical_file_openings",
        "diagnosis.report_reminders", "diagnosis.student_facts", "diagnosis.referrals", "diagnosis.sections", "diagnosis.item_decisions", "diagnosis.item_proposals",
        "diagnosis.outside_reports", "diagnosis.outside_report_openings", "diagnosis.section_checklists", "diagnosis.section_item_places", "diagnosis.section_items",
        "diagnosis.section_tool_results",
        "iep.ieps", "iep.accommodation_looks", "iep.activation_reminders", "iep.end_notices", "iep.reassignment_notices", "iep.review_reminders", "iep.class_schedule_changes", "iep.class_schedule_places",
        "iep.iep_accommodation_subjects", "iep.iep_accommodations", "iep.iep_behaviour_strategies", "iep.iep_behaviours", "iep.iep_class_timetable_openings",
        "iep.iep_class_timetables", "iep.iep_consultations", "iep.iep_deletions", "iep.iep_family_practices", "iep.iep_goals", "iep.iep_history", "iep.iep_medical_support",
        "iep.iep_meeting_copies", "iep.iep_meeting_copy_openings", "iep.iep_objective_marks", "iep.iep_objective_sources", "iep.iep_objectives", "iep.iep_points",
        "iep.iep_present_levels", "iep.iep_printings", "iep.iep_review_flags", "iep.iep_review_decisions", "iep.iep_review_file_openings", "iep.iep_review_files", "iep.iep_review_views",
        "iep.iep_reviews", "iep.iep_session_changes", "iep.iep_session_forms", "iep.iep_session_results", "iep.iep_session_services", "iep.iep_sessions",
        "iep.iep_suggestions", "iep.left_open_notices", "iep.iep_support_services", "iep.iep_team_meetings", "iep.iep_transition_actions", "iep.iep_transitions", "iep.kept_medical_support",
        "iep.progress_reports", "iep.report_comments", "iep.report_notes", "iep.report_openings",
        "iep.iep_session_answers", "iep.iep_session_required_files", "iep.iep_session_files", "iep.iep_session_file_openings", "iep.iep_session_file_removals",
        "conversations.conversations", "conversations.participants", "conversations.messages", "conversations.message_reads", "conversations.read_marks",
        "conversations.attachments", "conversations.audit_entries", "conversations.activity_requests", "conversations.requested_activities", "conversations.done_marks",
        "conversations.inbox_entries", "conversations.last_seen", "conversations.report_discussions", "conversations.report_request_links",
        "conversations.report_request_reads",
        "notifications.notifications", "notifications.deliveries", "notifications.one_time_codes",
        "catalog.own_text_objectives",
        "identity.users", "identity.user_sign_ins", "identity.user_sessions", "identity.password_reset_tokens", "identity.user_role_assignments", "identity.user_claims",
        "identity.user_logins", "identity.user_tokens", "identity.supervisor_appointments", "identity.supervisor_appointment_declines",
        "shared.outbox_messages",
    ];

    /// <summary>These stay after an erasure, with nothing in them that leads to the student.</summary>
    private static readonly Dictionary<string, string> Kept = new()
    {
        ["students.anonymous_students"] = "what stays for analysis",
        ["students.anonymous_enrolments"] = "what stays for analysis",
        ["students.anonymous_marks"] = "what stays for analysis",
        ["students.anonymous_year_results"] = "what stays for analysis",
        ["iep.anonymous_ieps"] = "what stays for analysis",
        ["iep.anonymous_goals"] = "what stays for analysis",
        ["iep.anonymous_objectives"] = "what stays for analysis",
        ["iep.anonymous_session_results"] = "what stays for analysis",
        ["students.erasures"] = "the bare id, for a backup that is restored",
        ["students.erasure_requests"] = "the bare id, with the decision and its reason, and without names and words",
        ["students.erasure_holds"] = "the bare id, without the note",
        ["students.erasure_messages"] = "what the person who asked is still to be told, until it was sent or finally failed",
        ["students.files_to_delete"] = "until the files are gone",
        ["shared.audit_logs"] = "without the values and the link",
        ["identity.security_events"] = "without e-mail, address, browser and details",
        ["identity.erased_accounts"] = "the bare id of an account that is gone, and when it went",
        ["shared.inbox_messages"] = "the ids of events, whose messages are gone",
    };

    /// <summary>What is written to these is no change of a student's file, so the year of an applicant does not count from it.</summary>
    private static readonly Dictionary<string, string> NoChangeOfTheFile = new()
    {
        ["notifications.notifications"] = "what somebody was told of a change",
        ["notifications.deliveries"] = "what somebody was told of a change",
        ["notifications.one_time_codes"] = "the guardian's own",
        ["identity.users"] = "the guardian's own",
        ["identity.user_sign_ins"] = "the guardian's own",
        ["identity.user_sessions"] = "the guardian's own",
        ["identity.password_reset_tokens"] = "the guardian's own",
        ["identity.user_role_assignments"] = "the guardian's own",
        ["identity.supervisor_appointments"] = "the guardian's own",
        ["identity.supervisor_appointment_declines"] = "the guardian's own",
        ["identity.user_claims"] = "the guardian's own",
        ["identity.user_logins"] = "the guardian's own",
        ["identity.user_tokens"] = "the guardian's own",
        ["conversations.last_seen"] = "the guardian's own",
        ["catalog.own_text_objectives"] = "written with the objective of an IEP, which is asked",
        ["shared.outbox_messages"] = "the message of a change that is asked",
    };

    /// <summary>The rows of these do not say when they changed. An applicant who has one is listed apart, and no period erases them. To take a table off this list,
    /// give it a time that is always there, or make it auditable.</summary>
    private static readonly string[] WithoutTime = ["iep.iep_session_results", "iep.iep_sessions"];

    /// <summary>Nothing in them is about a student.</summary>
    private static readonly HashSet<string> NoStudent =
    [
        "students.nationalities", "students.education_levels", "students.mastery_levels", "students.general_grades", "students.erasure_year_notices", "students.erasure_ledger_marks",
        "iep.rooms", "iep.teacher_absences", "iep.class_schedules",
        "conversations.response_time", "notifications.templates",
        "identity.roles", "identity.role_permissions", "identity.system_role_default_grants",
        "catalog.definitions", "catalog.definition_links", "catalog.definition_revisions", "catalog.definition_seed_markers", "catalog.age_range_default_templates",
        "catalog.checklist_versions", "catalog.session_form_versions", "catalog.branch_services", "catalog.standard_set_entries",
    ];

    /// <summary>What these modules keep is about the school.</summary>
    private static readonly HashSet<string> NoStudentSchemas = ["organization", "configuration", "education"];

    /// <summary>The columns with the key of a stored file.</summary>
    private static readonly HashSet<string> FileKeys =
    [
        "students.students.PhotoKey", "identity.users.ProfileImageKey",
        "diagnosis.consents_on_file.StorageKey", "diagnosis.guardian_uploads.StorageKey", "diagnosis.medical_files.StorageKey", "diagnosis.outside_reports.StorageKey",
        "iep.iep_class_timetables.StorageKey", "iep.iep_meeting_copies.StorageKey", "iep.iep_review_files.StorageKey", "iep.iep_session_files.StorageKey",
        "conversations.attachments.StorageKey", "conversations.done_marks.PhotoStorageKey",
    ];

    private static readonly HashSet<string> NoFileKeys =
    [
        "students.files_to_delete.StorageKey", "identity.roles.SystemKey", "identity.user_logins.ProviderKey", "notifications.notifications.TemplateKey", "notifications.templates.Key",
    ];

    [Fact]
    public void EveryTable_IsNamed()
    {
        string[] tables = [.. Entities().Select(TableOf).Concat(["identity.user_sign_ins"]).Distinct().Where(t => !NoStudentSchemas.Contains(t.Split('.')[0]))];
        string[] named = [.. Erased, .. Kept.Keys, .. NoStudent];
        Assert.True(named.Distinct().Count() == named.Length, "A table is named twice.");

        string[] unknown = [.. tables.Except(named).Order()];
        Assert.True(unknown.Length == 0, $"""
            Nothing says what an erasure does with these tables: {string.Join(", ", unknown)}.
            If one holds data of a student, delete it in the module's IStudentEraser and add it to {nameof(Erased)}; if not, add it to {nameof(NoStudent)}.
            See "Erasing a student" in masara_docs/api/data-and-persistence.md.
            """);
        Assert.Empty(named.Except(tables));

        string[] withStudent = [.. Entities().Where(e => e.GetProperties().Any(p => p.Name.EndsWith("StudentId", StringComparison.Ordinal) && p.Name != "AnonymousStudentId")).Select(TableOf)];
        Assert.Empty(withStudent.Except([.. Erased, "students.erasures", "students.erasure_requests", "students.erasure_holds"]));
    }

    /// <summary>The data of an applicant goes a year after the last change of their file. A table that is not asked for it would take a report of last month along.</summary>
    [Fact]
    public void EveryErasedTable_IsAskedWhenItChanged()
    {
        using IServiceScope scope = Factory.Services.CreateScope();
        IStudentLastChange[] modules = [.. scope.ServiceProvider.GetServices<IStudentLastChange>()];
        string[] asked = [.. modules.SelectMany(m => m.Tables)];

        string[] missed = [.. Erased.Except(asked).Except(NoChangeOfTheFile.Keys).Order()];
        Assert.True(missed.Length == 0, $"""
            Nobody asks these tables when something about a student changed last: {string.Join(", ", missed)}.
            A foreign key to a table that is asked, or a column StudentId, is enough. If a change there is none of the file, add it to {nameof(NoChangeOfTheFile)}.
            See "Erasing a student" in masara_docs/api/data-and-persistence.md.
            """);
        Assert.Empty(asked.Except(Erased));
        Assert.Empty(NoChangeOfTheFile.Keys.Intersect(asked));
        Assert.Equal(WithoutTime, modules.SelectMany(m => m.TablesWithoutTime).Order());
    }

    [Fact]
    public void EveryColumnWithTheKeyOfAFile_IsNamed()
    {
        string[] columns = [.. Entities().Where(e => !NoStudentSchemas.Contains(e.GetSchema()!)).SelectMany(e => e.GetProperties()
            .Where(p => p.ClrType == typeof(string) && p.Name.EndsWith("Key", StringComparison.Ordinal)).Select(p => $"{TableOf(e)}.{p.Name}")).Distinct().Order()];
        Assert.Equal([.. FileKeys.Concat(NoFileKeys).Order()], columns);
    }

    [Fact]
    public async Task AnErasure_DeletesFromEachTable_AndReadsTheKeyOfEachFile()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid student = await LeaverAsync(ahmed, w, "1500000090");

        using QueryCounter queries = new();
        await EraseAsync(student, ErasureParts.All);

        string[] sql = [.. queries.Commands.Select(c => c.Replace("\"", "", StringComparison.Ordinal))];
        string[] deletes = [.. sql.SelectMany(c => Regex.Matches(c, @"DELETE FROM (\w+\.\w+)", RegexOptions.IgnoreCase)).Select(m => m.Groups[1].Value)];
        (HashSet<string> deleted, string[] refused) = Work(deletes);

        if (deleted.Contains("identity.users"))
        {
            deleted.Add("identity.user_sign_ins");
        }

        Assert.Equal([], Erased.Except(deleted).Order());
        Assert.Equal([], deleted.Except(Erased).Except(["students.files_to_delete"]).Order());
        // No student has a row in every table, so the order is worked out here: these fail as soon as one has.
        Assert.True(refused.Length == 0, string.Join(Environment.NewLine, refused));
        Assert.Equal([], FileKeys.Where(k => !sql.Any(c => Regex.IsMatch(c, $@"SELECT\b.*\b{k[(k.LastIndexOf('.') + 1)..]}\b.*FROM {Regex.Escape(k[..k.LastIndexOf('.')])}\b", RegexOptions.Singleline))));
    }

    /// <summary>The tables that these statements empty, each with those the database takes along, and the keys that would refuse one of them because
    /// the rows that name it are still there.</summary>
    private (HashSet<string> Deleted, string[] Refused) Work(string[] deletes)
    {
        (string Child, string Parent, string Column, DeleteBehavior DeleteBehavior)[] keys = [.. Entities().SelectMany(e => e.GetForeignKeys()).Select(k => (TableOf(k.DeclaringEntityType), TableOf(k.PrincipalEntityType),
            k.Properties[0].Name, k.DeleteBehavior)).Distinct()];
        HashSet<string> deleted = [];
        HashSet<string> refused = [];
        foreach (string table in deletes)
        {
            // How many cascades away from the statement each table is.
            Dictionary<string, int> now = new() { [table] = 0 };
            string[] round = [table];
            for (int step = 1; round.Length > 0; step++)
            {
                round = [.. keys.Where(k => k.DeleteBehavior == DeleteBehavior.Cascade && round.Contains(k.Parent) && now.TryAdd(k.Child, step)).Select(k => k.Child)];
            }

            // PostgreSQL checks a NO ACTION key in the round after the row was deleted, and not at the end of the statement: what goes one cascade later
            // than the row it names can still be there.
            refused.UnionWith(keys
                .Where(k => k.DeleteBehavior is DeleteBehavior.Restrict or DeleteBehavior.NoAction && k.Child != k.Parent && now.ContainsKey(k.Parent) && !deleted.Contains(k.Child))
                .Where(k => k.DeleteBehavior == DeleteBehavior.Restrict || !now.TryGetValue(k.Child, out int step) || step > now[k.Parent])
                .Select(k => $"{k.Child}.{k.Column} before {k.Parent}, by {table}"));
            deleted.UnionWith(now.Keys);
        }

        return (deleted, [.. refused.Order()]);
    }

    private static string TableOf(IReadOnlyEntityType entity) => $"{entity.GetSchema()}.{entity.GetTableName()}";

    private IEntityType[] Entities()
    {
        using IServiceScope scope = Factory.Services.CreateScope();
        return [.. scope.ServiceProvider.GetServices<ModuleDbContextType>()
            .SelectMany(m => ((DbContext)scope.ServiceProvider.GetRequiredService(m.ContextType)).Model.GetEntityTypes()).Where(e => e.GetTableName() is not null)];
    }
}
