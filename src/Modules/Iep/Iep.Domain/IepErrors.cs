using SharedKernel;

namespace Iep.Domain;

internal static class IepErrors
{
    public static readonly Error RoomNotFound = Error.NotFound("iep.rooms.not_found", "The room was not found in this branch.");
    public static readonly Error RoomNameTaken = Error.Conflict("iep.rooms.name_taken", "Another active room of this branch has this name.");
    public static readonly Error AbsenceNotFound = Error.NotFound("iep.absences.not_found", "The absence was not found in this branch.");
    public static readonly Error NotTeacher = Error.BadRequest("iep.absences.not_teacher", "The user is neither a teacher nor a specialist in this branch.");
}
