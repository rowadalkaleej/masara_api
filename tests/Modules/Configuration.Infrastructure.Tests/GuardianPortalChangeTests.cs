using Configuration.Domain;
using Configuration.Domain.Settings;

namespace Configuration.Infrastructure.Tests;

/// <summary>What saving the note alone does.</summary>
public sealed class GuardianPortalChangeTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;
    private static readonly GuardianPortalChange Closed = GuardianPortalChange.Close(null, null, "Back soon", null, Now);

    [Fact]
    public void WhileItIsOpen_ItIsRefused()
    {
        Assert.Equal(ConfigurationErrors.GuardianPortalNotClosed, GuardianPortalChange.ChangeNote(null, null, "Back soon", null, Now).Error);
        Assert.Equal(ConfigurationErrors.GuardianPortalNotClosed,
            GuardianPortalChange.ChangeNote(GuardianPortalChange.Open(null, Now), null, "Back soon", null, Now).Error);
    }

    [Fact]
    public void AnUnchangedNote_IsNoChange() =>
        Assert.Same(Closed, GuardianPortalChange.ChangeNote(Closed, " ", " Back soon ", Guid.NewGuid(), Now.AddDays(1)).Value);

    [Fact]
    public void AnotherNote_IsAChange_AndItStaysClosed()
    {
        GuardianPortalChange changed = GuardianPortalChange.ChangeNote(Closed, null, "Back on Sunday", null, Now).Value!;

        Assert.Equal((GuardianPortalChange.NoteChanged, "Back on Sunday", true), (changed.Change, changed.NoteEn, changed.IsClosed));
    }
}
