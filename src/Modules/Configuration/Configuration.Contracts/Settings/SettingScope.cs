namespace Configuration.Contracts.Settings;

/// <summary>Where an effective value is resolved: Global, a company, or a branch of a company.</summary>
public sealed record SettingScope(Guid? CompanyId, Guid? BranchId)
{
    public static readonly SettingScope Global = new(null, null);

    public static SettingScope ForCompany(Guid companyId) => new(companyId, null);

    public static SettingScope ForBranch(Guid companyId, Guid branchId) => new(companyId, branchId);
}
