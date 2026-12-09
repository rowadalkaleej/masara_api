using SharedKernel;

namespace Students.Domain;

internal static class StudentsErrors
{
    public static readonly Error StudentNotFound = Error.NotFound("students.students.not_found", "The student was not found.");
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
    public static readonly Error AccessRequired = Error.Conflict("students.guardians.access_required", "At least one guardian of the student must have access.");
    public static readonly Error FamilyNotFound = Error.NotFound("students.families.not_found", "The family was not found.");
    public static readonly Error FamilyCardTaken = Error.Conflict("students.families.card_taken", "Another family has this family card number.");
    public static readonly Error FamilyHeadInvalid = Error.BadRequest("students.families.head_invalid", "The family head must be a guardian of one of its students.");
    public static readonly Error SiblingInvalid = Error.BadRequest("students.siblings.invalid", "Choose another student.");
    public static readonly Error AlreadySiblings = Error.Conflict("students.siblings.already", "The students are already brothers or sisters.");
    public static readonly Error SiblingNotFound = Error.NotFound("students.siblings.not_found", "The brother or sister link was not found.");
    public static readonly Error ImageTooLarge = Error.BadRequest("students.photo.too_large", "The photo is larger than 2 MB.");
    public static readonly Error ImageType = Error.BadRequest("students.photo.type", "The photo must be a PNG, JPEG or WebP image.");
    public static readonly Error ImageNotFound = Error.NotFound("students.photo.not_found", "The student has no photo.");
}
