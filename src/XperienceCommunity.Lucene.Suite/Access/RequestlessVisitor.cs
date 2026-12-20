using System.Collections;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace XperienceCommunity.Lucene.Suite.Access;

/// <summary>Thrown when an access filter asks for something only a visitor's web request could tell.</summary>
/// <param name="value">What it asked for; never a visitor's data.</param>
internal sealed class UnknownValueException(string value) : InvalidOperationException($"An access filter asked for {value}, which is not known outside a visitor's request.")
{
    /// <summary>What the filter asked for.</summary>
    public string Value { get; } = value;
}

/// <summary>
/// An anonymous visitor without a web request, as while a document is indexed. Known are that nobody is signed in, that there are no cookies, and
/// the website channel when given. Every other value of a request throws instead of being empty: a filter would take an empty one for an answer and
/// could open.
/// </summary>
/// <param name="websiteChannelName">Code name of the website channel of the indexed page; null when it has none.</param>
internal sealed class RequestlessVisitor(string? websiteChannelName)
{
    private UnknownValueException? asked;

    /// <summary>Code name of the visitor's website channel, or null when it is not known.</summary>
    public string? WebsiteChannelName { get; } = string.IsNullOrEmpty(websiteChannelName) ? null : websiteChannelName;

    /// <summary>Notes that an unknown value was asked for.</summary>
    /// <param name="value">The value, in words.</param>
    /// <returns>The exception to throw.</returns>
    public UnknownValueException Unknown(string value) => asked ??= new UnknownValueException(value);

    /// <summary>Throws when an unknown value was asked for since the last <see cref="Forget"/>, also when the filter caught the exception.</summary>
    /// <exception cref="UnknownValueException">When one was.</exception>
    public void ThrowIfAsked()
    {
        if (asked is not null)
        {
            throw asked;
        }
    }

    /// <summary>Forgets what was asked for.</summary>
    public void Forget() => asked = null;

    /// <summary>Creates the visitor's request.</summary>
    /// <param name="services">The request's services.</param>
    /// <param name="items">The request's items; an unknown one throws only after <see cref="RequestItems.Complete"/> is set.</param>
    /// <returns>The request.</returns>
    public HttpContext CreateContext(IServiceProvider services, out RequestItems items)
    {
        var context = new DefaultHttpContext { RequestServices = services };
        var request = new UnknownRequest(this);
        context.Features.Set<IHttpRequestFeature>(request);
        context.Features.Set<IHttpConnectionFeature>(request);
        context.Features.Set<IRouteValuesFeature>(request);
        context.Features.Set<IEndpointFeature>(request);
        context.Items = items = new RequestItems(this);
        return context;
    }

    /// <summary>The fields of an index that cannot be read now: asking for one that is not known to exist throws, since the index may hold it.</summary>
    /// <param name="known">The fields known to exist.</param>
    /// <returns>The fields.</returns>
    public IReadOnlySet<string> Fields(IReadOnlySet<string> known) => new IncompleteFields(this, known);

    /// <summary>Request items: those set in the request, and an exception for any other.</summary>
    /// <param name="visitor">The visitor.</param>
    internal sealed class RequestItems(RequestlessVisitor visitor) : Dictionary<object, object?>, IDictionary<object, object?>
    {
        private const string AnyItem = "an item of the web request";

        /// <summary>Whether everything known is set, so that a missing item is an unknown one.</summary>
        public bool Complete { get; set; }

        /// <inheritdoc/>
        object? IDictionary<object, object?>.this[object key]
        {
            get => Known(key) ? this[key] : null;
            set => this[key] = value;
        }

        /// <inheritdoc/>
        bool IDictionary<object, object?>.ContainsKey(object key) => Known(key);

        /// <inheritdoc/>
        bool IDictionary<object, object?>.TryGetValue(object key, out object? value)
        {
            value = null;
            return Known(key) && TryGetValue(key, out value);
        }

        /// <inheritdoc/>
        IEnumerator<KeyValuePair<object, object?>> IEnumerable<KeyValuePair<object, object?>>.GetEnumerator() => throw visitor.Unknown(AnyItem);

        /// <inheritdoc/>
        IEnumerator IEnumerable.GetEnumerator() => throw visitor.Unknown(AnyItem);

        /// <summary>Whether the item is set.</summary>
        /// <param name="key">The item.</param>
        /// <returns>False only before <see cref="Complete"/> is set; throws for a missing item afterwards.</returns>
        private bool Known(object key) => ContainsKey(key) || (Complete ? throw visitor.Unknown(
            key is AnonymousVisitor.ChannelKey ? "the website channel" : AnyItem) : false);
    }

    /// <summary>Request headers: no cookies and no authorization, and an exception for any other.</summary>
    /// <param name="visitor">The visitor.</param>
    private sealed class RequestHeaders(RequestlessVisitor visitor) : HeaderDictionary, IHeaderDictionary
    {
        /// <inheritdoc/>
        StringValues IHeaderDictionary.this[string key]
        {
            get => Known(key) ? this[key] : StringValues.Empty;
            set => this[key] = value;
        }

        /// <inheritdoc/>
        StringValues IDictionary<string, StringValues>.this[string key]
        {
            get => Known(key) ? this[key] : StringValues.Empty;
            set => this[key] = value;
        }

        /// <inheritdoc/>
        bool IDictionary<string, StringValues>.ContainsKey(string key) => Known(key);

        /// <inheritdoc/>
        bool IDictionary<string, StringValues>.TryGetValue(string key, out StringValues value)
        {
            value = StringValues.Empty;
            return Known(key) && TryGetValue(key, out value);
        }

