using SharedKernel;

namespace Iep.Domain;

internal static class IepErrors
{
    public static readonly Error StudentNotFound = Error.NotFound("iep.students.not_found", "The student was not found.");
    public static readonly Error IepNotFound = Error.NotFound("iep.ieps.not_found", "The IEP was not found.");
    public static readonly Error IepSupervisorOnly = Error.Forbidden("iep.ieps.supervisor_only", "Only a Supervisor changes an IEP.");
    public static readonly Error IepNotOpen = Error.Conflict("iep.ieps.not_open", "The IEP is no longer open, so nothing in it changes.");
    public static readonly Error StartOnDraftOnly = Error.Conflict("iep.ieps.not_draft", "Only a Draft IEP is set up.");

    /// <summary>The page explains it by "Prepare next IEP", which makes a copy that is a Draft.</summary>
    public static readonly Error TemplateOnDraftOnly = Error.Conflict("iep.ieps.template_draft_only", "Only a Draft IEP gets another template.");
    public static readonly Error AgeRangeNotOffered = Error.BadRequest("iep.ieps.age_range_not_offered", "This is not an active age range.");
    public static readonly Error TemplateNotOffered = Error.BadRequest("iep.ieps.template_not_offered", "This is not an active IEP template.");
    public static readonly Error PresentLevelNotFound = Error.NotFound("iep.present_levels.not_found", "The IEP has no such present level.");
    public static readonly Error ServiceNotFound = Error.NotFound("iep.services.not_found", "The IEP has no such service.");
    public static readonly Error ServiceNotOffered = Error.BadRequest("iep.services.not_offered", "This service is not offered to the student.");
    public static readonly Error ServiceModeNotOffered =
        Error.BadRequest("iep.services.mode_not_offered", "The catalog does not offer this service in this way, individual or group.");
    public static readonly Error ServiceEntryOnDraftOnly =
        Error.Conflict("iep.services.entry_draft_only", "On an Active IEP a service stays the same entry. End it and add the right one.");
    public static readonly Error ServiceEnded = Error.Conflict("iep.services.ended", "The service has ended, so it gets no other provider.");
    public static readonly Error ProviderNotOnCareTeam =
        Error.BadRequest("iep.services.provider_not_on_care_team", "The provider is not a care team member who works in the student's branch.");
    public static readonly Error ObjectiveNotOnIep = Error.BadRequest("iep.services.objective_not_on_iep", "The IEP has no such objective.");
    public static readonly Error TakerNotOnCareTeam =
        Error.BadRequest("iep.services.taker_not_on_care_team", "Who takes over an objective is not a care team member who works in the student's branch.");
    public static readonly Error ResponsibleNotStaff =
        Error.BadRequest("iep.services.responsible_not_staff", "The responsible person is not on the staff of the student's branch.");
    public static readonly Error SuggestCareTeamOnly =
        Error.Forbidden("iep.suggestions.care_team_only", "Only a care team member or a Supervisor suggests something for an IEP.");
    public static readonly Error SuggestionNotFound = Error.NotFound("iep.suggestions.not_found", "The IEP has no such suggestion.");
    public static readonly Error SuggestionDecided = Error.Conflict("iep.suggestions.decided", "The suggestion was already approved or rejected.");
    public static readonly Error RoomNotFound = Error.NotFound("iep.rooms.not_found", "The room was not found in this branch.");
    public static readonly Error RoomNameTaken = Error.Conflict("iep.rooms.name_taken", "Another active room of this branch has this name.");
    public static readonly Error AbsenceOverlap = Error.Conflict("iep.absences.overlap", "The person is already marked absent on one or more of these days.");
    public static readonly Error AbsenceNotFound = Error.NotFound("iep.absences.not_found", "The absence was not found in this branch.");
    public static readonly Error NotTeacher = Error.BadRequest("iep.absences.not_teacher", "The user is neither a teacher nor a specialist in this branch.");

    /// <summary>Names the Room that holds the name, so it can be activated instead of adding another.</summary>
    public static Error RoomNameTakenInactive(Guid roomId, string roomName) =>
        Error.Conflict("iep.rooms.name_taken_inactive", "A deactivated room of this branch has this name.")
            .WithExtension("roomId", roomId).WithExtension("roomName", roomName);
}
