using SharedKernel;

namespace Diagnosis.Domain;

internal static class DiagnosisErrors
{
    public static readonly Error StudentNotFound = Error.NotFound("diagnosis.students.not_found", "The student was not found.");

    public static readonly Error MedicalDiagnosisNotFound =
        Error.NotFound("diagnosis.medical_diagnoses.not_found", "The medical diagnosis was not found.");
    public static readonly Error MedicalDiagnosisSupervisorOnly =
        Error.Forbidden("diagnosis.medical_diagnoses.supervisor_only", "Only a Supervisor changes the medical diagnoses of a student.");
    public static readonly Error AlreadyNoLongerApplies =
        Error.Conflict("diagnosis.medical_diagnoses.already_no_longer_applies", "The medical diagnosis was already marked as no longer applying.");
    public static readonly Error ReportOnFile =
        Error.Conflict("diagnosis.medical_diagnoses.report_on_file", "The report of the medical diagnosis is already on file.");
    public static readonly Error MedicalDiagnosisNotOffered =
        Error.BadRequest("diagnosis.medical_diagnoses.diagnosis_not_offered", "Choose an active medical diagnosis of the catalog.");
    public static readonly Error SubtypeNotOfDiagnosis =
        Error.BadRequest("diagnosis.medical_diagnoses.subtype_not_of_diagnosis", "The sub-type is not one of the chosen diagnosis.");

    public static readonly Error CareTeamNotStaffOfBranch =
        Error.BadRequest("diagnosis.care_team.not_staff_of_branch", "Choose an active teacher or specialist of the student's branch.");
    public static readonly Error CareTeamAlreadyMember = Error.Conflict("diagnosis.care_team.already_member", "This person is already on the care team.");
    public static readonly Error CareTeamNotMember = Error.NotFound("diagnosis.care_team.not_member", "This person is not on the care team.");
    public static readonly Error CareTeamOutsideSpecialization = Error.Forbidden(
        "diagnosis.care_team.outside_specialization", "A Branch Manager adds only staff who hold a specialization the student requires.");
    public static readonly Error CareTeamNotAllowed = Error.Forbidden("diagnosis.care_team.not_allowed", "You may not make this change to the care team.");

    public static readonly Error MedicalFileNotFound = Error.NotFound("diagnosis.medical_files.not_found", "The file was not found.");
    public static readonly Error MedicalFileType =
        Error.BadRequest("diagnosis.medical_files.file_type", "The file must be a PDF, JPEG or PNG, or an Excel workbook (.xlsx) for an assessment report.");
    public static readonly Error MedicalFileTooLarge = Error.BadRequest("diagnosis.medical_files.file_too_large", "The file is larger than 10 MB.");
    public static readonly Error ExcelOnlyForAssessmentReport =
        Error.BadRequest("diagnosis.medical_files.excel_only_for_assessment_report", "An Excel file is attached only as an assessment report.");

    public static readonly Error UploadNotFound = Error.NotFound("diagnosis.report_uploads.not_found", "The upload was not found.");
    public static readonly Error UploadAlreadyAccepted = Error.Conflict("diagnosis.report_uploads.already_accepted", "The upload was already accepted.");
    public static readonly Error UploadChooseRecord = Error.BadRequest(
        "diagnosis.report_uploads.choose_record", "Choose a medical diagnosis of the student, or enter a new one, not both.");

    public static readonly Error ReferralNotFound = Error.NotFound("diagnosis.referrals.not_found", "The referral was not found.");

    /// <summary>For whatever starts or plans a diagnosis, not for a referral alone.</summary>
    public static readonly Error StudentLeft =
        Error.Conflict("diagnosis.referrals.student_left", "This is only for an applicant or an enrolled student.");
    public static readonly Error ReferralDecided = Error.Conflict("diagnosis.referrals.already_decided", "The referral was already accepted or declined.");
    public static readonly Error ReferralSupervisorOnly =
        Error.Forbidden("diagnosis.referrals.supervisor_only", "Only a Supervisor accepts or declines a referral.");