        /// <inheritdoc/>
        IEnumerator<KeyValuePair<string, StringValues>> IEnumerable<KeyValuePair<string, StringValues>>.GetEnumerator() => throw visitor.Unknown("the request headers");

        /// <inheritdoc/>
        IEnumerator IEnumerable.GetEnumerator() => throw visitor.Unknown("the request headers");

        /// <summary>Whether the header is set.</summary>
        /// <param name="key">The header's name.</param>
        /// <returns>False for the headers a visitor who is not signed in lacks; throws for any other that is missing.</returns>
        private bool Known(string key) => ContainsKey(key)
            || (key.Equals(HeaderNames.Cookie, StringComparison.OrdinalIgnoreCase) || key.Equals(HeaderNames.Authorization, StringComparison.OrdinalIgnoreCase)
                ? false
                : throw visitor.Unknown(key.Equals(HeaderNames.Host, StringComparison.OrdinalIgnoreCase) ? "the host" : "a request header"));
    }

    /// <summary>What ASP.NET Core builds a request from; everything except its headers throws when read.</summary>
    /// <param name="visitor">The visitor.</param>
    private sealed class UnknownRequest(RequestlessVisitor visitor) : IHttpRequestFeature, IHttpConnectionFeature, IRouteValuesFeature, IEndpointFeature
    {
        /// <inheritdoc/>
        public string Protocol { get => throw visitor.Unknown("the protocol"); set => throw new NotSupportedException(); }

        /// <inheritdoc/>
        public string Scheme { get => throw visitor.Unknown("the scheme"); set => throw new NotSupportedException(); }

        /// <inheritdoc/>
        public string Method { get => throw visitor.Unknown("the request method"); set => throw new NotSupportedException(); }

        /// <inheritdoc/>
        public string PathBase { get => throw visitor.Unknown("the path"); set => throw new NotSupportedException(); }

        /// <inheritdoc/>
        public string Path { get => throw visitor.Unknown("the path"); set => throw new NotSupportedException(); }

        /// <inheritdoc/>
        public string QueryString { get => throw visitor.Unknown("the query string"); set => throw new NotSupportedException(); }

        /// <inheritdoc/>
        public string RawTarget { get => throw visitor.Unknown("the path"); set => throw new NotSupportedException(); }

        /// <inheritdoc/>
        public IHeaderDictionary Headers { get; set; } = new RequestHeaders(visitor);

        /// <inheritdoc/>
        public Stream Body { get => throw visitor.Unknown("the request body"); set => throw new NotSupportedException(); }

        /// <inheritdoc/>
        public string ConnectionId { get => throw visitor.Unknown("the connection"); set => throw new NotSupportedException(); }

        /// <inheritdoc/>
        public System.Net.IPAddress? RemoteIpAddress { get => throw visitor.Unknown("the IP address"); set => throw new NotSupportedException(); }

        /// <inheritdoc/>
        public System.Net.IPAddress? LocalIpAddress { get => throw visitor.Unknown("the IP address"); set => throw new NotSupportedException(); }

        /// <inheritdoc/>
        public int RemotePort { get => throw visitor.Unknown("the port"); set => throw new NotSupportedException(); }

        /// <inheritdoc/>
        public int LocalPort { get => throw visitor.Unknown("the port"); set => throw new NotSupportedException(); }

        /// <inheritdoc/>
        public Microsoft.AspNetCore.Routing.RouteValueDictionary RouteValues { get => throw visitor.Unknown("the route values"); set => throw new NotSupportedException(); }

        /// <inheritdoc/>
        public Endpoint? Endpoint { get => throw visitor.Unknown("the endpoint"); set => throw new NotSupportedException(); }
    }

    /// <summary>Fields of which only some are known.</summary>
    /// <param name="visitor">The visitor.</param>
    /// <param name="known">The known ones.</param>
    private sealed class IncompleteFields(RequestlessVisitor visitor, IReadOnlySet<string> known) : IReadOnlySet<string>
    {
        /// <inheritdoc/>
        public int Count => throw Missing();

        /// <inheritdoc/>
        public bool Contains(string item) => known.Contains(item) ? true : throw Missing();

        /// <summary>The known fields, then an exception, so code that looks for another one does not conclude that it is missing.</summary>
        /// <returns>The fields.</returns>
        public IEnumerator<string> GetEnumerator()
        {
            foreach (string field in known)
            {
                yield return field;
            }

            throw Missing();
        }

        /// <inheritdoc/>
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        /// <inheritdoc/>
        public bool IsProperSubsetOf(IEnumerable<string> other) => throw Missing();

        /// <inheritdoc/>
        public bool IsProperSupersetOf(IEnumerable<string> other) => throw Missing();

        /// <inheritdoc/>
        public bool IsSubsetOf(IEnumerable<string> other) => throw Missing();

        /// <inheritdoc/>
        public bool IsSupersetOf(IEnumerable<string> other) => known.IsSupersetOf(other) ? true : throw Missing();

        /// <inheritdoc/>
        public bool Overlaps(IEnumerable<string> other) => known.Overlaps(other) ? true : throw Missing();

        /// <inheritdoc/>
        public bool SetEquals(IEnumerable<string> other) => throw Missing();

        /// <summary>Notes that a field was asked for that may exist.</summary>
        /// <returns>The exception to throw.</returns>
        private UnknownValueException Missing() => visitor.Unknown("a field that other documents of the index may have, while the index is being built");
    }
}
