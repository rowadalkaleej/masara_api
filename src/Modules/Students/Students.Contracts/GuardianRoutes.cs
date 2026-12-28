namespace Students.Contracts;

/// <summary>How to know a route that only guardians use. The host refuses these while the Guardian portal is closed, also to a guardian who
/// is staff too.</summary>
public static class GuardianRoutes
{
    private const string Segment = "my-children";

    /// <param name="pattern">The address of the route, such as <c>/api/v1/students/my-children/{id:guid}</c>.</param>
    /// <param name="permissions">Those it needs.</param>
    public static bool Includes(string? pattern, IEnumerable<string> permissions) =>
        pattern?.Split('/').Contains(Segment, StringComparer.OrdinalIgnoreCase) == true || permissions.Contains(StudentsPermissions.MyChildrenView);
}