    public static readonly Error DiagnosisNotFound =
        Error.NotFound("diagnosis.educational_diagnoses.not_found", "The educational diagnosis was not found.");
    public static readonly Error DiagnosisSupervisorOnly =
        Error.Forbidden("diagnosis.educational_diagnoses.supervisor_only", "Only a Supervisor changes an educational diagnosis.");
    public static readonly Error DiagnosisAlreadyOpen =
        Error.Conflict("diagnosis.educational_diagnoses.already_open", "The student already has an educational diagnosis in progress.");
    public static readonly Error NoApprovedDiagnosis = Error.Conflict(
        "diagnosis.educational_diagnoses.no_approved_diagnosis", "A re-diagnosis starts from an approved diagnosis, and the student has none.");
    public static readonly Error ChecklistNotUsed = Error.BadRequest(
        "diagnosis.educational_diagnoses.checklist_not_used", "Choose the new version only of checklists that the last approved diagnosis used.");
    public static readonly Error DueDateInPast =
        Error.BadRequest("diagnosis.educational_diagnoses.due_date_in_past", "The due date of a re-diagnosis is today or later.");
    public static readonly Error GuardianAlreadyTold =
        Error.Conflict("diagnosis.educational_diagnoses.guardian_already_told", "The guardian was already told that the diagnosis has started.");

    public static readonly Error DiagnosisNotOpen =
        Error.Conflict("diagnosis.educational_diagnoses.not_open", "The educational diagnosis is no longer open, so nothing in it changes.");
    public static readonly Error LineOutOfRange =
        Error.BadRequest("diagnosis.educational_diagnoses.line_out_of_range", "The weak-point line is a whole number from 0 to 10.");
    public static readonly Error DiagnosisNotSubmitted = Error.Conflict(
        "diagnosis.educational_diagnoses.not_submitted", "Only a diagnosis whose sections are all signed is reviewed and approved, and only once.");
    public static readonly Error CategoryRequired =
        Error.BadRequest("diagnosis.educational_diagnoses.category_required", "Choose the category of the diagnosis.");
    public static readonly Error CategoryNotOffered =
        Error.BadRequest("diagnosis.educational_diagnoses.category_not_offered", "Choose an active medical category of the catalog.");
    public static readonly Error OutcomeRequired =
        Error.BadRequest("diagnosis.educational_diagnoses.outcome_required", "Record the outcome of the diagnosis.");
    public static readonly Error ReviewDateNotAllowed = Error.BadRequest(
        "diagnosis.educational_diagnoses.review_date_not_allowed", "A review date is set only with the outcome Under observation.");
    public static readonly Error ReviewDateInPast =
        Error.BadRequest("diagnosis.educational_diagnoses.review_date_in_past", "The review date is today or later.");
    public static readonly Error DecisionsIncomplete = Error.BadRequest(
        "diagnosis.educational_diagnoses.decisions_incomplete", "Give one decision for each item of the review, and for no other.");
    public static readonly Error DecisionNotAllowed = Error.BadRequest(
        "diagnosis.educational_diagnoses.decision_not_allowed", "Only a weak point or a strength is added to the IEP, and only a weak point is monitored.");
    public static readonly Error DecisionPriorityRequired = Error.BadRequest(
        "diagnosis.educational_diagnoses.priority_required", "Give every weak point a priority, unless nothing is done about it.");

    public static readonly Error SectionNotFound = Error.NotFound("diagnosis.sections.not_found", "The diagnosis section was not found.");
    public static readonly Error DisciplineNotOffered =
        Error.BadRequest("diagnosis.sections.discipline_not_offered", "Choose a discipline the catalog offers for the student.");
    public static readonly Error SectionAlreadyPicked =
        Error.Conflict("diagnosis.sections.already_picked", "The educational diagnosis already has a section of this discipline.");
    public static readonly Error AssigneeNotStaffOfBranch =
        Error.BadRequest("diagnosis.sections.assignee_not_staff_of_branch", "Choose an active teacher or specialist of the student's branch.");
    public static readonly Error SectionSigned = Error.Conflict("diagnosis.sections.signed", "The section is signed, so it no longer changes.");
    public static readonly Error SectionNotSigned = Error.Conflict("diagnosis.sections.not_signed", "Only a signed section is returned.");
    public static readonly Error SectionNotYours = Error.Forbidden("diagnosis.sections.not_yours", "You may read this section and not fill it.");
    public static readonly Error SectionSupervisorOnly = Error.Forbidden("diagnosis.sections.supervisor_only", "Only a Supervisor does this.");
    public static readonly Error ItemsPermission =
        Error.Forbidden("diagnosis.sections.items_permission", "You may not add or remove the items of a section.");
    public static readonly Error ItemNotOffered =
        Error.BadRequest("diagnosis.sections.item_not_offered", "Choose skill items the catalog offers for the student and this discipline.");
    public static readonly Error ItemNotOnSection = Error.BadRequest("diagnosis.sections.item_not_on_section", "The item is not on the section.");

