namespace Latch.Core.Config;

/// <summary>
/// Telemetry may use the compiled default URL, or HTTP only when the host is actually loopback.
/// A config file must not redirect the POST to an arbitrary https host.
/// </summary>
public static class TelemetryEndpointPolicy
{
    public static string Resolve(string? configured, string? defaultEndpoint)
    {
        var fallback = (defaultEndpoint ?? "").Trim();
        var candidate = string.IsNullOrWhiteSpace(configured) ? fallback : configured.Trim();
        if (IsAllowed(candidate, fallback))
        {
            return candidate;
        }

        return IsAllowed(fallback, fallback) ? fallback : "";
    }

    public static bool IsAllowed(string endpoint, string defaultEndpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint)
            || !Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(defaultEndpoint)
            && Uri.TryCreate(defaultEndpoint.Trim(), UriKind.Absolute, out var builtin)
            && Uri.Compare(uri, builtin, UriComponents.AbsoluteUri, UriFormat.SafeUnescaped, StringComparison.OrdinalIgnoreCase) == 0)
        {
            return true;
        }

        if (!uri.IsLoopback || !string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase)
               || string.Equals(uri.Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase);
    }

    public static string? ForgetUrlFromEventUrl(string eventEndpoint)
    {
        if (string.IsNullOrWhiteSpace(eventEndpoint)
            || !Uri.TryCreate(eventEndpoint.Trim(), UriKind.Absolute, out var uri))
        {
            return null;
        }

        var path = uri.AbsolutePath.TrimEnd('/');
        if (!path.EndsWith("/v1/event", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var builder = new UriBuilder(uri)
        {
            Path = path[..^"/v1/event".Length] + "/v1/forget",
        };
        return builder.Uri.AbsoluteUri;
    }

    public static bool IsAllowedForget(string forgetEndpoint, string defaultEventEndpoint)
    {
        var expected = ForgetUrlFromEventUrl(defaultEventEndpoint);
        if (expected is not null
            && Uri.TryCreate(forgetEndpoint.Trim(), UriKind.Absolute, out var forgetUri)
            && Uri.TryCreate(expected, UriKind.Absolute, out var builtinForget)
            && Uri.Compare(forgetUri, builtinForget, UriComponents.AbsoluteUri, UriFormat.SafeUnescaped, StringComparison.OrdinalIgnoreCase) == 0)
        {
            return true;
        }

        return IsAllowed(forgetEndpoint, "")
               && forgetEndpoint.TrimEnd('/').EndsWith("/v1/forget", StringComparison.OrdinalIgnoreCase);
    }

    public static bool ShouldSendIngestToken(string endpoint, string defaultEndpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint)
            || string.IsNullOrWhiteSpace(defaultEndpoint)
            || !Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out var uri)
            || !Uri.TryCreate(defaultEndpoint.Trim(), UriKind.Absolute, out var builtin))
        {
            return false;
        }

        return string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
               && Uri.Compare(uri, builtin, UriComponents.AbsoluteUri, UriFormat.SafeUnescaped, StringComparison.OrdinalIgnoreCase) == 0;
    }
}
