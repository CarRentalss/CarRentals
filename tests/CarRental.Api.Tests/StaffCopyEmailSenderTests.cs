using CarRental.Api.Email;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CarRental.Api.Tests;

/// <summary>Kopia maili dla wypożyczalni (Email:StaffAddress).</summary>
public class StaffCopyEmailSenderTests
{
    private static readonly EmailMessage Message = new(
        "jan.kowalski@example.com",
        "Car Rentals: Wynajem potwierdzony (Toyota Corolla (2022))",
        "<!DOCTYPE html><html lang=\"pl\"><body style=\"color: #1f2933;\"><h1>Wynajem potwierdzony</h1></body></html>",
        "Wynajem potwierdzony");

    private static StaffCopyEmailSender Sender(IEmailSender inner, string? staffAddress) => new(
        inner,
        Microsoft.Extensions.Options.Options.Create(new EmailOptions { StaffAddress = staffAddress }),
        NullLogger<StaffCopyEmailSender>.Instance);

    [Fact]
    public async Task Send_WithStaffAddress_SendsCustomerMailAndCopy()
    {
        var inner = new FakeEmailSender();

        await Sender(inner, "biuro@example.com").SendAsync(Message, CancellationToken.None);

        Assert.Equal(2, inner.Sent.Count);
        Assert.Equal(Message, inner.Sent[0]);
        var copy = inner.Sent[1];
        Assert.Equal("biuro@example.com", copy.To);
        Assert.StartsWith("[Kopia dla wypożyczalni] ", copy.Subject, StringComparison.Ordinal);
        Assert.Contains("jan.kowalski@example.com", copy.PlainText, StringComparison.Ordinal);
        // Notatka jest w środku body, a nie przed DOCTYPE
        Assert.StartsWith("<!DOCTYPE html>", copy.Html, StringComparison.Ordinal);
        Assert.Contains("<body style=\"color: #1f2933;\"><p", copy.Html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Send_WithoutStaffAddress_SendsOnlyCustomerMail(string? staffAddress)
    {
        var inner = new FakeEmailSender();

        await Sender(inner, staffAddress).SendAsync(Message, CancellationToken.None);

        Assert.Equal(Message, Assert.Single(inner.Sent));
    }

    [Fact]
    public async Task Send_WhenCustomerIsStaffAddress_DoesNotSendTwice()
    {
        var inner = new FakeEmailSender();

        await Sender(inner, "JAN.KOWALSKI@example.com").SendAsync(Message, CancellationToken.None);

        Assert.Single(inner.Sent);
    }

    [Fact]
    public async Task Send_WhenCopyFails_CustomerMailStillGoesOut()
    {
        var inner = new FailingOnSecondSender();

        await Sender(inner, "biuro@example.com").SendAsync(Message, CancellationToken.None);

        Assert.Equal(2, inner.Calls);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("biuro@example.com", true)]
    public void AddEmailSender_WrapsSenderOnlyWhenStaffAddressIsSet(string staffAddress, bool expectCopy)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Email:StaffAddress"] = staffAddress })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddEmailSender(configuration);
        using var provider = services.BuildServiceProvider();

        var sender = provider.GetRequiredService<IEmailSender>();

        Assert.Equal(expectCopy, sender is StaffCopyEmailSender);
        Assert.Equal(!expectCopy, sender is LoggingEmailSender);
    }

    private sealed class FailingOnSecondSender : IEmailSender
    {
        public int Calls { get; private set; }

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            Calls++;
            return Calls == 1 ? Task.CompletedTask : Task.FromException(new InvalidOperationException("ACS nie odpowiada"));
        }
    }
}
