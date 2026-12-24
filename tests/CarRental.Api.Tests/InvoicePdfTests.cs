using System.Text;
using CarRental.Api.Domain;
using CarRental.Api.Email;
using CarRental.Api.Invoices;

namespace CarRental.Api.Tests;

/// <summary>Faktura PDF po zwrocie: dane z wynajmu, poprawny plik PDF, mail z załącznikiem.</summary>
public class InvoicePdfTests
{
    private static Rental CompletedRental() => new()
    {
        Id = Guid.Parse("c0d99e1f-1111-2222-3333-444455556666"),
        FirstName = "Zażółć",
        LastName = "Gęślą (Jaźń)",
        Email = "jan.kowalski@example.com",
        StartDate = new DateOnly(2026, 12, 14),
        EndDate = new DateOnly(2026, 12, 17),
        TotalPrice = 540m,
        Status = RentalStatus.Completed,
        CompletedAtUtc = new DateTime(2026, 12, 17, 10, 30, 0, DateTimeKind.Utc),
        Car = new Car { Make = "Toyota", Model = "Corolla", Year = 2022 },
        Offer = new Offer { DailyPrice = 150m, DailyInsurancePrice = 30m, TotalPrice = 540m, Currency = "PLN" },
    };

    private static string Latin1(byte[] pdf) => Encoding.Latin1.GetString(pdf);

    [Fact]
    public void From_TakesNumberDatesAndPricesFromRental()
    {
        var invoice = InvoiceData.From(CompletedRental());

        Assert.Equal("FV/2026/12/C0D99E1F", invoice.Number);
        Assert.Equal("faktura-FV-2026-12-C0D99E1F.pdf", invoice.FileName);
        Assert.Equal(new DateOnly(2026, 12, 17), invoice.IssueDate);
        Assert.Equal("Zażółć Gęślą (Jaźń)", invoice.Buyer);
        Assert.Equal("Toyota Corolla (2022)", invoice.Car);
        Assert.Equal(3, invoice.Days);
        Assert.Equal(150m, invoice.DailyPrice);
        Assert.Equal(30m, invoice.DailyInsurancePrice);
        Assert.Equal(540m, invoice.TotalPrice);
    }

    [Fact]
    public void From_NetAndVatAddUpToTotal()
    {
        var invoice = InvoiceData.From(CompletedRental());

        Assert.Equal(439.02m, invoice.NetPrice);
        Assert.Equal(100.98m, invoice.VatAmount);
        Assert.Equal(invoice.TotalPrice, invoice.NetPrice + invoice.VatAmount);
    }

