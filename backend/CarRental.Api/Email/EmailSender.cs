using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using Azure;
using Azure.Communication.Email;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CarRental.Api.Email;

// Plik wspólny dla Car Rental API i CarRental.Worker (Worker linkuje go w swoim csproj).
// Dlatego tylko Microsoft.Extensions.*, bez typów z ASP.NET Core.

/// <summary>Plik dołączony do maila, np. faktura PDF.</summary>
public sealed record EmailFile(string FileName, string ContentType, byte[] Content);

/// <summary>Jeden mail do klienta: wersja HTML, zwykły tekst i opcjonalny załącznik.</summary>
/// <remarks>IsCopy: kopia dla wypożyczalni, przy limicie wysyłki wolno ją pominąć.</remarks>
public sealed record EmailMessage(
    string To, string Subject, string Html, string PlainText, EmailFile? Attachment = null, bool IsCopy = false);

/// <summary>Wysyłka maili. Na Azure przez Azure Communication Services, lokalnie tylko wpis w logu.</summary>
public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}

/// <summary>Ustawienia maili (sekcja Email). Bez connection stringa maile idą tylko do logu.</summary>
public sealed class EmailOptions
{
    public const string SectionName = "Email";

    /// <summary>Connection string zasobu Azure Communication Services (endpoint=...;accesskey=...).</summary>
    public string? ConnectionString { get; set; }

    /// <summary>Adres nadawcy z połączonej domeny, np. DoNotReply@xxxx.azurecomm.net.</summary>
    public string? Sender { get; set; }

    /// <summary>
    /// Skrzynka wypożyczalni (pracownika). Gdy jest ustawiona, każdy mail do klienta idzie tam też jako kopia,
    /// żeby pracownik od razu wiedział o nowym wynajmie i o zgłoszonym zwrocie.
    /// </summary>
    public string? StaffAddress { get; set; }

    /// <summary>
    /// Adres strony "Moje wypożyczenia" u Brokera. Gdy jest ustawiony, mail o potwierdzeniu wynajmu
    /// ma link do zarządzania wynajmem.
    /// </summary>
    public string? RentalsUrl { get; set; }

    [MemberNotNullWhen(true, nameof(ConnectionString), nameof(Sender))]
    public bool IsConfigured => !string.IsNullOrWhiteSpace(ConnectionString) && !string.IsNullOrWhiteSpace(Sender);
}

/// <summary>Lokalnie i w testach: zamiast wysyłać, zapisujemy w logu do kogo i z jakim tematem.</summary>
public sealed class LoggingEmailSender(ILogger<LoggingEmailSender> logger) : IEmailSender
{
    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        logger.LogInformation("Mail (bez wysyłki, brak Email:ConnectionString) do {To}: {Subject}, załącznik: {Attachment}",
            MaskEmail(message.To), message.Subject, message.Attachment?.FileName ?? "brak");
        return Task.CompletedTask;
    }

    // W logach nie trzymamy pełnych adresów klientów
    internal static string MaskEmail(string email)
    {
        var at = email.IndexOf('@', StringComparison.Ordinal);
        return at <= 1 ? "***" : $"{email[0]}***{email[at..]}";
    }
}

/// <summary>Wysyłka przez Azure Communication Services Email.</summary>
public sealed class AcsEmailSender(EmailClient client, IOptions<EmailOptions> options, ILogger<AcsEmailSender> logger) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        try
        {
            await SendToAcsAsync(message, cancellationToken);
        }
        catch (RequestFailedException ex) when (ex.Status == 429)
        {
            throw new EmailThrottledException(RetryAfter(ex), ex);
        }
    }

    private static TimeSpan? RetryAfter(RequestFailedException ex) =>
        ex.GetRawResponse() is { } response
        && response.Headers.TryGetValue("Retry-After", out var value)
        && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            ? TimeSpan.FromSeconds(seconds)
            : null;

    private async Task SendToAcsAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        // WaitUntil.Started: ACS przyjmuje mail do wysyłki, nie czekamy na doręczenie
        EmailSendOperation operation;
        if (message.Attachment is null)
        {
            operation = await client.SendAsync(
                WaitUntil.Started,
                options.Value.Sender!,
                message.To,
                message.Subject,
                message.Html,
                message.PlainText,
                cancellationToken);
        }
        else
        {
            // Z załącznikiem trzeba złożyć pełną wiadomość ACS (typ z SDK ma tę samą nazwę co nasz rekord)
            var content = new EmailContent(message.Subject) { Html = message.Html, PlainText = message.PlainText };
            var mail = new Azure.Communication.Email.EmailMessage(options.Value.Sender!, message.To, content);
            mail.Attachments.Add(new EmailAttachment(
                message.Attachment.FileName,
                message.Attachment.ContentType,
                BinaryData.FromBytes(message.Attachment.Content)));

            operation = await client.SendAsync(WaitUntil.Started, mail, cancellationToken);
        }

        logger.LogInformation("Mail przyjęty przez ACS (operacja {OperationId}) do {To}: {Subject}",
            operation.Id, LoggingEmailSender.MaskEmail(message.To), message.Subject);
    }
}

