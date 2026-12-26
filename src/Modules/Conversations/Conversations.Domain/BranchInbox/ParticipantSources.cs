namespace Conversations.Domain.BranchInbox;

/// <summary>The participant sources of the conversations in a branch inbox.</summary>
internal static class ParticipantSources
{
    /// <summary>The guardians with access to the student.</summary>
    public const string Guardians = "guardians";

    /// <summary>The Supervisors of the student's branch, and the Head Supervisor.</summary>
    public const string Supervisors = "supervisors";

    /// <summary>The care team of the student. Each participant with this source is one member of it, whom a Supervisor
    /// added.</summary>
    public const string CareTeamMembers = "care_team_members";

    /// <summary>The Organization Administrators, who read the conversations of every branch.</summary>
    public const string OrganizationAdministrators = "organization_administrators";

    /// <summary>The Branch Managers and Academic Coordinators of the student's branch, who read its conversations.</summary>
    public const string BranchReaders = "branch_readers";
}
