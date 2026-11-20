using System.Text.Json;

namespace Configuration.Contracts.Settings;

/// <summary>
/// A rule between settings (BR-CFG-007), checked on every change over the effective values the change would
/// produce, at the edited scope and every scope below it that has its own values. <paramref name="Holds"/>
/// receives the effective value of each of <paramref name="Keys"/>.
/// </summary>
public sealed record SettingRule(string Code, IReadOnlyList<string> Keys, Func<IReadOnlyDictionary<string, JsonElement>, bool> Holds);
