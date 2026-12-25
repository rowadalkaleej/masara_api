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
    public static readonly Error ReferralStudentLeft =
        Error.Conflict("diagnosis.referrals.student_left", "A referral is sent for an applicant or an enrolled student.");
    public static readonly Error ReferralDecided = Error.Conflict("diagnosis.referrals.already_decided", "The referral was already accepted or declined.");
    public static readonly Error ReferralSupervisorOnly =
        Error.Forbidden("diagnosis.referrals.supervisor_only", "Only a Supervisor accepts or declines a referral.");

    public static readonly Error DiagnosisNotFound =
        Error.NotFound("diagnosis.educational_diagnoses.not_found", "The educational diagnosis was not found.");
    public static readonly Error DiagnosisSupervisorOnly =
        Error.Forbidden("diagnosis.educational_diagnoses.supervisor_only", "Only a Supervisor changes an educational diagnosis.");
    public static readonly Error DiagnosisAlreadyOpen =
        Error.Conflict("diagnosis.educational_diagnoses.already_open", "The student already has an educational diagnosis in progress.");
    public static readonly Error GuardianAlreadyTold =
        Error.Conflict("diagnosis.educational_diagnoses.guardian_already_told", "The guardian was already told that the diagnosis has started.");

    public static readonly Error ConsentNotFound = Error.NotFound("diagnosis.consent.not_found", "There is no consent on file.");
    public static readonly Error ConsentFileType = Error.BadRequest("diagnosis.consent.file_type", "The file must be a PDF, JPEG or PNG.");
    public static readonly Error ConsentFileTooLarge = Error.BadRequest("diagnosis.consent.file_too_large", "The file is larger than 10 MB.");
}