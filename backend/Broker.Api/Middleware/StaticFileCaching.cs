using Microsoft.AspNetCore.StaticFiles;

namespace Broker.Api.Middleware;

/// <summary>
/// Cache przeglądarki dla plików Reacta. Pliki z /assets mają w nazwie skrót treści, więc nowa wersja to nowa nazwa
/// i mogą leżeć w cache rok. index.html przeglądarka sprawdza za każdym razem, żeby po wdrożeniu wziąć nowe pliki.
/// </summary>
public static class StaticFileCaching
{
    public const string Immutable = "public, max-age=31536000, immutable";
    public const string Revalidate = "no-cache";

    public static void SetCacheControl(StaticFileResponseContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.Context.Response.Headers.CacheControl = CacheControlFor(context.Context.Request.Path, context.File.Name);
    }

    /// <summary>Stary adres z /assets po wdrożeniu dostaje index.html, a tego nie wolno trzymać w cache.</summary>
    public static string CacheControlFor(PathString path, string fileName) =>
        path.StartsWithSegments("/assets") && !fileName.EndsWith(".html", StringComparison.OrdinalIgnoreCase)
            ? Immutable
            : Revalidate;
}
