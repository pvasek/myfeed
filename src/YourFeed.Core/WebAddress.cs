namespace YourFeed.Core;

public static class WebAddress
{
    /// <summary>Equal for addresses that certainly lead to the same place: scheme, www, port, fragment and trailing slash don't count.</summary>
    public static string Key(string address)
    {
        var uri = new Uri(address);
        var host = uri.IdnHost.ToLowerInvariant();
        if (host.StartsWith("www.", StringComparison.Ordinal)) host = host[4..];
        var port = uri.IsDefaultPort || uri.Port is 80 or 443 ? "" : ":" + uri.Port;
        return host + port + uri.AbsolutePath.TrimEnd('/') + uri.Query;
    }
}
