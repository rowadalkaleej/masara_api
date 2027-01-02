using System.Text.RegularExpressions;
using Notifications.Domain;
using Notifications.Infrastructure.Seeding;

namespace Notifications.Application.Tests;

/// <summary>A name in a notification inside the app stands between U+2068 and U+2069, so that the web app can say in which language it is. What is sent
/// elsewhere has no such mark.</summary>
public sealed partial class NameMarkTests
{
    private const char Open = '\u2068';
    private const char Close = '\u2069';

    public static IEnumerable<object[]> EveryTemplate() =>
        TemplateSeeder.DefaultTemplates().Select(t => new object[] { t.Key, t.Channel.ToString() });

    [Theory]
    [MemberData(nameof(EveryTemplate))]
    public void EveryTemplate_MarksItsNamesInTheApp_AndNothingElse(string key, string channel)
    {
        Template template = TemplateSeeder.DefaultTemplates().Single(t => t.Key == key && t.Channel.ToString() == channel);
        foreach ((string text, bool arabic) in new[] { (template.TitleAr, true), (template.TitleEn, false), (template.BodyAr, true), (template.BodyEn, false) })
        {
            string[] placeholders = [.. Placeholder().Matches(text).Select(m => m.Groups[1].Value)];
            Assert.All(placeholders, p => Assert.True(
                TemplatePlaceholders.Names.Contains(p) ^ TemplatePlaceholders.Plain.Contains(p),
                $"{{{p}}} of {key} belongs in TemplatePlaceholders.Names when it stands for a name, else in TemplatePlaceholders.Plain."));
            var data = placeholders.Distinct().ToDictionary(p => p, p => $"<{p}>");

            string expected = Placeholder().Replace(text, m => TemplatePlaceholders.Names.Contains(m.Groups[1].Value)
                ? $"{Open}<{m.Groups[1].Value}>{Close}" : $"<{m.Groups[1].Value}>");
            Assert.Equal(expected, TemplateText.RenderInApp(text, data, arabic));

            Assert.DoesNotContain(TemplateText.Render(text, data, arabic), c => c is Open or Close);
        }
    }

    [Fact]
    public void AName_IsMarkedInEachLanguage_ByItself()
    {
        Dictionary<string, string> data = new() { ["studentAr"] = "طالب", ["studentEn"] = "Student One", ["by"] = "منى", ["date"] = "2027-01-03" };

        Assert.Equal("\u2068طالب\u2069، \u2068منى\u2069، 2027-01-03", TemplateText.RenderInApp("{student}، {by}، {date}", data, true));
        Assert.Equal("\u2068Student One\u2069, \u2068منى\u2069, 2027-01-03", TemplateText.RenderInApp("{student}, {by}, {date}", data, false));
    }

    [Fact]
    public void TheNameOfADayOff_ThatComesAsAPair_IsMarkedInTheLanguageOfTheText()
    {
        Template template = TemplateSeeder.DefaultTemplates().Single(t => t.Key == "iep.day_off_sessions" && t.Channel == Channel.InApp);
        Dictionary<string, string> data = new() { ["nameAr"] = "يوم المعلم", ["nameEn"] = "Teacher Day", ["from"] = "2027-01-03", ["to"] = "2027-01-04", ["count"] = "2" };

        string arabic = TemplateText.RenderInApp(template.BodyAr, data, true);
        string english = TemplateText.RenderInApp(template.BodyEn, data, false);

        Assert.Contains("\u2068يوم المعلم\u2069", arabic, StringComparison.Ordinal);
        Assert.Contains("\u2068Teacher Day\u2069", english, StringComparison.Ordinal);
        Assert.All([arabic, english], text => Assert.Equal((1, 1), (text.Count(c => c == Open), text.Count(c => c == Close))));
        Assert.Contains("Teacher Day", TemplateText.Render(template.BodyEn, data, false), StringComparison.Ordinal);
        Assert.DoesNotContain(TemplateText.Render(template.BodyEn, data, false), c => c is Open or Close);
    }

    [Fact]
    public void AnEmptyName_HasNoMark_AndOneThatHoldsMarksGetsItsOwnOnly()
    {
        Dictionary<string, string> data = new() { ["grade"] = string.Empty, ["student"] = "A\u2069B\u2067C" };

        Assert.Equal(" \u2068ABC\u2069 {group}", TemplateText.RenderInApp("{grade} {student} {group}", data, false));
    }

    [Theory]
    [InlineData(150)]
    [InlineData(190)]
    [InlineData(195)]
    [InlineData(196)]
    [InlineData(197)]
    [InlineData(198)]
    [InlineData(199)]
    [InlineData(200)]
    public void ATextThatIsCut_KeepsItsLimit_AndClosesEachMark(int before)
    {
        string title = new string('x', before) + Open + "Student One" + Close + new string('y', 100);

        string cut = Create(title).TitleEn;

        Assert.InRange(cut.Length, Notification.TitleMaxLength - 2, Notification.TitleMaxLength);
        Assert.Equal(cut.Count(c => c == Open), cut.Count(c => c == Close));
        Assert.DoesNotContain($"{Open}{Close}", cut, StringComparison.Ordinal);
        Assert.StartsWith(cut.Replace($"{Close}", string.Empty, StringComparison.Ordinal), title.Replace($"{Close}", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void ATextThatFits_StaysAsItIs()
    {
        string title = new string('x', Notification.TitleMaxLength - 5) + Open + "ABC" + Close;

        Assert.Equal(title, Create(title).TitleEn);
    }

    private static Notification Create(string title) =>
        Notification.Create(Guid.NewGuid(), "key", title, title, title, title, null, null, null, false, DateTimeOffset.UnixEpoch);

    [GeneratedRegex("{([a-zA-Z]+)}")]
    private static partial Regex Placeholder();
}
