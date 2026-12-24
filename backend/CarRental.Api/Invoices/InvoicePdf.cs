using System.Globalization;
using System.Text;
using CarRental.Api.Domain;

namespace CarRental.Api.Invoices;

/// <summary>Dane na fakturze za zakończony wynajem. Bez encji EF, żeby PDF dało się złożyć po zapisie zwrotu.</summary>
public sealed record InvoiceData(
    string Number,
    DateOnly IssueDate,
    Guid RentalId,
    string Buyer,
    string BuyerEmail,
    string Car,
    DateOnly StartDate,
    DateOnly EndDate,
    int Days,
    decimal DailyPrice,
    decimal DailyInsurancePrice,
    decimal TotalPrice,
    string Currency)
{
    /// <summary>Dzień zwrotu, gdy klient oddał auto przed końcem terminu. Wtedy faktura jest za faktyczne dni.</summary>
    public DateOnly? ReturnedEarlyOn { get; init; }

    /// <summary>Stawka VAT na wynajem aut. Ceny w ofercie są brutto, więc netto liczymy wstecz.</summary>
    public const decimal VatRate = 0.23m;

    public decimal NetPrice => Math.Round(TotalPrice / (1 + VatRate), 2, MidpointRounding.AwayFromZero);

    public decimal VatAmount => TotalPrice - NetPrice;

    /// <summary>Nazwa pliku w mailu, np. faktura-FV-2026-12-C0D99E1F.pdf.</summary>
    public string FileName => $"faktura-{Number.Replace('/', '-')}.pdf";

    /// <summary>Wynajem musi mieć wczytane Car i Offer (ceny dzienne są w ofercie).</summary>
    public static InvoiceData From(Rental rental)
    {
        var issued = DateOnly.FromDateTime(rental.CompletedAtUtc ?? rental.UpdatedAtUtc);
        var shortId = rental.Id.ToString("N")[..8].ToUpperInvariant();

        return new InvoiceData(
            string.Create(CultureInfo.InvariantCulture, $"FV/{issued.Year}/{issued.Month:D2}/{shortId}"),
            issued,
            rental.Id,
            $"{rental.FirstName} {rental.LastName}".Trim(),
            rental.Email,
            $"{rental.Car.Make} {rental.Car.Model} ({rental.Car.Year})",
            rental.StartDate,
            rental.EndDate,
            rental.BilledDays,
            rental.Offer.DailyPrice,
            rental.Offer.DailyInsurancePrice,
            rental.TotalPrice,
            rental.Offer.Currency)
        {
            ReturnedEarlyOn = rental.BilledDays < rental.PlannedDays && rental.ReturnRequestedAtUtc is { } returnedAt
                ? DateOnly.FromDateTime(returnedAt)
                : null,
        };
    }
}

/// <summary>
/// Faktura jako jednostronicowy PDF, pisany ręcznie (PDF 1.4, wbudowane fonty Helvetica).
/// Dokument to kilka linii tekstu, więc nie ciągniemy do tego osobnej biblioteki.
/// </summary>
public static class InvoicePdf
{
    public const string ContentType = "application/pdf";

    private const string Seller = "Car Rentals JKM, wypożyczalnia samochodów";

    // Polskie litery nie mieszczą się w standardowym kodowaniu PDF (WinAnsi), więc dostają własne kody
    // 128-143 opisane w /Differences. "ó" i "Ó" są już w WinAnsi.
    private static readonly string[] ExtraGlyphs =
    [
        "aogonek", "cacute", "eogonek", "lslash", "nacute", "sacute", "zacute", "zdotaccent",
        "Aogonek", "Cacute", "Eogonek", "Lslash", "Nacute", "Sacute", "Zacute", "Zdotaccent",
    ];

    private const string ExtraLetters = "ąćęłńśźżĄĆĘŁŃŚŹŻ";
    private const int FirstExtraCode = 128;

    private sealed record Line(int X, int Y, int Size, bool Bold, string Text);

    public static byte[] Create(InvoiceData invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);

        var rental = invoice.DailyPrice * invoice.Days;
        var insurance = invoice.DailyInsurancePrice * invoice.Days;

