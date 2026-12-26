using SharedKernel;

namespace Iep.Domain;

internal static class IepErrors
{
    public static readonly Error StudentNotFound = Error.NotFound("iep.students.not_found", "The student was not found.");
    public static readonly Error IepNotFound = Error.NotFound("iep.ieps.not_found", "The IEP was not found.");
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
