using System.ComponentModel.DataAnnotations;

namespace Broker.Api.Options;

/// <summary>Cache katalogu aut. Wymaganie: katalog można trzymać najwyżej 30 minut.</summary>
public sealed class CatalogOptions
{
    public const string SectionName = "Catalog";

    /// <summary>Jak długo katalog może leżeć w cache. Zwykle jest świeższy, bo proces w tle podmienia go co RefreshMinutes.</summary>
    [Range(1, 30)]
    public int CacheMinutes { get; set; } = 30;

    /// <summary>Czy proces w tle ma odświeżać katalog, zanim wygaśnie. Wtedy użytkownik nie czeka na wypożyczalnie.</summary>
    public bool WarmupEnabled { get; set; } = true;

    /// <summary>Co ile minut proces w tle pobiera katalog od nowa.</summary>
    [Range(1, 30)]
    public int RefreshMinutes { get; set; } = 8;

    /// <summary>
    /// Ile sekund nie pytamy wypożyczalni, która przed chwilą nie odpowiedziała. Bez tego każde wejście na listę
    /// czekało pełne 15 s, dopóki wypożyczalnia nie wstała. 0 wyłącza przerwę.
    /// </summary>
    [Range(0, 300)]
    public int RetryAfterFailureSeconds { get; set; } = 30;
}

/// <summary>Sprzątanie starych wycen w tle (część punktu "clear data").</summary>
public sealed class QuoteCleanupOptions
{
    public const string SectionName = "Quotes";

    public bool CleanupEnabled { get; set; } = true;

    [Range(1, 1440)]
    public int CleanupIntervalMinutes { get; set; } = 10;

    /// <summary>Ile godzin po wygaśnięciu trzymamy ofertę.</summary>
    [Range(1, 24 * 30)]
    public int RetentionHours { get; set; } = 24;
}

/// <summary>Sprawdzanie w tle wniosków o wynajem, które czekają na wypożyczalnię.</summary>
public sealed class PendingRentalOptions
{
    public const string SectionName = "Rentals";

    public bool PendingCheckEnabled { get; set; } = true;

    [Range(5, 600)]
    public int PendingCheckSeconds { get; set; } = 20;
}

/// <summary>Ustawienia logowania. DevLogin działa tylko w Development i tylko gdy nie ma Entra.</summary>
public sealed class BrokerAuthOptions
{
    public const string SectionName = "Auth";

    public bool UseDevLogin { get; set; }
}
