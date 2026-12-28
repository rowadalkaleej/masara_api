using System.Text.RegularExpressions;

namespace Architecture.Tests;

/// <summary>
/// Whoever tells guardians something says so (<c>asGuardians: true</c>): without it they get SMS and email while the Guardian portal is closed,
/// and someone who is staff too sees it. Nothing else can know it, because one person can be told as either. So this reads the source: a
/// call whose own arguments speak of guardians has to say it. It does not see a list of guardians that comes under another name.
/// </summary>
public sealed partial class NotificationSenderTests
{
    [Fact]
    public void WhoeverTellsGuardians_SaysSo()
    {
        string root = Path.Combine(RootOfRepository(), "src", "Modules");
        var calls = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Select(f => (File: Path.GetFileName(f), Text: File.ReadAllText(f)))
            .Where(f => f.Text.Contains("INotificationSender", StringComparison.Ordinal))
            .SelectMany(f => CallsIn(f.Text).Select(c => (f.File, Call: c))).ToList();

        Assert.True(calls.Count > 5, "The calls of INotificationSender were not found.");
        Assert.Contains(calls, c => SaysSo(c.Call));
        string[] silent = [.. calls.Where(c => IsAboutGuardians(c.Call) && !SaysSo(c.Call)).Select(c => $"{c.File}: {c.Call}")];
        Assert.True(silent.Length == 0, "These tell guardians without asGuardians: true:" + Environment.NewLine + string.Join(Environment.NewLine, silent));
    }

    [Fact]
    public void ASilentCall_IsFound()
    {
        const string source = """
            await sender.SendAsync([.. await students.GetGuardiansSeeingAsync(id, ct)], key, data, id, Link(id), ct: ct);
            await sender.SendInAppAsync(users, key, data, id, $"/my-children/{id}", asGuardians: true, ct: ct);
            await sender.SendAsync(supervisors, key, data, id, "/conversations/inbox", ct: ct);
            """;

        string[] calls = [.. CallsIn(source)];

        Assert.Equal(3, calls.Length);
        Assert.Equal([true, true, false], calls.Select(IsAboutGuardians));
        Assert.Equal([false, true, false], calls.Select(SaysSo));
    }

    private static bool IsAboutGuardians(string call) => GuardianPattern().IsMatch(call.Replace("asGuardians", string.Empty, StringComparison.Ordinal));

    private static bool SaysSo(string call) => call.Contains("asGuardians", StringComparison.Ordinal);

    /// <summary>The arguments of each call, up to the bracket that ends it.</summary>
    private static IEnumerable<string> CallsIn(string source)
    {
        foreach (Match call in CallPattern().Matches(source))
        {
            int open = call.Index + call.Length - 1;
            int depth = 0;
            for (int i = open; i < source.Length; i++)
            {
                depth += source[i] switch { '(' => 1, ')' => -1, _ => 0 };
                if (depth == 0)
                {
                    yield return source[open..(i + 1)];
                    break;
                }
            }
        }
    }

    private static string RootOfRepository()
    {
        DirectoryInfo? folder = new(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "Masara.slnx")))
        {
            folder = folder.Parent;
        }

        return folder?.FullName ?? throw new InvalidOperationException("Masara.slnx was not found above the tests.");
    }

    [GeneratedRegex(@"\bsender\.(SendAsync|SendInAppAsync|SendInAppUnlessUnreadAsync)\(")]
    private static partial Regex CallPattern();

    [GeneratedRegex("guardian|parent|my-children|ReportLinkTo", RegexOptions.IgnoreCase)]
    private static partial Regex GuardianPattern();
}
