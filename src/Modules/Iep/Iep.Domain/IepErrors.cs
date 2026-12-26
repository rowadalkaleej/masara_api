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
