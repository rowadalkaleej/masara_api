namespace Organization.Contracts.Files;

/// <summary>The stored logo with a validator for conditional requests.</summary>
public sealed record LogoFile(Stream Content, string ContentType, string Version);

public static class LogoLimits
{
    public const int MaxBytes = 1024 * 1024;
}
