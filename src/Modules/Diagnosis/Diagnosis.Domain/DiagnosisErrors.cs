using SharedKernel;

namespace Diagnosis.Domain;

/// <summary>Error codes of Diagnosis v2 step 1 (backend.md §5).</summary>
internal static class DiagnosisErrors
{
    public static readonly Error CategoryNotFound = Error.NotFound("diagnosis.categories.not_found", "The diagnosis category was not found.");
    public static readonly Error CategoryCodeTaken = Error.Conflict("diagnosis.categories.code_taken", "Another category has this code.");
    public static readonly Error CategoryNameTaken = Error.Conflict("diagnosis.categories.name_taken", "Another category under the same parent has this name.");
    public static readonly Error CategoryParentNotFound = Error.BadRequest("diagnosis.categories.parent_not_found", "The parent category was not found.");
    public static readonly Error CategoryTooDeep = Error.BadRequest("diagnosis.categories.too_deep", "Categories go at most three levels deep.");
    public static readonly Error CategoryMoveCycle = Error.BadRequest("diagnosis.categories.move_cycle", "A category cannot move under itself or one of its sub-categories.");
    public static readonly Error CategoryParentInactive = Error.BadRequest("diagnosis.categories.inactive_parent", "Choose an active parent category.");
    public static readonly Error CategoryOrderInvalid = Error.BadRequest("diagnosis.categories.order_invalid", "Send every sub-category of the parent once.");

    public static readonly Error CategoryInUse = Error.Conflict("diagnosis.categories.in_use",
        "The category has sub-categories, diagnoses or other records. Delete or move them first, then delete the category.");

    public static readonly Error DiagnosisNotFound = Error.NotFound("diagnosis.diagnoses.not_found", "The diagnosis was not found.");
    public static readonly Error DiagnosisCodeTaken = Error.Conflict("diagnosis.diagnoses.code_taken", "Another diagnosis has this code.");
    public static readonly Error DiagnosisNameTaken = Error.Conflict("diagnosis.diagnoses.name_taken", "Another diagnosis has this name.");
    public static readonly Error DiagnosisCategoryNotFound = Error.BadRequest("diagnosis.diagnoses.category_not_found", "The category was not found.");
    public static readonly Error DiagnosisCategoryInactive = Error.BadRequest("diagnosis.diagnoses.category_inactive", "Choose an active category.");
    public static readonly Error DiagnosisStatusMove = Error.Conflict("diagnosis.diagnoses.status_move", "The diagnosis cannot move to this status.");
    public static readonly Error DiagnosisOrderInvalid = Error.BadRequest("diagnosis.diagnoses.order_invalid", "Send every diagnosis of the category once.");

    public static readonly Error DiagnosisInUse = Error.Conflict("diagnosis.diagnoses.in_use",
        "The diagnosis is used by other records. Delete or change them first, then delete the diagnosis.");

    public static readonly Error ClassificationDuplicate = Error.Conflict("diagnosis.classifications.duplicate",
        "The same system and standard code appear twice.");

    public static readonly Error ClassificationNotFound = Error.BadRequest("diagnosis.classifications.not_found", "A classification sent back with an id does not belong to this diagnosis.");
}
