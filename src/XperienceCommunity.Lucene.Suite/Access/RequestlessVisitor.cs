using System.Collections;
using System.Security.Cryptography.X509Certificates;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Localization;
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
/// An anonymous visitor without a request of their own, as while a document is indexed or for text sent to an AI service. Known are that nobody is
/// signed in, that there are no cookies, and what is given: the website channel, the scheme and the host. Every other value of a request throws
/// instead of being empty: a filter would take an empty one for an answer and could open.
/// </summary>
/// <param name="websiteChannelName">Code name of the visitor's website channel, to be looked up; null or empty when it is not known.</param>
internal sealed class RequestlessVisitor(string? websiteChannelName)
{
    private UnknownValueException? asked;

    /// <summary>A visitor of the current request's site: its website channel, when it has one, its scheme and its host.</summary>
    /// <param name="channel">The request's website channel, or null when it has none.</param>
    /// <param name="scheme">The request's scheme.</param>
    /// <param name="host">The request's host.</param>
    public RequestlessVisitor(WebsiteChannel? channel, string scheme, HostString host)
        : this(channel?.Name) => (Channel, Scheme, Host) = (channel, scheme, host);

    /// <summary>Code name of the visitor's website channel, or null when it is not known.</summary>
    public string? WebsiteChannelName { get; } = string.IsNullOrEmpty(websiteChannelName) ? null : websiteChannelName;

    /// <summary>The visitor's website channel when it is known without a lookup.</summary>
    public WebsiteChannel? Channel { get; }

    /// <summary>The scheme, or null when it is not known.</summary>
    public string? Scheme { get; }

