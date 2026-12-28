using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using BuildingBlocks;
using BuildingBlocks.Auditing;
using BuildingBlocks.Email;
using BuildingBlocks.Files;
using BuildingBlocks.Jobs;
using BuildingBlocks.Outbox;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Net.Http.Headers;

namespace Api;

public static class DI
{
    // The values committed in appsettings.Development.json; refused outside Development (review fix H2).
    private const string DevelopmentJwtKey = "wemATmUqnmKdchdntsLrxmO/yuGv6NmQit6c8GL3PQk=";
    private const string DevelopmentAdminPassword = "Admin@123";

    public static IServiceCollection AddApi(this IServiceCollection services, IConfiguration cfg, IHostEnvironment env)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, HttpCurrentUser>();

        // One clock for the whole host; handlers take TimeProvider so tests can move time (lockout, expiry).
        services.AddSingleton(TimeProvider.System);
        services.AddEmail(cfg);
        services.AddFileStorage(cfg);

        // Singleton to match AuditSaveChangesInterceptor, which consumes it (see AddModuleDbContext).
        // ORDER matters: Program.cs runs AddApi before the module loop, so this wins over the TryAdd'd
        // NullAuditContextAccessor every module registers. Reverse them and audit loses every actor.
        services.AddSingleton<IAuditContextAccessor, HttpAuditContextAccessor>();

        string? jwtKey = cfg["JwtSettings:Key"];
        if (string.IsNullOrWhiteSpace(jwtKey))
        {
            throw new InvalidOperationException(
                "JwtSettings:Key is not configured. Set it with "
                + "`dotnet user-secrets set \"JwtSettings:Key\" \"<a long random value>\" --project src/Api` "
                + "for local development, or via configured environment variables elsewhere. There is no "
                + "default — a committed signing key is a credential in the repository.");
        }

        // Review fix H2: the development key and administrator password are in the repository
        // (appsettings.Development.json), so anywhere else they must be replaced.
        if (!env.IsDevelopment())
        {
            if (jwtKey == DevelopmentJwtKey || Encoding.UTF8.GetByteCount(jwtKey) < 32)
            {
                throw new InvalidOperationException(
                    "JwtSettings:Key is the development key or shorter than 32 bytes. Set a long random value "
                    + "through an environment variable or a secret store for this environment.");
            }

            if (cfg["MASARA_SEED_ADMIN_PASSWORD"] == DevelopmentAdminPassword)
            {
                throw new InvalidOperationException(
                    "MASARA_SEED_ADMIN_PASSWORD is the development password. Set another one for this environment.");
            }
        }

        EnsureConnectionStringConfigured(cfg, env);

        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                // Claims keep their JWT names (sub, sid): no remapping to the long WS-* URIs.
                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    NameClaimType = JwtRegisteredClaimNames.Sub,
                    ValidateIssuer = true,
                    ValidIssuer = cfg["JwtSettings:Issuer"],
                    ValidateAudience = true,
                    ValidAudience = cfg["JwtSettings:Audience"],
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.Zero,

