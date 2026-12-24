namespace CarRental.Api.Domain;

/// <summary>
/// Wniosek o wynajem złożony przez brokera na podstawie oferty.
/// Przejścia statusów: z Pending do Confirmed albo Rejected, z Confirmed do ReturnRequested, a potem do Completed.
/// Mapowanie do bazy: Data/Configurations/RentalConfiguration.cs.
/// </summary>
public class Rental
{
    public Guid Id { get; set; }
    public Guid OfferId { get; set; }
    public Offer Offer { get; set; } = null!;
    public int CarId { get; set; }
    public Car Car { get; set; } = null!;

    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }

    /// <summary>Cena z oferty, a po wcześniejszym zwrocie cena za faktyczne dni (cena z oferty zostaje w Offer.TotalPrice).</summary>
    public decimal TotalPrice { get; set; }

    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;

    public RentalStatus Status { get; set; } = RentalStatus.Pending;

    /// <summary>Powód odrzucenia, gdy Status = Rejected.</summary>
    public string? Reason { get; set; }

    public string BrokerName { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    // Zwrot
    public DateTime? ReturnRequestedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public string? CompletedBy { get; set; }
    public string? ReturnNote { get; set; }
    public string? AttachmentKey { get; set; }
    public string? AttachmentContentType { get; set; }
    public string? AttachmentFileName { get; set; }

    // Faktura (wystawiana po potwierdzeniu zwrotu, plik PDF leży w magazynie plików)
    public string? InvoiceNumber { get; set; }
    public string? InvoiceKey { get; set; }
    public DateTime? InvoiceIssuedAtUtc { get; set; }

    /// <summary>Dni z umowy. Dzień końcowy to dzień oddania auta, więc 10.11 - 13.11 to 3 dni.</summary>
    public int PlannedDays => Math.Max(1, EndDate.DayNumber - StartDate.DayNumber);

    /// <summary>
    /// Dni do zapłaty. Po zgłoszeniu zwrotu liczymy faktyczne dni: co najmniej 1 i nie więcej niż w umowie.
    /// Liczy się dzień zgłoszenia zwrotu przez klienta, a nie dzień, w którym pracownik obejrzał auto.
    /// </summary>
    public int BilledDays => ReturnRequestedAtUtc is { } returnedAt
        ? Math.Clamp(DateOnly.FromDateTime(returnedAt).DayNumber - StartDate.DayNumber, 1, PlannedDays)
        : PlannedDays;

    /// <summary>Czy wynajem blokuje auto (czeka, potwierdzony albo w trakcie zwrotu).</summary>
    public bool BlocksCar => Status is RentalStatus.Pending or RentalStatus.Confirmed or RentalStatus.ReturnRequested;

    /// <summary>Zwrot można zgłosić tylko dla potwierdzonego wynajmu.</summary>
    public bool CanRequestReturn => Status == RentalStatus.Confirmed;

    /// <summary>Pracownik potwierdza zwrot dopiero po zgłoszeniu zwrotu przez klienta.</summary>
    public bool CanConfirmReturn => Status == RentalStatus.ReturnRequested;

    /// <summary>Czy podany e-mail to e-mail klienta z wniosku (bez względu na wielkość liter).</summary>
    public bool HasCustomerEmail(string email) =>
        string.Equals(Email, email.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Wynik procesu w tle: potwierdzenie, a gdy auta nie ma już we flocie, odrzucenie.</summary>
    public void Process(bool carIsActive, DateTime nowUtc) => Process(carIsActive, carIsFree: true, nowUtc);

    /// <summary>
    /// Wynik procesu w tle (Worker albo RentalConfirmationWorker): potwierdzenie albo odrzucenie,
    /// gdy auto wycofano z floty lub w tym terminie jest już inny wynajem.
    /// </summary>
    public void Process(bool carIsActive, bool carIsFree, DateTime nowUtc)
    {
        EnsureStatus(RentalStatus.Pending);

        if (!carIsActive)
        {
            Status = RentalStatus.Rejected;
            Reason = "Samochód został wycofany z floty.";
        }
        else if (!carIsFree)
        {
            Status = RentalStatus.Rejected;
            Reason = "Samochód jest już wynajęty w tym terminie.";
        }
        else
        {
            Status = RentalStatus.Confirmed;
        }

        UpdatedAtUtc = nowUtc;
    }

    /// <summary>Klient zgłasza zwrot (przez brokera). Od razu liczymy cenę za faktyczne dni, więc Offer musi być wczytane.</summary>
    public void RequestReturn(DateTime nowUtc)
    {
        EnsureStatus(RentalStatus.Confirmed);
        Status = RentalStatus.ReturnRequested;
        ReturnRequestedAtUtc = nowUtc;
        UpdatedAtUtc = nowUtc;
        SettlePrice();
    }

    /// <summary>Pracownik potwierdza zwrot: notatka o stanie auta i załącznik (zdjęcie albo PDF).</summary>
    public void CompleteReturn(string employeeName, string note, string attachmentKey, string contentType, string fileName, DateTime nowUtc)
    {
        EnsureStatus(RentalStatus.ReturnRequested);
        Status = RentalStatus.Completed;
        CompletedAtUtc = nowUtc;
        UpdatedAtUtc = nowUtc;
        CompletedBy = employeeName;
        ReturnNote = note.Trim();
        AttachmentKey = attachmentKey;
        AttachmentContentType = contentType;
        AttachmentFileName = fileName;

        // Zwroty zgłoszone, zanim weszło rozliczanie faktycznych dni, mają jeszcze pełną cenę
        SettlePrice();
    }

    /// <summary>Zapisuje numer faktury i klucz pliku PDF. Fakturę ma tylko zakończony wynajem.</summary>
    public void SetInvoice(string number, string key, DateTime nowUtc)
    {
        EnsureStatus(RentalStatus.Completed);
        InvoiceNumber = number;
        InvoiceKey = key;
        InvoiceIssuedAtUtc = nowUtc;
        UpdatedAtUtc = nowUtc;
    }

    // Cena za faktyczne dni przy wcześniejszym zwrocie. Zwrot w terminie albo po nim nie zmienia ceny z oferty.
    private void SettlePrice()
    {
        if (BilledDays < PlannedDays)
        {
            TotalPrice = (Offer.DailyPrice + Offer.DailyInsurancePrice) * BilledDays;
        }
    }

    // Serwis sprawdza status wcześniej i zwraca 409, więc wyjątek oznacza błąd w kodzie, a nie w żądaniu
    private void EnsureStatus(RentalStatus expected)
    {
        if (Status != expected)
        {
            throw new InvalidOperationException($"Niedozwolona zmiana statusu wynajmu {Id}: oczekiwano {expected}, jest {Status}.");
        }
    }
}
