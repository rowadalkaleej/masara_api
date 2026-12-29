using SharedKernel;

namespace Catalog.Domain;

internal static class CatalogErrors
{
    public static readonly Error ServiceDefinitionInvalid = Error.BadRequest("catalog.branch_services.definition_invalid", "The definition does not exist or is not of that kind.");
    public static readonly Error ServiceDefinitionInactive = Error.BadRequest("catalog.branch_services.definition_inactive", "Only active definitions can be selected.");

    public static readonly Error SkillCategoryInUse = Error.Conflict("catalog.skill_categories.in_use", "Skills of this category are used elsewhere; it cannot move to another domain.");
    public static readonly Error SkillItemNotFound = Error.NotFound("catalog.skill_items.not_found", "The skill item was not found.");
    public static readonly Error RatingMeaningsFixed = Error.Conflict("catalog.rating_meanings.fixed", "The parts of the 0 to 10 scale are fixed. Only their texts can be edited.");

    public static readonly Error StandardSetEntryNotFound = Error.NotFound("catalog.standard_set.entry_not_found", "The catalog entry was not found.");
    public static readonly Error StandardSetKindNotAllowed = Error.BadRequest("catalog.standard_set.kind_not_allowed", "Entries of this kind cannot be in the standard set.");
    public static readonly Error KindNotOffered = Error.NotFound("catalog.offer.kind_not_offered", "Entries of this kind are not part of the offer.");

    public static readonly Error MedicalLinkEntryNotFound = Error.NotFound("catalog.medical_links.entry_not_found", "The catalog entry was not found.");
    public static readonly Error MedicalLinkKindNotAllowed = Error.BadRequest("catalog.medical_links.kind_not_allowed", "A category or diagnosis is not linked to entries of this kind.");
    public static readonly Error MedicalLinkInherited = Error.Conflict("catalog.medical_links.inherited", "This link is inherited from the category. Remove it there.");
    public static readonly Error MedicalLinkEntryInactive = Error.BadRequest("catalog.medical_links.entry_inactive", "The catalog entry is inactive.");
    public static readonly Error SessionFormLinked = Error.Conflict("catalog.medical_links.session_form_linked", "The form is linked to another category or diagnosis. Remove that link first.");

    public static readonly Error AgeRangeNotFound = Error.NotFound("catalog.age_ranges.not_found", "The Age range was not found.");
    public static readonly Error AgeRangesOverlap = Error.Conflict("catalog.age_ranges.overlap", "Two Age ranges cannot overlap.");
    public static readonly Error TemplateNotLinked = Error.Conflict("catalog.age_ranges.template_not_linked", "Choose an active IEP template that is linked to this Age range.");
    public static readonly Error StandardTemplateAlwaysActive = Error.Conflict("catalog.iep_templates.standard_always_active", "The standard template is always active: every IEP falls back on it.");

    public static readonly Error StandardTemplateNotDeleted = Error.Conflict("catalog.iep_templates.standard_not_deleted", "The standard template cannot be deleted: every IEP falls back on it.");
    public static readonly Error SharedDefaultFormNotDeleted = Error.Conflict("catalog.session_forms.shared_default_not_deleted", "The shared default form cannot be deleted. Deactivate it instead.");
    public static readonly Error SessionFormUnchanged = Error.Conflict("catalog.session_forms.nothing_to_publish", "The form has no changes that are not published.");
    public static readonly Error SessionFormNeverPublished = Error.Conflict("catalog.session_forms.never_published", "The form was never published, so there is nothing to go back to.");
    public static readonly Error SessionFormVersionNotFound = Error.NotFound("catalog.session_forms.version_not_found", "The form has no version with this number.");
    public static readonly Error SessionFormVersionNotLatest = Error.Conflict("catalog.session_forms.not_latest_version", "Only the latest version can be applied to the running IEPs.");
    public static readonly Error SessionFormVersionApplied = Error.Conflict("catalog.session_forms.already_applied", "This version reaches the running IEPs already.");

    public static readonly Error ChecklistNotFound = Error.NotFound("catalog.checklists.not_found", "The checklist was not found.");
    public static readonly Error ChecklistVersionNotFound = Error.NotFound("catalog.checklists.version_not_found", "The checklist has no version with this number.");
    public static readonly Error ChecklistFileHasErrors = Error.BadRequest("catalog.checklists.file_has_errors", "The file has errors, so nothing was saved.");

    public static readonly Error OwnTextNotFound = Error.NotFound("catalog.own_text.not_found", "The own text was not found.");
    public static readonly Error OwnTextAlreadyDecided = Error.Conflict("catalog.own_text.already_decided", "This own text was decided already.");

    /// <summary>As the definition engine says it, for a route of the module's own.</summary>
    /// <param name="errorPrefix">Of the definition type.</param>
    public static Error DefinitionNotFound(string errorPrefix) => Error.NotFound($"{errorPrefix}.not_found", "The definition was not found.");
}
