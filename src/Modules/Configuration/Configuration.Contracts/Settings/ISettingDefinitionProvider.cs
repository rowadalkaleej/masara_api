namespace Configuration.Contracts.Settings;

/// <summary>Implemented by every module that has settings; registered as a singleton.</summary>
public interface ISettingDefinitionProvider
{
    IEnumerable<SettingDefinitionSpec> GetDefinitions();
}
