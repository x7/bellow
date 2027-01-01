using System.Net;

namespace Bellow.Core;

public static class Redirects {
    public static HttpRequestMessage? Next(HttpRequestMessage msg, HttpResponseMessage resp, string? authHeader = null) {
        var from = msg.RequestUri!;
        var to = Target(from, resp);
        if(to == null) {
            return null;
        }

        var method = NextMethod(msg.Method, resp.StatusCode);
        var keepBody = method == msg.Method;
        var next = new HttpRequestMessage(method, to) { Content = keepBody ? msg.Content : null };
        foreach(var h in msg.Headers.NonValidated) {
            var login = Is(h.Key, "Authorization") || Is(h.Key, "Cookie") || Is(h.Key, authHeader);
            var drop = login && !SameSite(from, to) || Is(h.Key, "Transfer-Encoding") && !keepBody;
            if(!drop) {
                next.Headers.TryAddWithoutValidation(h.Key, h.Value);
            }
        }

        return next;
    }

    static bool Is(string key, string? name) => key.Equals(name, StringComparison.OrdinalIgnoreCase);

    static Uri? Target(Uri from, HttpResponseMessage resp) {
        var loc = resp.Headers.Location;
        if((int)resp.StatusCode is not (300 or 301 or 302 or 303 or 307 or 308) || loc == null) {
            return null;
        }

        if(!Uri.TryCreate(from, loc, out var to)) {
            return null;
        }

        if(to.Scheme != Uri.UriSchemeHttps && (to.Scheme != Uri.UriSchemeHttp || from.Scheme == Uri.UriSchemeHttps)) {
            return null;
        }

        if(from.Fragment.Length > 0 && to.Fragment.Length == 0) {
            to = new UriBuilder(to) { Fragment = from.Fragment }.Uri;
        }

        return to;
    }

    static HttpMethod NextMethod(HttpMethod method, HttpStatusCode status) {
        if(status == HttpStatusCode.SeeOther) {
            return method == HttpMethod.Head ? method : HttpMethod.Get;
        }

        return (int)status < 303 && method == HttpMethod.Post ? HttpMethod.Get : method;
    }

    static bool SameSite(Uri from, Uri to) {
        if(!from.IdnHost.Equals(to.IdnHost, StringComparison.OrdinalIgnoreCase)) {
            return false;
        }

        var upgrade = from.Scheme == Uri.UriSchemeHttp && to.Scheme == Uri.UriSchemeHttps && from.IsDefaultPort && to.IsDefaultPort;

        return upgrade || from.Scheme == to.Scheme && from.Port == to.Port;
    }
}
