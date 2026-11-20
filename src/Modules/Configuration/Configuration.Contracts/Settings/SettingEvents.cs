using BuildingBlocks.Events;

namespace Configuration.Contracts.Settings;

/// <summary>A stored value was set or removed. For modules that keep state derived from a setting; readers of
/// <see cref="ISettingsReader"/> need not listen (the cache is cleared by the writer).</summary>
public sealed record SettingChanged(
    Guid EventId, DateTimeOffset OccurredAtUtc, string Key, SettingLevel ScopeLevel, Guid? ScopeId) : IIntegrationEvent;