                    // Pinned: the token's header must not pick the algorithm it is verified with.
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                };
            });

        // Deny by default: an endpoint that declares no authorization at all requires an authenticated
        // user instead of being silently anonymous. Anonymous routes say .AllowAnonymous() explicitly.
        services.AddAuthorization(options =>
            options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
        // Permissions are resolved per request for the active branch (IScopeContext), never read from the token.
        services.AddSingleton<IAuthorizationHandler, ScopedPermissionAuthorizationHandler>();
        services.AddSingleton<IAuthorizationHandler, ScopedAnyPermissionAuthorizationHandler>();

        // Enums travel as camelCase strings ("branch", "loginFailed"), per the API conventions.
        services.ConfigureHttpJsonOptions(options =>
            options.SerializerOptions.Converters.Add(
                new System.Text.Json.Serialization.JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.CamelCase)));

        services.AddExceptionHandler<GlobalExceptionHandler>();
        // Adds traceId to every Problem Details body, including the ones built from Result failures.
        services.AddProblemDetails();

        services.AddOpenApi(options =>
            options.AddDocumentTransformer<BearerSecuritySchemeTransformer>()
        );

        services.AddCors(corsOptions =>
        {
            string[] allowedOrigins = cfg.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
            // Retry-After is exposed so a browser client can read it off a 429 and wait that long.
            // Credentials are allowed so the refresh cookie travels with auth/* calls from the web app's
            // origin (listed origins only; never a wildcard).
            corsOptions.AddPolicy(CorsPolicies.Default, policy =>
                policy.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod().AllowCredentials()
                    .WithExposedHeaders(HeaderNames.RetryAfter, HeaderNames.ETag));
        });

        // The real client IP behind a reverse proxy, for the IP-keyed rate limits. Only proxies named
        // in configuration are trusted. The framework trusts loopback by default; that is cleared, so a
        // proxy on the same host must be listed as 127.0.0.1. With nothing configured, nothing is forwarded
        // at all: ForwardedHeadersMiddleware skips the known-proxy check when both lists are EMPTY and then
        // trusts every sender, which would let any client pick its own rate-limit bucket. ForwardLimit 1:
        // only the entry the trusted proxy itself appended is used.
        string[] knownProxies = cfg.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [];
        string[] knownNetworks = cfg.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? [];
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.KnownProxies.Clear();
            options.KnownIPNetworks.Clear();
            foreach (string proxy in knownProxies)
            {
                options.KnownProxies.Add(IPAddress.Parse(proxy));
            }

            foreach (string network in knownNetworks)
            {
                options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
            }

            options.ForwardLimit = 1;
            options.ForwardedHeaders = options.KnownProxies.Count + options.KnownIPNetworks.Count == 0
                ? ForwardedHeaders.None
                : ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        });

        services.AddSingleton<PlatformGate>();
        services.AddHealthChecks().AddCheck<PlatformGateHealthCheck>("platform-gate");

        // Fixed-window policies, rejected at once (no queue), each configurable under
        // RateLimiting:<Name>:PermitLimit / :WindowSeconds so tests can raise or lower them.
        services.AddRateLimiter(options =>
        {
            Dictionary<string, int> windowSeconds = new(StringComparer.Ordinal);

            // Sign-in, per IP: several honest retries, far too few for guessing.
            AddFixedWindow(options, cfg, windowSeconds, RateLimitPolicies.AuthLogin, "AuthLogin", 10, ClientIp);

            // Token refresh and logout, per IP: a flood limit, not a guessing defence.
            AddFixedWindow(options, cfg, windowSeconds, RateLimitPolicies.AuthRefresh, "AuthRefresh", 300, ClientIp);

            // Change-password, per signed-in user, falling back to IP.
            AddFixedWindow(options, cfg, windowSeconds, RateLimitPolicies.AuthSession, "AuthSession", 10, httpContext =>
                httpContext.User.Identity?.IsAuthenticated == true
                && httpContext.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value is { } userId
                    ? $"user:{userId}"
                    : ClientIp(httpContext));

            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            // Every 429 says when to come back: the time left in the window, or the window length.
            options.OnRejected = (context, _) =>
            {
                int seconds = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan retryAfter)
                    ? (int)Math.Max(1, Math.Ceiling(retryAfter.TotalSeconds))
                    : context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName is { } policy
                        && windowSeconds.TryGetValue(policy, out int window)
                        ? window
                        : 60;
                context.HttpContext.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
                return ValueTask.CompletedTask;
            };
        });

        // SharedDbContext owns the shared schema (outbox, inbox, audit log); AddOutbox runs the processor
        // that publishes every module's integration events after commit.
        services.AddDbContext<SharedDbContext>(options =>
            options.UseNpgsql(cfg.GetConnectionString("DefaultConnection")));
        services.AddOutbox();

        // One background loop for every module's IPeriodicJob registrations.
        services.AddPeriodicJobs();


        return services;
    }

    private static string ClientIp(HttpContext httpContext) =>
        $"ip:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";

    private static void AddFixedWindow(
        RateLimiterOptions options, IConfiguration cfg, Dictionary<string, int> windowSeconds,
        string policyName, string configName, int defaultPermitLimit, Func<HttpContext, string> partitionKey)
    {
        int permitLimit = cfg.GetValue($"RateLimiting:{configName}:PermitLimit", defaultPermitLimit);
        int seconds = cfg.GetValue($"RateLimiting:{configName}:WindowSeconds", 60);
        windowSeconds[policyName] = seconds;
        options.AddPolicy(policyName, httpContext =>
            RateLimitPartition.GetFixedWindowLimiter(
                partitionKey: partitionKey(httpContext),
                factory: _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = permitLimit,
                    Window = TimeSpan.FromSeconds(seconds),
                    QueueLimit = 0,
                }));
    }

    /// <summary><c>appsettings.json</c> commits a placeholder connection string (local docker shape, empty
    /// password), so outside Development something must override it. A host left on
    /// the placeholder would start and fail on its first query; instead it refuses to start, naming
    /// <c>ConnectionStrings__DefaultConnection</c> — never echoing a value. Development keeps its own string in
    /// <c>appsettings.Development.json</c>; integration hosts run as Development with the Testcontainers
    /// string.</summary>
    private static void EnsureConnectionStringConfigured(IConfiguration cfg, IHostEnvironment env)
    {
        if (env.IsDevelopment())
        {
            return;
        }

        string? problem = ConnectionStringProblem(cfg.GetConnectionString("DefaultConnection"));
        if (problem is not null)
        {
            throw new InvalidOperationException(problem);
        }
    }

    /// <summary>The <c>ConnectionStrings:DefaultConnection</c> value <c>src/Api/appsettings.json</c> commits.
    /// <c>CommittedSettingsTests</c> fails if the two drift apart.</summary>
    internal const string CommittedDefaultConnection =
        "Host=localhost;Port=5432;Database=masara;Username=postgres;Password=";

    /// <summary><see langword="null"/> unless <paramref name="connectionString"/> is missing, does
    /// not parse, or is still <see cref="CommittedDefaultConnection"/> — each with its own message naming
    /// <c>ConnectionStrings__DefaultConnection</c>, never a value. How an overriding string authenticates
    /// (password, passfile, <c>~/.pgpass</c>, client certificate, Unix socket, Kerberos/GSS) is not judged here:
    /// every such heuristic either lets the placeholder through or blocks a legitimate setup. No environment
    /// variable is read.</summary>
    internal static string? ConnectionStringProblem(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return "ConnectionStrings:DefaultConnection is not configured outside Development. Set the whole "
                + "connection string through the ConnectionStrings__DefaultConnection environment variable (or "
                + "another configuration source).";
        }

        Npgsql.NpgsqlConnectionStringBuilder builder;
        try
        {
            builder = new Npgsql.NpgsqlConnectionStringBuilder(connectionString);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidCastException)
        {
            // Not ex.Message: Npgsql's parse errors can quote the offending keyword or value.
            return "ConnectionStrings:DefaultConnection could not be parsed outside Development. Check the "
                + "value of the ConnectionStrings__DefaultConnection environment variable (or other configuration "
                + "source) is a valid Npgsql connection string.";
        }

        return SameSettings(builder, new Npgsql.NpgsqlConnectionStringBuilder(CommittedDefaultConnection))
            ? "ConnectionStrings:DefaultConnection still has the committed placeholder value outside Development; "
                + "set ConnectionStrings__DefaultConnection to the real connection string."
            : null;
    }

    /// <summary>Order-insensitive: Npgsql canonicalises keyword names but keeps their order in
    /// <c>ConnectionString</c>, so a re-ordered placeholder must still compare equal. An empty value counts as
    /// absent (<c>Password=</c> and no password are the same placeholder).</summary>
    private static bool SameSettings(Npgsql.NpgsqlConnectionStringBuilder left, Npgsql.NpgsqlConnectionStringBuilder right)
    {
        static Dictionary<string, string> Settings(Npgsql.NpgsqlConnectionStringBuilder builder) =>
            builder.Keys.Cast<string>()
                .Select(key => (Key: key, Value: Convert.ToString(builder[key], System.Globalization.CultureInfo.InvariantCulture)))
                .Where(entry => !string.IsNullOrEmpty(entry.Value))
                .ToDictionary(entry => entry.Key, entry => entry.Value!, StringComparer.OrdinalIgnoreCase);

        Dictionary<string, string> l = Settings(left);
        Dictionary<string, string> r = Settings(right);
        return l.Count == r.Count
            && l.All(entry => r.TryGetValue(entry.Key, out string? value) && string.Equals(value, entry.Value, StringComparison.Ordinal));
    }
}