    [Fact]
    public void Create_ReturnsPdfWithInvoiceLines()
    {
        var pdf = InvoicePdf.Create(InvoiceData.From(CompletedRental()));
        var text = Latin1(pdf);

        Assert.StartsWith("%PDF-1.4\n", text, StringComparison.Ordinal);
        Assert.EndsWith("%%EOF\n", text, StringComparison.Ordinal);
        Assert.Contains("(Faktura FV/2026/12/C0D99E1F) Tj", text, StringComparison.Ordinal);
        Assert.Contains("(Data wystawienia: 17.12.2026) Tj", text, StringComparison.Ordinal);
        Assert.Contains("(450,00 PLN) Tj", text, StringComparison.Ordinal);
        Assert.Contains("(90,00 PLN) Tj", text, StringComparison.Ordinal);
        Assert.Contains("(540,00 PLN) Tj", text, StringComparison.Ordinal);
        Assert.Contains("(439,02 PLN) Tj", text, StringComparison.Ordinal);
        Assert.Contains("(100,98 PLN) Tj", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_ReturnedEarly_ChargesActualDaysAndSaysWhy()
    {
        var rental = CompletedRental();
        rental.ReturnRequestedAtUtc = new DateTime(2026, 12, 15, 9, 0, 0, DateTimeKind.Utc);
        rental.TotalPrice = 180m;

        var invoice = InvoiceData.From(rental);
        var text = Latin1(InvoicePdf.Create(invoice));

        Assert.Equal(1, invoice.Days);
        Assert.Equal(new DateOnly(2026, 12, 15), invoice.ReturnedEarlyOn);
        Assert.Equal(invoice.TotalPrice, (invoice.DailyPrice + invoice.DailyInsurancePrice) * invoice.Days);
        Assert.Contains("(180,00 PLN) Tj", text, StringComparison.Ordinal);
        Assert.DoesNotContain("540,00 PLN", text, StringComparison.Ordinal);
        Assert.Contains("(Zwrot przed terminem: 15.12.2026", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_ReturnedOnTime_HasNoEarlyReturnLine()
    {
        var rental = CompletedRental();
        rental.ReturnRequestedAtUtc = new DateTime(2026, 12, 17, 9, 0, 0, DateTimeKind.Utc);

        var invoice = InvoiceData.From(rental);

        Assert.Null(invoice.ReturnedEarlyOn);
        Assert.Equal(3, invoice.Days);
        Assert.DoesNotContain("Zwrot przed terminem", Latin1(InvoicePdf.Create(invoice)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(180, true)]
    [InlineData(540, false)]
    public void ReturnMails_ExplainLowerPriceOnlyAfterEarlyReturn(int totalPrice, bool explained)
    {
        var rental = CompletedRental();
        rental.TotalPrice = totalPrice;
        var data = RentalEmailData.From(rental);

        foreach (var mail in new[] { EmailTemplates.ReturnRequested(data), EmailTemplates.ReturnCompleted(data) })
        {
            Assert.Equal(explained, mail.PlainText.Contains("płacisz tylko za faktyczne dni", StringComparison.Ordinal));
            Assert.Equal(explained, mail.PlainText.Contains("540,00", StringComparison.Ordinal) && mail.PlainText.Contains("180,00", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Create_EscapesParenthesesAndEncodesPolishLetters()
    {
        var text = Latin1(InvoicePdf.Create(InvoiceData.From(CompletedRental())));

        // Nawiasy w napisie PDF muszą mieć ukośnik, inaczej czytnik utnie tekst
        Assert.Contains("Toyota Corolla \\(2022\\)", text, StringComparison.Ordinal);
        // "Zażółć": ż = 135, ó = 243 (WinAnsi), ł = 131, ć = 129
        Assert.Contains("Za\u0087\u00F3\u0083\u0081 ", text, StringComparison.Ordinal);
        Assert.Contains("/Differences [128 /aogonek /cacute /eogonek /lslash", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_XrefPointsAtEveryObject()
    {
        var pdf = InvoicePdf.Create(InvoiceData.From(CompletedRental()));
        var text = Latin1(pdf);

        // startxref wskazuje początek tabeli xref
        var startXref = text.LastIndexOf("startxref\n", StringComparison.Ordinal);
        var xrefOffset = int.Parse(text[(startXref + 10)..text.IndexOf('\n', startXref + 10)], System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal("xref\n0 8\n", text.Substring(xrefOffset, 9));

        // Każdy wpis (20 bajtów) wskazuje dokładnie na "N 0 obj"
        var firstEntry = xrefOffset + 9 + 20;
        for (var number = 1; number <= 7; number++)
        {
            var entry = text.Substring(firstEntry + ((number - 1) * 20), 20);
            Assert.EndsWith(" 00000 n \n", entry, StringComparison.Ordinal);
            var offset = int.Parse(entry[..10], System.Globalization.CultureInfo.InvariantCulture);
            Assert.StartsWith($"{number} 0 obj\n", text[offset..], StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Create_ContentLengthMatchesStream()
    {
        var text = Latin1(InvoicePdf.Create(InvoiceData.From(CompletedRental())));

        var lengthAt = text.IndexOf("<< /Length ", StringComparison.Ordinal) + 11;
        var length = int.Parse(text[lengthAt..text.IndexOf(' ', lengthAt)], System.Globalization.CultureInfo.InvariantCulture);
        var streamAt = text.IndexOf("stream\n", lengthAt, StringComparison.Ordinal) + 7;

        Assert.Equal("endstream", text.Substring(streamAt + length, 9));
    }

    [Fact]
    public void ReturnCompleted_WithInvoice_HasAttachmentAndMentionsIt()
    {
        var rental = CompletedRental();
        var file = new EmailFile("faktura.pdf", InvoicePdf.ContentType, [1, 2, 3]);

        var withInvoice = EmailTemplates.ReturnCompleted(RentalEmailData.From(rental), file);
        var without = EmailTemplates.ReturnCompleted(RentalEmailData.From(rental));

        Assert.Same(file, withInvoice.Attachment);
        Assert.Contains("Fakturę za wynajem znajdziesz w załączniku", withInvoice.PlainText, StringComparison.Ordinal);
        Assert.Null(without.Attachment);
        Assert.DoesNotContain("Fakturę", without.PlainText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "zakładce Moje wypożyczenia")]
    [InlineData("https://example.com/rentals", "https://example.com/rentals")]
    public void RentalConfirmed_LinksToRentalsPageWhenUrlIsSet(string? rentalsUrl, string expected)
    {
        var mail = EmailTemplates.RentalConfirmed(RentalEmailData.From(CompletedRental()), rentalsUrl);

        Assert.Contains(expected, mail.PlainText, StringComparison.Ordinal);
        Assert.Contains(expected, mail.Html, StringComparison.Ordinal);
    }
}