        var lines = new List<Line>
        {
            new(50, 790, 18, true, $"Faktura {invoice.Number}"),
            new(50, 768, 10, false, $"Data wystawienia: {Date(invoice.IssueDate)}"),
            new(50, 735, 10, true, "Sprzedawca"),
            new(50, 721, 10, false, Seller),
            new(320, 735, 10, true, "Nabywca"),
            new(320, 721, 10, false, invoice.Buyer),
            new(320, 707, 10, false, invoice.BuyerEmail),
            new(50, 670, 10, true, "Pozycja"),
            new(330, 670, 10, true, "Dni"),
            new(380, 670, 10, true, "Cena za dzień"),
            new(480, 670, 10, true, "Wartość"),
            new(50, 652, 10, false, $"Wynajem auta {invoice.Car}"),
            new(330, 652, 10, false, Number(invoice.Days)),
            new(380, 652, 10, false, Money(invoice.DailyPrice, invoice.Currency)),
            new(480, 652, 10, false, Money(rental, invoice.Currency)),
            new(50, 636, 10, false, "Ubezpieczenie obowiązkowe"),
            new(330, 636, 10, false, Number(invoice.Days)),
            new(380, 636, 10, false, Money(invoice.DailyInsurancePrice, invoice.Currency)),
            new(480, 636, 10, false, Money(insurance, invoice.Currency)),
            new(50, 618, 9, false, $"Termin wynajmu: {Date(invoice.StartDate)} do {Date(invoice.EndDate)}"),
            new(380, 590, 10, false, "Netto"),
            new(480, 590, 10, false, Money(invoice.NetPrice, invoice.Currency)),
            new(380, 575, 10, false, "VAT 23%"),
            new(480, 575, 10, false, Money(invoice.VatAmount, invoice.Currency)),
            new(380, 556, 12, true, "Razem"),
            new(480, 556, 12, true, Money(invoice.TotalPrice, invoice.Currency)),
            new(50, 520, 9, false, $"Numer wynajmu: {invoice.RentalId}"),
            new(50, 506, 9, false, "Faktura wystawiona automatycznie po potwierdzeniu zwrotu auta przez pracownika."),
        };

        if (invoice.ReturnedEarlyOn is { } returnedOn)
        {
            lines.Add(new(50, 604, 9, false, $"Zwrot przed terminem: {Date(returnedOn)}, płatne są faktyczne dni (co najmniej 1)"));
        }

        return Build(lines);
    }

    private static byte[] Build(List<Line> lines)
    {
        using var content = new MemoryStream();
        foreach (var line in lines)
        {
            var font = line.Bold ? "F2" : "F1";
            Write(content, string.Create(CultureInfo.InvariantCulture, $"BT /{font} {line.Size} Tf {line.X} {line.Y} Td ("));
            content.Write(Encode(line.Text));
            Write(content, ") Tj ET\n");
        }

        var contentBytes = content.ToArray();
        var differences = string.Create(CultureInfo.InvariantCulture, $"{FirstExtraCode} /{string.Join(" /", ExtraGlyphs)}");

        using var contentObject = new MemoryStream();
        Write(contentObject, string.Create(CultureInfo.InvariantCulture, $"<< /Length {contentBytes.Length} >>\nstream\n"));
        contentObject.Write(contentBytes);
        Write(contentObject, "endstream");

        var objects = new List<byte[]>
        {
            Ascii("<< /Type /Catalog /Pages 2 0 R >>"),
            Ascii("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            Ascii("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 4 0 R /F2 5 0 R >> >> /Contents 7 0 R >>"),
            Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding 6 0 R >>"),
            Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding 6 0 R >>"),
            Ascii($"<< /Type /Encoding /BaseEncoding /WinAnsiEncoding /Differences [{differences}] >>"),
            contentObject.ToArray(),
        };

        using var pdf = new MemoryStream();
        var offsets = new List<long>();
        Write(pdf, "%PDF-1.4\n");
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(pdf.Position);
            Write(pdf, string.Create(CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n"));
            pdf.Write(objects[i]);
            Write(pdf, "\nendobj\n");
        }

        // Tabela xref: pozycja każdego obiektu w pliku, dokładnie 20 bajtów na wpis
        var xref = pdf.Position;
        Write(pdf, string.Create(CultureInfo.InvariantCulture, $"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n"));
        foreach (var offset in offsets)
        {
            Write(pdf, string.Create(CultureInfo.InvariantCulture, $"{offset:D10} 00000 n \n"));
        }

        Write(pdf, string.Create(CultureInfo.InvariantCulture, $"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n"));
        return pdf.ToArray();
    }

    /// <summary>Tekst jako bajty napisu PDF: polskie litery na własne kody, nawiasy i ukośnik z ukośnikiem.</summary>
    internal static byte[] Encode(string text)
    {
        var bytes = new List<byte>(text.Length + 8);
        foreach (var ch in text)
        {
            byte code;
            var extra = ExtraLetters.IndexOf(ch, StringComparison.Ordinal);
            if (extra >= 0)
            {
                code = (byte)(FirstExtraCode + extra);
            }
            else if (ch == 'ó')
            {
                code = 0xF3;
            }
            else if (ch == 'Ó')
            {
                code = 0xD3;
            }
            else if (ch >= ' ' && ch < 127)
            {
                code = (byte)ch;
            }
            else
            {
                // Znak spoza obsługiwanych (np. emoji w nazwisku), żeby PDF dalej był poprawny
                code = (byte)'?';
            }

            if (code == 0x28 || code == 0x29 || code == 0x5C)
            {
                bytes.Add(0x5C);
            }

            bytes.Add(code);
        }

        return bytes.ToArray();
    }

    private static string Money(decimal amount, string currency) =>
        amount.ToString("0.00", CultureInfo.InvariantCulture).Replace('.', ',') + " " + currency;

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Date(DateOnly date) => date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);

    private static void Write(MemoryStream stream, string text) => stream.Write(Ascii(text));
}
