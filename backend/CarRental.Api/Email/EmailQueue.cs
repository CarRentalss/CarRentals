using System.Threading.Channels;
using Azure;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CarRental.Api.Email;

// Tak jak EmailSender.cs: plik wspólny dla Car Rental API i CarRental.Worker, więc bez typów z ASP.NET Core.

/// <summary>Dostawca maili odmówił, bo wyszło za dużo maili w krótkim czasie (HTTP 429).</summary>
public sealed class EmailThrottledException : Exception
{
    public EmailThrottledException()
    {
    }

    public EmailThrottledException(string message) : base(message)
    {
    }

    public EmailThrottledException(string message, Exception innerException) : base(message, innerException)
    {
    }

    public EmailThrottledException(TimeSpan? retryAfter, Exception innerException)
        : base("Limit wysyłki maili jest wyczerpany.", innerException)
    {
        RetryAfter = retryAfter;
    }

    /// <summary>Ile kazał czekać dostawca.</summary>
    public TimeSpan? RetryAfter { get; }
}

/// <summary>
/// Kolejka maili w pamięci. Zwrot, potwierdzenie i kolejka wniosków nie czekają na wysyłkę.
/// Restart aplikacji gubi maile z kolejki, ale dane i faktura są wtedy już zapisane.
/// </summary>
public sealed class EmailQueue
{
    private const int Capacity = 500;

    private readonly Channel<EmailMessage> _channel = Channel.CreateBounded<EmailMessage>(Capacity);

    /// <summary>Dokłada mail do kolejki. False, gdy kolejka jest pełna.</summary>
    public bool TryEnqueue(EmailMessage message) => _channel.Writer.TryWrite(message);

    public IAsyncEnumerable<EmailMessage> ReadAllAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAllAsync(cancellationToken);
}

/// <summary>Zamiast wysyłać, dokłada mail do kolejki. Wysyła go <see cref="EmailQueueWorker"/>.</summary>
public sealed class QueuedEmailSender(EmailQueue queue) : IEmailSender
{
    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken) =>
        queue.TryEnqueue(message)
            ? Task.CompletedTask
            : throw new InvalidOperationException("Kolejka maili jest pełna.");
}

/// <summary>
/// Wysyła maile z kolejki po kolei. Darmowa domena Azure pozwala na 5 maili na minutę i 10 na godzinę dla całej
/// subskrypcji, więc po odmowie (429) czekamy tyle, ile każe serwer, i próbujemy jeszcze raz.
/// Kopie dla wypożyczalni mają niższy priorytet: gdy w ostatniej godzinie wyszło już kilka maili, pomijamy je,
/// żeby limitu starczyło dla klientów.
/// </summary>
public sealed class EmailQueueWorker(
    EmailQueue queue,
    IEmailSender sender,
    TimeProvider clock,
    ILogger<EmailQueueWorker> logger) : BackgroundService
{
    private const int MaxAttempts = 8;
    private const int MailsBeforeSkippingCopies = 4;

    private static readonly TimeSpan DefaultPause = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan LongestPause = TimeSpan.FromMinutes(20);

    private readonly Queue<DateTimeOffset> _sent = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var message in queue.ReadAllAsync(stoppingToken))
        {
            await DeliverAsync(message, stoppingToken);
        }
    }

    /// <summary>Wysyła jeden mail, w razie potrzeby kilka razy. Zwraca false, gdy mail nie wyszedł.</summary>
    public async Task<bool> DeliverAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (message.IsCopy && SentInLastHour() >= MailsBeforeSkippingCopies)
        {
            logger.LogInformation("Pomijam kopię dla wypożyczalni, żeby nie zużyć limitu maili: {Subject}", message.Subject);
            return false;
        }

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await sender.SendAsync(message, cancellationToken);
                _sent.Enqueue(clock.GetUtcNow());
                return true;
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                if (message.IsCopy || attempt >= MaxAttempts || !CanRetry(ex))
                {
                    logger.LogError(ex, "Mail nie wyszedł (próba {Attempt}): {Subject}", attempt, message.Subject);
                    return false;
                }

                var pause = PauseAfter(ex);
                logger.LogWarning(ex, "Mail nie wyszedł (próba {Attempt}), następna za {Seconds} s: {Subject}",
                    attempt, (int)pause.TotalSeconds, message.Subject);
                await Task.Delay(pause, clock, cancellationToken);
            }
        }
    }

    private int SentInLastHour()
    {
        var hourAgo = clock.GetUtcNow().AddHours(-1);
        while (_sent.TryPeek(out var oldest) && oldest < hourAgo)
        {
            _sent.Dequeue();
        }

        return _sent.Count;
    }

    // Zły adres albo zła konfiguracja nie naprawią się same, więc wtedy nie ponawiamy
    private static bool CanRetry(Exception ex) =>
        ex is EmailThrottledException or HttpRequestException or TimeoutException or TaskCanceledException
            or RequestFailedException { Status: 0 or >= 500 };

    private static TimeSpan PauseAfter(Exception ex)
    {
        var pause = (ex as EmailThrottledException)?.RetryAfter ?? DefaultPause;
        return pause > LongestPause ? LongestPause : pause;
    }
}
