using SharedKernel;

namespace Diagnosis.Domain;

internal static class DiagnosisErrors
{
    public static readonly Error StudentNotFound = Error.NotFound("diagnosis.students.not_found", "The student was not found.");

    public static readonly Error ReferralNotFound = Error.NotFound("diagnosis.referrals.not_found", "The referral was not found.");
    public static readonly Error ReferralStudentLeft =
        Error.Conflict("diagnosis.referrals.student_left", "A referral is sent for an applicant or an enrolled student.");
    public static readonly Error ReferralDecided = Error.Conflict("diagnosis.referrals.already_decided", "The referral was already accepted or declined.");
    public static readonly Error ReferralSupervisorOnly =
        Error.Forbidden("diagnosis.referrals.supervisor_only", "Only a Supervisor accepts or declines a referral.");

    public static readonly Error DiagnosisNotFound =
        Error.NotFound("diagnosis.educational_diagnoses.not_found", "The educational diagnosis was not found.");
    public static readonly Error DiagnosisAlreadyOpen =
        Error.Conflict("diagnosis.educational_diagnoses.already_open", "The student already has an educational diagnosis in progress.");
    public static readonly Error GuardianAlreadyTold =
        Error.Conflict("diagnosis.educational_diagnoses.guardian_already_told", "The guardian was already told that the diagnosis has started.");

    public static readonly Error ConsentNotFound = Error.NotFound("diagnosis.consent.not_found", "There is no consent on file.");
    public static readonly Error ConsentFileType = Error.BadRequest("diagnosis.consent.file_type", "The file must be a PDF, JPEG or PNG.");
    public static readonly Error ConsentFileTooLarge = Error.BadRequest("diagnosis.consent.file_too_large", "The file is larger than 10 MB.");
}