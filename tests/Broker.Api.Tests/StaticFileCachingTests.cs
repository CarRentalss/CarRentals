using Broker.Api.Middleware;

namespace Broker.Api.Tests;

public class StaticFileCachingTests
{
    [Theory]
    [InlineData("/assets/index-abc123.js", "index-abc123.js", StaticFileCaching.Immutable)]
    [InlineData("/", "index.html", StaticFileCaching.Revalidate)]
    [InlineData("/favicon.svg", "favicon.svg", StaticFileCaching.Revalidate)]
    // Plik ze starej wersji: serwer oddaje index.html, więc przeglądarka nie może go zapamiętać na rok
    [InlineData("/assets/index-stary.js", "index.html", StaticFileCaching.Revalidate)]
    public void CacheControlFor_DependsOnPathAndFile(string path, string fileName, string expected)
    {
        Assert.Equal(expected, StaticFileCaching.CacheControlFor(path, fileName));
    }
}
