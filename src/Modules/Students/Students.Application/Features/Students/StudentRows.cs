using Microsoft.EntityFrameworkCore;
using Students.Infrastructure.Persistence;

namespace Students.Application.Features.Students;

internal static class StudentRows
{
    /// <summary>
    /// Holds the row of the student to the end of the transaction. Whoever enrols the student or changes their status writes it, and whoever erases them, decides a request, or
    /// places or lifts a hold takes this. So each of them waits for the one before. Everything that is decided on is read after it.
    /// <para>So does whoever saves marks or a year result of the student, or moves them to another group: they hold the row by <see cref="Enrolments.EnrolmentReads.KeepStudentsOfAsync"/>.</para>
    /// <para>Not the lock of <see cref="Enrolments.EnrolmentReads.LockEnrolmentsOfAsync"/>, which is no lock of a row: neither waits for the other.</para>
    /// </summary>
    public static Task LockStudentRowAsync(this StudentsDbContext db, Guid studentId, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"SELECT 1 FROM students.students WHERE \"Id\" = {studentId} FOR UPDATE", ct);

    /// <summary>
    /// Holds the status of the student, and whether a suspension stands, to the end of the transaction: for whoever suspends or lifts, sets the status, enrols, withdraws
    /// or transfers the student, or adds, changes or removes a guardian. It waits for <see cref="LockStudentRowAsync"/> and the other way round. Unlike that one it lets rows be added that name the
    /// student. After the locks of the year and of the enrolments, and before those of the guardians.
    /// </summary>
    public static Task LockStudentStatusAsync(this StudentsDbContext db, Guid studentId, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"SELECT 1 FROM students.students WHERE \"Id\" = {studentId} FOR NO KEY UPDATE", ct);

    /// <summary>For what no row says afterwards: something was taken off the file, or the rest was erased. An earlier moment changes nothing.</summary>
    public static Task KeepFileChangeAsync(this StudentsDbContext db, Guid studentId, DateTimeOffset at, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"""
            INSERT INTO students.file_changes ("StudentId", "ChangedAt") VALUES ({studentId}, {at})
            ON CONFLICT ("StudentId") DO UPDATE SET "ChangedAt" = greatest(file_changes."ChangedAt", excluded."ChangedAt")
            """, ct);
}
