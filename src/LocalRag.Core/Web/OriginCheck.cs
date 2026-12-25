namespace LocalRag.Core.Web;

/// <summary>
/// A small defence for a server on localhost. A web page on ANOTHER site can make the browser send a POST to
/// http://localhost:5058. Browsers say where such a request came from in the Origin header, so we refuse an Origin that
/// is not this server. A request with no Origin (curl, a script) is allowed: it did not come from a web page.
/// This does not protect against DNS rebinding, and it is not a login.
/// </summary>
public static class OriginCheck
{
    /// <param name="origin">The Origin header, or null if there is none.</param>
    /// <param name="host">The Host header of this request, for example "localhost:5058".</param>
    public static bool IsAllowed(string? origin, string host)
    {
        if (string.IsNullOrEmpty(origin))
        {
            return true;
        }
        // "null" (a sandboxed page) and anything that is not a web address are not this server.
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return false;
        }
        return string.Equals(uri.Authority, host, StringComparison.OrdinalIgnoreCase);
    }
}