    /// <summary>The host; empty when it is not known.</summary>
    public HostString Host { get; }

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
        context.Features.Set<ISessionFeature>(request);
        context.Features.Set<ITlsConnectionFeature>(request);
        context.Features.Set<IRequestCultureFeature>(request);
        context.Items = items = new RequestItems(this);
        return context;
    }

    /// <summary>
    /// The fields a document being indexed is known to share with its index. Asking for another throws, since only a search knows what all
    /// documents of the index together hold.
    /// </summary>
    /// <param name="known">The fields known to exist.</param>
    /// <returns>The fields.</returns>
    public IReadOnlySet<string> Fields(IReadOnlySet<string> known) => new IncompleteFields(this, known);

    /// <summary>
    /// Entries of which only those set here are known; asking for another, or for all of them, throws. Not derived from a dictionary, whose own
    /// members would answer that nothing is there.
    /// </summary>
    /// <param name="visitor">The visitor.</param>
    /// <param name="entries">What the entries are, in words.</param>
    /// <param name="comparer">Compares keys.</param>
    internal abstract class UnknownEntries<TKey, TValue>(RequestlessVisitor visitor, string entries, IEqualityComparer<TKey> comparer) : IDictionary<TKey, TValue>
        where TKey : notnull
    {
        private readonly Dictionary<TKey, TValue> known = new(comparer);

        /// <inheritdoc/>
        public int Count => throw visitor.Unknown(entries);

        /// <inheritdoc/>
        public bool IsReadOnly => false;

        /// <inheritdoc/>
        public ICollection<TKey> Keys => throw visitor.Unknown(entries);

        /// <inheritdoc/>
        public ICollection<TValue> Values => throw visitor.Unknown(entries);

        /// <summary>An entry; the default value when it is known to be missing.</summary>
        /// <param name="key">The entry's key.</param>
        public TValue this[TKey key]
        {
            get => TryGetValue(key, out var value) ? value : default!;
            set => known[key] = value;
        }

        /// <inheritdoc/>
        public bool ContainsKey(TKey key) => TryGetValue(key, out _);

        /// <inheritdoc/>
        public bool TryGetValue(TKey key, out TValue value) =>
            known.TryGetValue(key, out value!) || (IsMissing(key) ? false : throw visitor.Unknown(Name(key)));

        /// <inheritdoc/>
        public bool Contains(KeyValuePair<TKey, TValue> item) => TryGetValue(item.Key, out var value) && EqualityComparer<TValue>.Default.Equals(value, item.Value);

        /// <inheritdoc/>
        public void Add(TKey key, TValue value) => known.Add(key, value);

        /// <inheritdoc/>
        public void Add(KeyValuePair<TKey, TValue> item) => known.Add(item.Key, item.Value);

        /// <inheritdoc/>
        public bool Remove(TKey key) => TryGetValue(key, out _) && known.Remove(key);

        /// <inheritdoc/>
        public bool Remove(KeyValuePair<TKey, TValue> item) => Contains(item) && known.Remove(item.Key);

        /// <inheritdoc/>
        public void Clear() => known.Clear();

        /// <inheritdoc/>
        public void CopyTo(KeyValuePair<TKey, TValue>[] array, int arrayIndex) => throw visitor.Unknown(entries);

        /// <inheritdoc/>
        public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator() => throw visitor.Unknown(entries);

        /// <inheritdoc/>
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        /// <summary>Notes that an unknown value was asked for.</summary>
        /// <param name="value">The value, in words.</param>
        /// <returns>The exception to throw.</returns>
        protected UnknownValueException Unknown(string value) => visitor.Unknown(value);

        /// <summary>Whether an entry that is not set is known to be missing, rather than unknown.</summary>
        /// <param name="key">The entry's key.</param>
        /// <returns>True when a visitor who is not signed in has none.</returns>
        protected abstract bool IsMissing(TKey key);

        /// <summary>What an unknown entry is called in the log.</summary>
        /// <param name="key">The entry's key.</param>
        /// <returns>Words that hold nothing of the key.</returns>
        protected abstract string Name(TKey key);
    }

    /// <summary>Request items.</summary>
    /// <param name="visitor">The visitor.</param>
    internal sealed class RequestItems(RequestlessVisitor visitor)
        : UnknownEntries<object, object?>(visitor, "an item of the web request", EqualityComparer<object>.Default)
    {
        /// <summary>Where Kentico keeps its own view of the request, which it creates when missing: reading the current user needs it.</summary>
        private const string KenticoRequestKey = "Kentico_HttpContextRetrieverImpl";

        /// <summary>Whether everything known is set, so that a missing item is an unknown one.</summary>
        public bool Complete { get; set; }

        /// <inheritdoc/>
        protected override bool IsMissing(object key) => !Complete || key is KenticoRequestKey;

        /// <inheritdoc/>
        protected override string Name(object key) => key is AnonymousVisitor.ChannelKey ? "the website channel" : "an item of the web request";
    }

    /// <summary>Request headers: no cookies and no authorization.</summary>
    /// <param name="visitor">The visitor.</param>
    private sealed class RequestHeaders(RequestlessVisitor visitor)
        : UnknownEntries<string, StringValues>(visitor, "the request headers", StringComparer.OrdinalIgnoreCase), IHeaderDictionary
    {
        /// <inheritdoc/>
        public long? ContentLength { get => throw Unknown("a request header"); set => throw new NotSupportedException(); }

        /// <inheritdoc/>
        protected override bool IsMissing(string key) =>
            key.Equals(HeaderNames.Cookie, StringComparison.OrdinalIgnoreCase) || key.Equals(HeaderNames.Authorization, StringComparison.OrdinalIgnoreCase);

        /// <inheritdoc/>
        protected override string Name(string key) => key.Equals(HeaderNames.Host, StringComparison.OrdinalIgnoreCase) ? "the host" : "a request header";
    }

    /// <summary>What ASP.NET Core builds a request from; everything except its headers throws when read.</summary>
    /// <param name="visitor">The visitor.</param>
    private sealed class UnknownRequest(RequestlessVisitor visitor) : IHttpRequestFeature, IHttpConnectionFeature, IRouteValuesFeature, IEndpointFeature,
        ISessionFeature, ITlsConnectionFeature, IRequestCultureFeature
    {
        /// <inheritdoc/>
        public string Protocol { get => throw visitor.Unknown("the protocol"); set => throw new NotSupportedException(); }

        /// <inheritdoc/>
        public string Scheme { get => visitor.Scheme ?? throw visitor.Unknown("the scheme"); set => throw new NotSupportedException(); }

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
        public IHeaderDictionary Headers { get; set; } = visitor.Host.HasValue
            ? new RequestHeaders(visitor) { [HeaderNames.Host] = visitor.Host.ToUriComponent() }
            : new RequestHeaders(visitor);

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

        /// <inheritdoc/>
        public ISession Session { get => throw visitor.Unknown("the session"); set => throw new NotSupportedException(); }

        /// <inheritdoc/>
        public X509Certificate2? ClientCertificate { get => throw visitor.Unknown("the client certificate"); set => throw new NotSupportedException(); }

        /// <inheritdoc/>
        public Task<X509Certificate2?> GetClientCertificateAsync(CancellationToken cancellationToken) => throw visitor.Unknown("the client certificate");

        /// <inheritdoc/>
        public RequestCulture RequestCulture => throw visitor.Unknown("the request's culture");

        /// <inheritdoc/>
        public IRequestCultureProvider? Provider => throw visitor.Unknown("the request's culture");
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
        private UnknownValueException Missing() => visitor.Unknown("a field this document's class does not declare, which other documents of the index may have");
    }
}
