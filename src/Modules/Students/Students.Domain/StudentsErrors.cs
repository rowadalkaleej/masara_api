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
    public static readonly Error ImageTooLarge = Error.BadRequest("students.photo.too_large", "The photo is larger than 2 MB.");
    public static readonly Error ImageType = Error.BadRequest("students.photo.type", "The photo must be a PNG, JPEG or WebP image.");
    public static readonly Error ImageNotFound = Error.NotFound("students.photo.not_found", "The student has no photo.");
}