    /// <summary>For the item the route names; <see cref="ItemNotOnSection"/> is for one in the body.</summary>
    public static readonly Error ItemNotFound = Error.NotFound("diagnosis.sections.item_not_on_section", "The item is not on the section.");
    public static readonly Error ItemAlreadyOnSection = Error.Conflict("diagnosis.sections.item_already_on_section", "The item is already on the section.");
    public static readonly Error ToolNotOffered =
        Error.BadRequest("diagnosis.sections.tool_not_offered", "Choose tools the catalog offers for the student and this discipline.");
    public static readonly Error RatingOutOfRange = Error.BadRequest("diagnosis.sections.rating_out_of_range", "A rating is a whole number from 0 to 10.");
    public static readonly Error AnswerDoesNotFit = Error.BadRequest("diagnosis.sections.answer_does_not_fit", "The answer does not fit the type of its item.");
    public static readonly Error ChecklistNotOffered =
        Error.BadRequest("diagnosis.sections.checklist_not_offered", "Choose an active checklist of the section's discipline.");
    public static readonly Error ChecklistAlreadyAdded = Error.Conflict("diagnosis.sections.checklist_already_added", "The checklist is already on the section.");
    public static readonly Error NotAssessedNeedsNote =
        Error.BadRequest("diagnosis.sections.not_assessed_needs_note", "Say in the note why the item could not be assessed.");
    public static readonly Error WeakPointsUndecided =
        Error.BadRequest("diagnosis.sections.weak_points_undecided", "Propose a decision for every weak point of the section.");
    public static readonly Error ProposalNotAllowed = Error.BadRequest(
        "diagnosis.sections.proposal_not_allowed", "A strength is proposed only for the IEP, and an item without an answer that counts not at all.");
    public static readonly Error PriorityRequired = Error.BadRequest("diagnosis.sections.priority_required", "Give every weak point a priority.");
    public static readonly Error ReturnReasonRequired = Error.BadRequest("diagnosis.sections.return_reason_required", "Give the reason for returning the section.");
    public static readonly Error OutsideCentreRequired = Error.BadRequest("diagnosis.sections.outside_centre_required", "Give the name of the outside centre.");
    public static readonly Error OutsideReportRequired = Error.BadRequest("diagnosis.sections.outside_report_required", "Attach the report of the outside centre.");

    public static readonly Error VisibilitySupervisorOnly =
        Error.Forbidden("diagnosis.visibility.supervisor_only", "Only a Supervisor decides what the guardian sees.");

    public static readonly Error ParentItemsOff = Error.Conflict("diagnosis.parent_items.off", "The school does not ask for these answers.");
    public static readonly Error ParentItemsClosed =
        Error.Conflict("diagnosis.parent_items.closed", "The educational diagnosis is no longer open, so the parent items are closed.");
    public static readonly Error ParentItemNotInDiagnosis =
        Error.BadRequest("diagnosis.parent_items.item_not_in_diagnosis", "Choose items that are on a section of the diagnosis.");
    public static readonly Error ParentItemNotAsked = Error.BadRequest("diagnosis.parent_items.item_not_asked", "The school does not ask about this item.");
    public static readonly Error ParentAnswerDoesNotFit =
        Error.BadRequest("diagnosis.parent_items.answer_does_not_fit", "The answer does not fit the type of its item.");
    public static readonly Error ParentRatingOutOfRange =
        Error.BadRequest("diagnosis.parent_items.rating_out_of_range", "A rating is a whole number from 0 to 10.");
    public static readonly Error ParentItemsSupervisorOnly =
        Error.Forbidden("diagnosis.parent_items.supervisor_only", "Only a Supervisor chooses the parent items.");

    public static readonly Error ConsentNotFound = Error.NotFound("diagnosis.consent.not_found", "There is no consent on file.");
    public static readonly Error ConsentFileType = Error.BadRequest("diagnosis.consent.file_type", "The file must be a PDF, JPEG or PNG.");
    public static readonly Error ConsentFileTooLarge = Error.BadRequest("diagnosis.consent.file_too_large", "The file is larger than 10 MB.");
}