namespace Configuration.Contracts.Settings;

/// <summary>Where an effective value is resolved: Global (the whole organization) or one branch.</summary>
public sealed record SettingScope(Guid? BranchId)
{
    public static readonly SettingScope Global = new((Guid?)null);

    public static SettingScope ForBranch(Guid branchId) => new(branchId);
}
