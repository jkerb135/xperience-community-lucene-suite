using Microsoft.AspNetCore.Http;

using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Widgets.Search;

/// <summary>Reads a hit's stored fields and turns stored URLs into links a browser may follow.</summary>
internal static class SuiteHitFields
{
    /// <summary>The stored field read for a hit's title unless another is given; the default of the results component and the search endpoint.</summary>
    internal const string DefaultTitleField = "Title";

    /// <summary>
    /// Keeps only site paths and http(s) URLs; <c>//host</c> and <c>/\host</c> are other sites in browsers, and a value with a space or control
    /// character anywhere is refused.
    /// </summary>
    /// <param name="value">The URL, already resolved from Kentico's <c>~/</c> form; null or blank gives no link.</param>
    /// <param name="request">The request, for the host that makes an absolute URL same-site.</param>
    /// <returns>The link (null when missing or unsafe) and whether it stays on this site.</returns>
    internal static (string? Href, bool SameSite) SafeLink(string? value, HttpRequest request)
    {
        // Browsers trim leading and trailing spaces and control characters and drop tabs and newlines inside a URL, so "/\t/host" and
        // " //host" become the protocol-relative "//host". A space inside a path is harmless and kept.
        if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl) || value[0] == ' ' || value[^1] == ' ')
        {
            return (null, false);
        }

        if (value.StartsWith('/'))
        {
            return value.Length > 1 && value[1] is '/' or '\\' ? (null, false) : (value, true);
        }

        return Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? (uri.AbsoluteUri, string.Equals(uri.Authority, request.Host.Value, StringComparison.OrdinalIgnoreCase))
            : (null, false);
    }

    /// <summary>The first non-blank value of a stored field.</summary>
    /// <param name="hit">The hit.</param>
    /// <param name="field">The stored field name.</param>
    /// <returns>The value, or null when the hit has no non-blank value for the field.</returns>
    internal static string? First(SuiteSearchHit hit, string field) =>
        hit.Fields.TryGetValue(field, out var values) ? values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) : null;
}
