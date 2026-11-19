using BuildingBlocks.Messaging;

namespace Identity.Contracts.Me;

/// <summary>The signed-in user's own profile.</summary>
public sealed record GetMeQuery : IQuery<MeResponse>;

public sealed record MeResponse(
    Guid Id,
    string FullName,
    string Email,
    string? PhoneNumber,
    string? PreferredLanguage,
    bool HasProfileImage,
    bool MustChangePassword);
