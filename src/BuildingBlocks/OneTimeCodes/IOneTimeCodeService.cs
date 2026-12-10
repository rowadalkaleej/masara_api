using SharedKernel;

namespace BuildingBlocks.OneTimeCodes;

public enum OneTimeCodePurpose
{
    SignIn = 1,
    PhoneChange = 2,
    StudentIdChange = 3,
}

/// <summary>
/// One-time SMS codes (students plan G3, G5), implemented by the Notifications module. It lives here so foundation
/// modules (Identity) can use it without depending on a later module. Codes are stored hashed and never returned by
/// the API; until an SMS provider is subscribed they are written to the console log (H1).
/// </summary>
public interface IOneTimeCodeService
{
    /// <summary>Sends a new code to <paramref name="phone"/> (any written form).</summary>
    Task<Result> SendAsync(string phone, OneTimeCodePurpose purpose, CancellationToken ct = default);

    /// <summary>Checks the latest code; a right code is used up, a wrong one counts as a try.</summary>
    Task<bool> VerifyAsync(string phone, OneTimeCodePurpose purpose, string code, CancellationToken ct = default);
}
