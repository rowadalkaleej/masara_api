using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BuildingBlocks.Email;

public static class EmailRegistration
{
    /// <summary>SMTP when <c>Email:Smtp:Host</c> is set, otherwise the logging sender.</summary>
    public static IServiceCollection AddEmail(this IServiceCollection services, IConfiguration cfg)
    {
        IConfigurationSection smtp = cfg.GetSection("Email:Smtp");
        if (string.IsNullOrWhiteSpace(smtp["Host"]))
        {
            services.TryAddSingleton<IEmailSender, LoggingEmailSender>();
            return services;
        }

        SmtpSettings settings = new(
            Host: smtp["Host"]!,
            Port: int.TryParse(smtp["Port"], NumberStyles.Integer, CultureInfo.InvariantCulture, out int port) ? port : 587,
            UseStartTls: !bool.TryParse(smtp["UseStartTls"], out bool startTls) || startTls,
            UserName: smtp["UserName"],
            Password: smtp["Password"],
            FromAddress: smtp["FromAddress"] ?? throw new InvalidOperationException("Email:Smtp:FromAddress is required when Email:Smtp:Host is set."),
            FromName: smtp["FromName"] ?? "Masara");
        services.TryAddSingleton(settings);
        services.TryAddSingleton<IEmailSender, SmtpEmailSender>();
        return services;
    }
}
