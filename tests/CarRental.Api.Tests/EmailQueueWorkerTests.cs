using CarRental.Api.Email;
using Microsoft.Extensions.Logging.Abstractions;

namespace CarRental.Api.Tests;

/// <summary>Wysyłka maili w tle i zachowanie przy limicie dostawcy (429).</summary>
public class EmailQueueWorkerTests
{
    private static readonly EmailMessage Mail = new("jan@example.com", "Temat", "<p>Treść</p>", "Treść");

    private static EmailQueueWorker Worker(IEmailSender sender, EmailQueue? queue = null) =>
        new(queue ?? new EmailQueue(), sender, TimeProvider.System, NullLogger<EmailQueueWorker>.Instance);

    [Fact]
    public async Task Deliver_Throttled_WaitsAndSendsAgain()
    {
        var sender = new FailingSender(2, () => new EmailThrottledException(TimeSpan.FromMilliseconds(5), new InvalidOperationException("429")));
        using var worker = Worker(sender);

        Assert.True(await worker.DeliverAsync(Mail, CancellationToken.None));

        Assert.Equal(3, sender.Calls);
    }

    [Fact]
    public async Task Deliver_WrongAddress_DoesNotRetry()
    {
        var sender = new FailingSender(5, () => new InvalidOperationException("zły adres"));
        using var worker = Worker(sender);

        Assert.False(await worker.DeliverAsync(Mail, CancellationToken.None));

        Assert.Equal(1, sender.Calls);
    }

    [Fact]
    public async Task Deliver_CopyThrottled_IsSkipped()
    {
        var sender = new FailingSender(5, () => new EmailThrottledException(TimeSpan.FromHours(1), new InvalidOperationException("429")));
        using var worker = Worker(sender);

        Assert.False(await worker.DeliverAsync(Mail with { IsCopy = true }, CancellationToken.None));

        Assert.Equal(1, sender.Calls);
    }

    [Fact]
    public async Task Deliver_ManyMailsInLastHour_SkipsOnlyCopies()
    {
        var sender = new FailingSender(0, () => new InvalidOperationException());
        using var worker = Worker(sender);
        for (var i = 0; i < 4; i++)
        {
            Assert.True(await worker.DeliverAsync(Mail, CancellationToken.None));
        }

        Assert.False(await worker.DeliverAsync(Mail with { IsCopy = true }, CancellationToken.None));
        Assert.True(await worker.DeliverAsync(Mail, CancellationToken.None));

        Assert.Equal(5, sender.Calls);
    }

    [Fact]
    public async Task QueuedSender_ReturnsAtOnce_WorkerSendsLater()
    {
        var queue = new EmailQueue();
        var sender = new FailingSender(0, () => new InvalidOperationException());

        await new QueuedEmailSender(queue).SendAsync(Mail, CancellationToken.None);
        Assert.Equal(0, sender.Calls);

        using var worker = Worker(sender, queue);
        await worker.StartAsync(CancellationToken.None);
        for (var i = 0; i < 200 && sender.Calls == 0; i++)
        {
            await Task.Delay(10);
        }

        await worker.StopAsync(CancellationToken.None);
        Assert.Equal(1, sender.Calls);
    }

    /// <summary>Pierwsze wywołania kończą się błędem, następne się udają.</summary>
    private sealed class FailingSender(int failures, Func<Exception> error) : IEmailSender
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken) =>
            Interlocked.Increment(ref _calls) <= failures ? Task.FromException(error()) : Task.CompletedTask;
    }
}
