using System.Threading.Channels;

namespace Broker.Api.Mailing;

/// <summary>
/// Kolejka maili w pamięci. Wycena wraca do użytkownika od razu, a mail wysyła się w tle.
/// Restart aplikacji gubi maile z kolejki. Tu to wystarcza, bo link do wyników i tak działa tylko 10 minut.
/// </summary>
public sealed class BrokerEmailQueue
{
    private const int Capacity = 500;

    private readonly Channel<BrokerEmailMessage> _channel = Channel.CreateBounded<BrokerEmailMessage>(Capacity);

    /// <summary>Dokłada mail do kolejki. False, gdy kolejka jest pełna.</summary>
    public bool TryEnqueue(BrokerEmailMessage message) => _channel.Writer.TryWrite(message);

    public IAsyncEnumerable<BrokerEmailMessage> ReadAllAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAllAsync(cancellationToken);
}

/// <summary>Wysyła maile z kolejki po kolei. Błąd jednego maila nie zatrzymuje następnych.</summary>
public sealed class BrokerEmailWorker(
    BrokerEmailQueue queue,
    IBrokerEmailSender sender,
    ILogger<BrokerEmailWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var message in queue.ReadAllAsync(stoppingToken))
        {
            try
            {
                await sender.SendAsync(message, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Nie udało się wysłać maila z linkiem do wyników wyszukiwania.");
            }
        }
    }
}
