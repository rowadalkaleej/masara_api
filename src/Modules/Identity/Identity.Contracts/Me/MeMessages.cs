using BuildingBlocks.Messaging;

namespace Identity.Contracts.Me;

/// <summary>The signed-in user's own profile.</summary>
public sealed record GetMeQuery : IQuery<MeResponse>;

/// <summary>Also what a sign-in and a refresh send: the form of "My profile" starts with it, and a save replaces all that it can change.</summary>
public sealed record MeResponse(
    Guid Id,
    string FullName,
    string Email,
    string? PhoneNumber,
    string? PreferredLanguage,
    bool HasProfileImage,
    bool MustChangePassword,
    string? FullNameEn);

/// <summary>The signed-in user edits their own name, phone and preferred language. The email is changed only
/// by an administrator.</summary>
public sealed record UpdateMeCommand(string FullName, string? PhoneNumber, string? PreferredLanguage, string? FullNameEn = null) : ICommand<MeResponse>;

/// <summary>Replace the profile image. The type is detected from the bytes (PNG, JPEG or WebP), never from the
/// file name; at most <see cref="MaxBytes"/>.</summary>
public sealed record SetMyImageCommand(byte[] Content) : ICommand<MeResponse>
{
    public const int MaxBytes = 2 * 1024 * 1024;

    private bool PrintMembers(System.Text.StringBuilder builder)
    {
        builder.Append("Content = ").Append(Content.Length).Append(" bytes");
        return true;
    }
}

public sealed record RemoveMyImageCommand : ICommand<MeResponse>;

/// <summary>The signed-in user's profile image, or not found.</summary>
public sealed record GetMyImageQuery : IQuery<ProfileImage>;

public sealed record ProfileImage(Stream Content, string ContentType);

/// <summary>The signed-in user's live sessions, the current one flagged.</summary>
public sealed record ListMySessionsQuery : IQuery<IReadOnlyList<Users.SessionItem>>;

/// <summary>End one of the caller's own sessions, for example on a lost device.</summary>
public sealed record RevokeMySessionCommand(Guid SessionId) : ICommand;

/// <summary>The signed-in user's contact details (students plan S7). The phone is the parents' sign-in name: it is
/// shown here and changed only with a code sent to the new phone.</summary>
public sealed record MyContact(
    string Email, bool EmailConfirmed, string? Phone, string? AlternatePhone, string? HomePhone, string? WorkPhone, Users.AddressFields Address);

[BuildingBlocks.Scope.RequiresPermission(IdentityPermissions.MyContactUpdate)]
public sealed record GetMyContactQuery : IQuery<MyContact>;

/// <summary>Changes the email (unconfirmed after the change), the extra phones and the address.</summary>
[BuildingBlocks.Scope.RequiresPermission(IdentityPermissions.MyContactUpdate)]
public sealed record UpdateMyContactCommand(string? Email, string? AlternatePhone, string? HomePhone, string? WorkPhone, Users.AddressFields? Address)
    : ICommand<MyContact>;

/// <summary>Sends a code to the new phone (students plan S7, S-AC-12): a phone change is confirmed with an SMS code.</summary>
[BuildingBlocks.Scope.RequiresPermission(IdentityPermissions.MyContactUpdate)]
public sealed record RequestPhoneChangeCodeCommand(string Phone) : ICommand;

/// <summary>Changes the signed-in user's phone with the code sent to it.</summary>
[BuildingBlocks.Scope.RequiresPermission(IdentityPermissions.MyContactUpdate)]
public sealed record ChangeMyPhoneCommand(string Phone, string Code) : ICommand<MyContact>, ICommitOnFailure;
