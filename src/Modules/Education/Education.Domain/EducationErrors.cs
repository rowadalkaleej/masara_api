using SharedKernel;

namespace Education.Domain;

internal static class EducationErrors
{
    public static readonly Error YearNotFound = Error.NotFound("education.academic_years.not_found", "The academic year was not found.");
    public static readonly Error YearNameTaken = Error.Conflict("education.academic_years.name_taken", "Another academic year has this name.");
    public static readonly Error YearArchived = Error.Conflict("education.academic_years.archived", "An archived year cannot be changed.");
    public static readonly Error YearTermsOutside = Error.Conflict("education.academic_years.terms_outside", "Some terms would fall outside the new dates.");
    public static readonly Error YearTransition = Error.Conflict("education.academic_years.status_invalid", "The year cannot move to that status.");
    public static readonly Error YearCurrentInBranches = Error.Conflict("education.academic_years.current_in_branches", "Branches still have this year as their current year.");

    public static readonly Error TermNotFound = Error.NotFound("education.terms.not_found", "The term was not found.");
    public static readonly Error TermOverlap = Error.Conflict("education.terms.overlap", "Regular terms of the same calendar must not overlap.");
    public static readonly Error TermSequenceTaken = Error.Conflict("education.terms.sequence_taken", "Another term of this calendar has this number.");
    public static readonly Error TermNameTaken = Error.Conflict("education.terms.name_taken", "Another term of this calendar has this name.");
    public static readonly Error BranchTermsNotAllowed = Error.Conflict("education.terms.branch_terms_not_allowed", "Branch terms are turned off for this company.");

    public static readonly Error CalendarCurrentExists = Error.Conflict("education.calendar.current_exists", "The branch already has a current academic year.");
    public static readonly Error CalendarYearNotActive = Error.Conflict("education.calendar.year_not_active", "Only an active company year can be started.");
    public static readonly Error CalendarYearClosed = Error.Conflict("education.calendar.year_closed", "The branch has closed this academic year.");
    public static readonly Error CalendarNotCurrent = Error.Conflict("education.calendar.not_current", "This is not the branch's current year.");
    public static readonly Error CalendarNotClosed = Error.Conflict("education.calendar.not_closed", "This branch year is not closed.");

    public static readonly Error GradeSubjectTermInvalid = Error.BadRequest("education.grade_subjects.term_invalid", "Choose a regular company term of a year that is not archived.");
    public static readonly Error TermInUse = Error.Conflict("education.terms.in_use", "Grade subjects or teaching assignments start or end in this term.");
    public static readonly Error GradeSubjectInvalid = Error.BadRequest("education.grade_subjects.invalid", "The grade, subject or program does not exist or is inactive.");

    public static readonly Error OfferingDefinitionInvalid = Error.BadRequest("education.offerings.definition_invalid", "The definition does not exist or is not of that kind.");
    public static readonly Error OfferingDefinitionInactive = Error.BadRequest("education.offerings.definition_inactive", "Only active definitions can be selected.");

    public static readonly Error FacilityNotFound = Error.NotFound("education.facilities.not_found", "The facility was not found.");
    public static readonly Error FacilityCodeTaken = Error.Conflict("education.facilities.code_taken", "Another facility of this branch uses this code.");
    public static readonly Error FacilityNameTaken = Error.Conflict("education.facilities.name_taken", "Another facility of this branch has this name.");

    public static readonly Error GroupNotFound = Error.NotFound("education.groups.not_found", "The group was not found.");
    public static readonly Error GroupCodeTaken = Error.Conflict("education.groups.code_taken", "Another group of this branch year uses this code.");
    public static readonly Error GroupNameTaken = Error.Conflict("education.groups.name_taken", "Another group of this branch year has this name.");
    public static readonly Error GroupNotOffered = Error.BadRequest("education.groups.not_offered", "The branch does not offer this program, stage or grade.");
    public static readonly Error GroupFacilityInvalid = Error.BadRequest("education.groups.facility_invalid", "Choose an active facility of the same branch.");
    public static readonly Error GroupYearClosed = Error.Conflict("education.groups.year_closed", "The branch year is closed.");

    public static readonly Error TeacherNotFound = Error.NotFound("education.teachers.not_found", "The teacher was not found in this branch.");
    public static readonly Error AlreadyTeacher = Error.Conflict("education.teachers.already_teacher", "This user is already a teacher in this branch.");
    public static readonly Error RoleNotTeaching = Error.Conflict("education.teachers.role_not_teaching", "The chosen role does not make its holders teachers.");
    public static readonly Error SpecializationRequired = Error.BadRequest("education.teachers.specialization_required", "Choose at least one subject and one grade.");
    public static readonly Error SubjectInvalid = Error.Conflict("education.teachers.subject_invalid", "A chosen subject does not exist or is inactive.");
    public static readonly Error GradeInvalid = Error.Conflict("education.teachers.grade_invalid", "A chosen grade does not exist or is inactive.");
    public static readonly Error ProfessionalSpecializationInvalid = Error.Conflict("education.teachers.specialization_invalid", "A chosen professional specialization does not exist or is inactive.");
    public static readonly Error PrimarySubjectInvalid = Error.BadRequest("education.teachers.primary_subject_invalid", "The main subject must be one of the teacher's subjects.");
    public static readonly Error SpecializationInUse = Error.Conflict("education.teachers.specialization_in_use", "Running teaching assignments use a subject or grade you removed.");

    // Teaching assignments (teachers plan T3).
    public static readonly Error AssignmentNotFound = Error.NotFound("education.teaching.not_found", "The teaching assignment was not found in this branch.");
    public static readonly Error NotTeacher = Error.Conflict("education.teaching.not_teacher", "The user is not a teacher in this branch.");
    public static readonly Error AssignmentInvalid = Error.BadRequest("education.teaching.invalid", "Kind must be Subject or ClassTeacher and role Lead or CoTeacher; a subject assignment needs a grade subject, a class teacher a group.");
    public static readonly Error AssignmentYearClosed = Error.Conflict("education.teaching.year_closed", "The branch year is closed.");
    public static readonly Error AssignmentTermInvalid = Error.BadRequest("education.teaching.term_invalid", "The terms must be regular company terms of the year, the end after the start.");
    public static readonly Error AssignmentGradeSubjectInvalid = Error.BadRequest("education.teaching.grade_subject_invalid", "The grade subject was not found.");
    public static readonly Error AssignmentNotInTerm = Error.Conflict("education.teaching.not_in_term", "The grade subject does not apply in every term of the assignment.");
    public static readonly Error AssignmentNotOffered = Error.Conflict("education.teaching.not_offered", "The branch does not offer this grade subject in the year.");
    public static readonly Error AssignmentGroupInvalid = Error.BadRequest("education.teaching.group_invalid", "The group is not an active group of the branch in that year.");
    public static readonly Error AssignmentGroupGradeMismatch = Error.Conflict("education.teaching.group_grade_mismatch", "The group's grade is not the grade subject's grade.");
    public static readonly Error OutsideSpecialization = Error.Conflict("education.teaching.outside_specialization", "The subject or grade is outside the teacher's specialization.");
    public static readonly Error LeadTaken = Error.Conflict("education.teaching.lead_taken", "Another lead teacher has this slot in an overlapping term.");
    public static readonly Error AssignmentStarted = Error.Conflict("education.teaching.started", "The assignment covered a term that has started: end it instead of removing it.");
}