/// <summary>
/// Dekorator: wysyła mail do klienta, a potem jego kopię na skrzynkę wypożyczalni (Email:StaffAddress).
/// Problem z kopią nie może zepsuć wysyłki do klienta, więc trafia tylko do logu.
/// </summary>
public sealed class StaffCopyEmailSender(IEmailSender inner, IOptions<EmailOptions> options, ILogger<StaffCopyEmailSender> logger) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        await inner.SendAsync(message, cancellationToken);

        var staff = options.Value.StaffAddress?.Trim();
        if (string.IsNullOrEmpty(staff) || string.Equals(staff, message.To, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            await inner.SendAsync(StaffCopy(message, staff), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Nie udało się wysłać kopii maila do wypożyczalni: {Subject}", message.Subject);
        }
    }

    internal static EmailMessage StaffCopy(EmailMessage message, string staffAddress)
    {
        var note = $"Kopia dla wypożyczalni. Oryginał poszedł do klienta: {message.To}.";
        var noteHtml = $"<p style=\"font-family: Arial, sans-serif; background: #fdf5e6; padding: 8px 12px;\">{WebUtility.HtmlEncode(note)}</p>";

        // Notatka idzie zaraz po <body>, żeby mail dalej był poprawnym HTML
        var bodyStart = message.Html.IndexOf("<body", StringComparison.OrdinalIgnoreCase);
        var bodyEnd = bodyStart < 0 ? -1 : message.Html.IndexOf('>', bodyStart);
        var html = bodyEnd < 0 ? noteHtml + message.Html : message.Html.Insert(bodyEnd + 1, noteHtml);

        return new EmailMessage(
            staffAddress,
            $"[Kopia dla wypożyczalni] {message.Subject}",
            html,
            $"{note}{Environment.NewLine}{Environment.NewLine}{message.PlainText}",
            message.Attachment,
            IsCopy: true);
    }
}

public static class EmailServiceCollectionExtensions
{
    /// <summary>
    /// Rejestruje IEmailSender: kolejka do ACS, gdy jest Email:ConnectionString i Email:Sender, inaczej LoggingEmailSender.
    /// Z Email:StaffAddress dochodzi kopia każdego maila dla wypożyczalni.
    /// </summary>
    public static IServiceCollection AddEmailSender(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(EmailOptions.SectionName);
        services.AddOptions<EmailOptions>().Bind(section);

        var settings = section.Get<EmailOptions>() ?? new EmailOptions();
        if (settings.IsConfigured)
        {
            // Bez ponawiania w SDK: przy limicie czekałoby nawet godzinę. Ponawia EmailQueueWorker, poza żądaniem.
            services.AddSingleton(_ => new EmailClient(settings.ConnectionString, new EmailClientOptions { Retry = { MaxRetries = 0 } }));
            services.AddSingleton<AcsEmailSender>();
            services.AddSingleton<EmailQueue>();
            services.AddSingleton<QueuedEmailSender>();
            services.AddHostedService(provider => new EmailQueueWorker(
                provider.GetRequiredService<EmailQueue>(),
                provider.GetRequiredService<AcsEmailSender>(),
                TimeProvider.System,
                provider.GetRequiredService<ILogger<EmailQueueWorker>>()));
        }
        else
        {
            services.AddSingleton<LoggingEmailSender>();
        }

        services.AddSingleton<IEmailSender>(provider =>
        {
            IEmailSender sender = settings.IsConfigured
                ? provider.GetRequiredService<QueuedEmailSender>()
                : provider.GetRequiredService<LoggingEmailSender>();

            return string.IsNullOrWhiteSpace(settings.StaffAddress)
                ? sender
                : new StaffCopyEmailSender(
                    sender,
                    provider.GetRequiredService<IOptions<EmailOptions>>(),
                    provider.GetRequiredService<ILogger<StaffCopyEmailSender>>());
        });

        return services;
    }
}
