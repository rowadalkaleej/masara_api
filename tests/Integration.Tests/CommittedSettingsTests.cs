using System.Text.RegularExpressions;
using Api;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace Integration.Tests;

/// <summary>
/// The secrets in the repository are those of a developer's own computer, in <c>appsettings.Development.json</c> only, and the
/// API does not start with any of them elsewhere (architecture rule 15). Needs no database.
/// </summary>
[Trait("Category", "Lists")]
public sealed partial class CommittedSettingsTests
{
    private const string Connection = "ConnectionStrings:DefaultConnection";

    [Fact]
    public void TheCommonSettings_HoldNoSecret() => Assert.Empty(SecretsIn(Committed("appsettings.json")));

    [Fact]
    public void TheDevelopmentSettings_HoldOnlyTheKnownOnes() =>
        Assert.Equal([Connection, "JwtSettings:Key", "MASARA_SEED_ADMIN_PASSWORD"], SecretsIn(Committed("appsettings.Development.json")));

    [Fact]
    public void ASecret_IsFound()
    {
        Dictionary<string, string?> values = new()
        {
            ["Email:Smtp:Password"] = "x", ["Files:S3:SecretKey"] = "x", ["A:Key"] = "", ["Connection"] = "Host=x;Password=x", ["Other"] = "Host=x;Password=",
        };

        Assert.Equal(["Connection", "Email:Smtp:Password", "Files:S3:SecretKey"], SecretsIn(Configuration(values)));
    }

    [Fact]
    public void ThePlaceholderConnection_IsTheOneTheHostRefuses()
    {
        Assert.Equal(DI.CommittedDefaultConnection, Committed("appsettings.json")[Connection]);
        Assert.NotNull(DI.ConnectionStringProblem(DI.CommittedDefaultConnection));
    }

    [Theory]
    [InlineData("JwtSettings:Key", "JwtSettings:Key")]
    [InlineData("MASARA_SEED_ADMIN_PASSWORD", "MASARA_SEED_ADMIN_PASSWORD")]
    [InlineData(Connection, "ConnectionStrings:DefaultConnection")]
    public void OutsideDevelopment_ACommittedValue_StopsTheStart(string key, string named)
    {
        IConfiguration development = Committed("appsettings.Development.json");
        Dictionary<string, string?> values = Replaced();
        values[key] = key == Connection ? Committed("appsettings.json")[Connection] : development[key];

        InvalidOperationException refused = Assert.Throws<InvalidOperationException>(() => Start(values));

        Assert.Contains(named, refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void OutsideDevelopment_WithEveryValueReplaced_ItStarts() => Assert.Null(Record.Exception(() => Start(Replaced())));

    private static Dictionary<string, string?> Replaced() => new()
    {
        ["JwtSettings:Key"] = new string('k', 48),
        ["MASARA_SEED_ADMIN_PASSWORD"] = "Another@1",
        [Connection] = "Host=db;Database=masara;Username=api;Password=x",
    };

    private static void Start(Dictionary<string, string?> values) =>
        new ServiceCollection().AddApi(
            new ConfigurationBuilder().AddJsonFile(PathOf("appsettings.json")).AddInMemoryCollection(values).Build(), new Production());

    private static string[] SecretsIn(IConfiguration settings) =>
        [.. settings.AsEnumerable().Where(s => !string.IsNullOrEmpty(s.Value) && (SecretName().IsMatch(s.Key) || PasswordInValue().IsMatch(s.Value)))
            .Select(s => s.Key).Order(StringComparer.Ordinal)];

    private static IConfiguration Committed(string file) => new ConfigurationBuilder().AddJsonFile(PathOf(file)).Build();

    private static IConfiguration Configuration(Dictionary<string, string?> values) => new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    /// <summary>The file in the repository, not the copy beside the tests.</summary>
    private static string PathOf(string file)
    {
        DirectoryInfo? folder = new(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "Masara.slnx")))
        {
            folder = folder.Parent;
        }

        return Path.Combine(folder!.FullName, "src", "Api", file);
    }

    [GeneratedRegex("(Key|Password|Secret|Token)$", RegexOptions.IgnoreCase)]
    private static partial Regex SecretName();

    [GeneratedRegex(@"(^|;)\s*(Password|Pwd)\s*=\s*[^;\s]", RegexOptions.IgnoreCase)]
    private static partial Regex PasswordInValue();

    private sealed class Production : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;

        public string ApplicationName { get; set; } = "Api";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
