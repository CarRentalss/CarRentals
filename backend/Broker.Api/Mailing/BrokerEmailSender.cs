using System.Diagnostics.CodeAnalysis;
using Azure;
using Azure.Communication.Email;
using Microsoft.Extensions.Options;

namespace Broker.Api.Mailing;

/// <summary>Mail wysyłany przez Brokera: wersja HTML i zwykły tekst.</summary>
public sealed record BrokerEmailMessage(string To, string Subject, string Html, string PlainText);

/// <summary>
/// Wysyłka maili z Brokera. Broker wysyła tylko mail z linkiem do wyników wyszukiwania,
/// maile o wynajmie i zwrocie wysyła wypożyczalnia (Car Rental API i Worker).
/// </summary>
public interface IBrokerEmailSender
{
    Task SendAsync(BrokerEmailMessage message, CancellationToken cancellationToken);
}

/// <summary>Ustawienia maili Brokera (sekcja Email). Bez connection stringa maile idą tylko do logu.</summary>
public sealed class BrokerEmailOptions
{
    public const string SectionName = "Email";

    /// <summary>Connection string zasobu Azure Communication Services (endpoint=...;accesskey=...).</summary>
    public string? ConnectionString { get; set; }

    /// <summary>Adres nadawcy z połączonej domeny, np. DoNotReply@xxxx.azurecomm.net.</summary>
    public string? Sender { get; set; }

    /// <summary>
    /// Publiczny adres Brokera do linków w mailach, np. https://app-carrentals-broker.azurewebsites.net.
    /// Gdy pusty, bierzemy adres z bieżącego żądania.
    /// </summary>
    public string? PublicUrl { get; set; }

    [MemberNotNullWhen(true, nameof(ConnectionString), nameof(Sender))]
    public bool IsConfigured => !string.IsNullOrWhiteSpace(ConnectionString) && !string.IsNullOrWhiteSpace(Sender);
}

/// <summary>Lokalnie i w testach: zamiast wysyłać, zapisujemy w logu do kogo i z jakim tematem.</summary>
public sealed class LoggingBrokerEmailSender(ILogger<LoggingBrokerEmailSender> logger) : IBrokerEmailSender
{
    public Task SendAsync(BrokerEmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        logger.LogInformation("Mail (bez wysyłki, brak Email:ConnectionString) do {To}: {Subject}",
            MaskEmail(message.To), message.Subject);
        return Task.CompletedTask;
    }

    // W logach nie trzymamy pełnych adresów klientów
    internal static string MaskEmail(string email)
    {
        var at = email.IndexOf('@', StringComparison.Ordinal);
        return at <= 1 ? "***" : $"{email[0]}***{email[at..]}";
    }
}

/// <summary>Wysyłka przez Azure Communication Services Email, ten sam zasób co w Car Rental API.</summary>
public sealed class AcsBrokerEmailSender(
    EmailClient client,
    IOptions<BrokerEmailOptions> options,
    ILogger<AcsBrokerEmailSender> logger) : IBrokerEmailSender
{
    public async Task SendAsync(BrokerEmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        // WaitUntil.Started: ACS przyjmuje mail do wysyłki, nie czekamy na doręczenie
        var operation = await client.SendAsync(
            WaitUntil.Started,
            options.Value.Sender!,
            message.To,
            message.Subject,
            message.Html,
            message.PlainText,
            cancellationToken);

        logger.LogInformation("Mail przyjęty przez ACS (operacja {OperationId}) do {To}: {Subject}",
            operation.Id, LoggingBrokerEmailSender.MaskEmail(message.To), message.Subject);
    }
}
