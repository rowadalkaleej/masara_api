using SharedKernel;

namespace Students.Domain;

internal static class StudentsErrors
{
    public static readonly Error StudentNotFound = Error.NotFound("students.students.not_found", "The student was not found.");
    public static readonly Error ErasureStudentActive = Error.Conflict("students.erasure.student_active", "The student is at the school: their data is not erased.");
    public static readonly Error ErasureRestFirst = Error.Conflict("students.erasure.rest_first", "The medical part is erased only after, or together with, the rest.");
    public static readonly Error IdNumberTaken = Error.Conflict("students.students.id_number_taken", "Another student has this ID number.");
    public static readonly Error IdChangeNeedsCode = Error.Conflict("students.students.id_change_needs_code", "The ID number changes only through the ID change, with a code.");
    public static readonly Error NationalityInvalid = Error.BadRequest("students.students.nationality_invalid", "Choose an active nationality.");
    public static readonly Error BranchInvalid = Error.BadRequest("students.students.branch_invalid", "Choose an active branch.");
    public static readonly Error PreviousSchoolNotFound = Error.NotFound("students.previous_schools.not_found", "The previous school was not found.");
    public static readonly Error ParentNotFound = Error.NotFound("students.parents.not_found", "The parent was not found.");
    public static readonly Error ParentRequired = Error.BadRequest("students.parents.parent_required", "Choose a parent or give the new parent's details.");
    public static readonly Error ContactMismatch = Error.Conflict("students.parents.contact_mismatch", "The phone or email belongs to a person with another ID number.");
    public static readonly Error AlreadyLinked = Error.Conflict("students.parents.already_linked", "This parent is already a guardian of the student.");
    public static readonly Error GuardianNotFound = Error.NotFound("students.guardians.not_found", "The guardian was not found for this student.");
    public static readonly Error PrimaryRequired = Error.Conflict("students.guardians.primary_required", "A student keeps one primary guardian: make another guardian primary instead.");
    public static readonly Error GuardianRequired = Error.Conflict("students.guardians.required", "An applicant or active student keeps at least one guardian; an active student needs a primary guardian and one with access.");
    public static readonly Error AccessRequired = Error.Conflict("students.guardians.access_required", "At least one guardian of the student must have access.");
    public static readonly Error FamilyNotFound = Error.NotFound("students.families.not_found", "The family was not found.");
    public static readonly Error FamilyCardTaken = Error.Conflict("students.families.card_taken", "Another family has this family card number.");
    public static readonly Error FamilyHeadInvalid = Error.BadRequest("students.families.head_invalid", "The family head must be a guardian of one of its students.");
    public static readonly Error SiblingInvalid = Error.BadRequest("students.siblings.invalid", "Choose another student.");
    public static readonly Error AlreadySiblings = Error.Conflict("students.siblings.already", "The students are already brothers or sisters.");
    public static readonly Error SiblingNotFound = Error.NotFound("students.siblings.not_found", "The brother or sister link was not found.");
    public static readonly Error EnrolmentNotFound = Error.NotFound("students.enrolments.not_found", "The enrolment was not found.");
    public static readonly Error YearClosed = Error.Conflict("students.enrolments.year_closed", "The academic year is closed.");
    public static readonly Error TermInvalid = Error.BadRequest("students.enrolments.term_invalid", "Choose a regular term of the year inside the enrolment.");
    public static readonly Error GroupInvalid = Error.BadRequest("students.enrolments.group_invalid", "Choose an open group of the student's branch in that year.");
    public static readonly Error GroupGradeMismatch = Error.Conflict("students.enrolments.group_grade_mismatch", "The group belongs to another grade.");
    public static readonly Error GradeInvalid = Error.BadRequest("students.enrolments.grade_invalid", "Choose an active grade.");
    public static readonly Error ProgramInvalid = Error.BadRequest("students.enrolments.program_invalid", "Choose an active programme that covers the grade.");
    public static readonly Error EnrolmentOverlap = Error.Conflict("students.enrolments.overlap", "The student is already enrolled in one of these terms.");
    public static readonly Error EnrolmentEnded = Error.Conflict("students.enrolments.ended", "The enrolment has ended.");
    public static readonly Error TransferNotAllowed = Error.Forbidden("students.transfer.not_allowed", "Moving students between branches needs the organization permission.");
    public static readonly Error SameBranch = Error.BadRequest("students.transfer.same_branch", "Choose another branch.");
    public static readonly Error ImageTooLarge = Error.BadRequest("students.photo.too_large", "The photo is larger than 2 MB.");
    public static readonly Error ImageType = Error.BadRequest("students.photo.type", "The photo must be a PNG, JPEG or WebP image.");
    public static readonly Error SheetNotFound = Error.NotFound("students.scores.sheet_not_found", "The score sheet was not found.");
    public static readonly Error ScoresNotAllowed = Error.Forbidden("students.scores.not_allowed", "You may not change these marks.");
    public static readonly Error NoComponents = Error.Conflict("students.scores.no_components", "The subject has no mark components for this term; set its scale first.");
    public static readonly Error PeriodRequired = Error.BadRequest("students.scores.period_required", "Choose a term period from 1 to 4.");
    public static readonly Error YearResultNotFound = Error.NotFound("students.year_results.not_found", "The year result has not been saved yet.");
    public static readonly Error YearResultNotApproved = Error.Conflict("students.year_results.not_approved", "Approve the year result before publishing it.");
    public static readonly Error NoPrimaryPhone = Error.Conflict("students.students.no_primary_phone", "The student's primary guardian has no phone to send the code to.");
    public static readonly Error CodeInvalid = Error.BadRequest("students.students.code_invalid", "The code is wrong or has expired.");
    public static readonly Error ImageNotFound = Error.NotFound("students.photo.not_found", "The student has no photo.");
}
