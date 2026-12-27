namespace MyFeed.Web;

/// <summary>Response headers, and refusal of changes that don't come from the app's own pages.</summary>
public static class Protection
{
    private const string Policy =
        "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; font-src 'self'; connect-src 'self'; " +
        "base-uri 'none'; form-action 'self'; frame-ancestors 'none'";

    public static void UseProtection(this WebApplication app) => app.Use(async (context, next) =>
    {
        var headers = context.Response.Headers;
        headers.ContentSecurityPolicy = Policy;
        headers.XContentTypeOptions = "nosniff";
        // Other sites learn nothing. Our own must get it: sign-in in Container Apps answers a POST without a Referer with an empty 403.
        headers["Referrer-Policy"] = "same-origin";
        // Otherwise a browser may show its kept copy of a page to someone who was removed. Pictures say otherwise themselves.
        headers.CacheControl = "no-cache";

        if (!IsRead(context.Request.Method) && !IsSameOrigin(context.Request))
        {
            app.Logger.LogWarning("Refused a change that didn't come from the app's own pages. Origin: {Origin}, Host: {Host}, Sec-Fetch-Site: {Site}",
                context.Request.Headers.Origin, context.Request.Host.Value, context.Request.Headers["Sec-Fetch-Site"]);
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        await next();
    });

    private static bool IsRead(string method) => HttpMethods.IsGet(method) || HttpMethods.IsHead(method);

    private static bool IsSameOrigin(HttpRequest request)
    {
        // Browsers say this themselves and no page can change it. It holds behind a proxy too, where Host may be the proxy's own.
        var site = request.Headers["Sec-Fetch-Site"].ToString();
        if (site != "") return site == "same-origin";
        // Older browsers don't send it. Behind the platform's proxy the scheme isn't ours, so only host and port are compared.
        return Uri.TryCreate(request.Headers.Origin, UriKind.Absolute, out var origin)
            && origin.Scheme is ("http" or "https")
            && string.Equals(origin.Authority, request.Host.Value, StringComparison.OrdinalIgnoreCase);
    }
}
