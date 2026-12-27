using System.Diagnostics;

using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Documents;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Semantic;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Embeddings written at index time by <see cref="SuiteDocumentWriter{T}.WriteAsync"/>.</summary>
public sealed class SemanticIndexingTests
{
    // Bug: no vector is stored, it is stored unnormalized, or the call does not say it embeds a document.
    [Fact]
    public async Task WriteAsync_WithAGenerator_StoresTheUnitVector_OfADocument()
    {
        var embeddings = new FakeEmbeddings(_ => [3f, 4f]);
        var writer = new SuiteDocumentWriter<GuideDocument> { Embeddings = TestAccess.Embeddings(embeddings) };

        var document = await writer.WriteAsync(new GuideDocument { Title = "Sharpening", Body = "Hone the edge" }, Item(), TestAccess.For("Guides"));

        Assert.Equal([0.6f, 0.8f], StoredVector(document)!);
        Assert.Equal(SuiteEmbeddingPurpose.Document, Assert.Single(embeddings.Calls).Purpose);
    }

    // Bug: a writer without a generator, or a type with no semantic field, still asks for or stores a vector.
    [Fact]
    public async Task WriteAsync_StoresNoVector_WithoutAGeneratorOrSemanticFields()
    {
        var embeddings = new FakeEmbeddings(_ => [1f, 0f]);

        var withoutGenerator = await new SuiteDocumentWriter<GuideDocument>().WriteAsync(new GuideDocument { Title = "Sharpening" }, Item(), TestAccess.For("Guides"));
        var withoutSemantic = await new SuiteDocumentWriter<PlainDocument> { Embeddings = TestAccess.Embeddings(embeddings) }.WriteAsync(new PlainDocument { Title = "Mallet" }, Item(), TestAccess.For("Guides"));

        Assert.Null(withoutGenerator.GetField(SuiteEmbedding.FieldName));
        Assert.Null(withoutSemantic.GetField(SuiteEmbedding.FieldName));
        Assert.Empty(embeddings.Calls);
    }

    // Bug: the text of members-only or role-restricted documents (or a secured item written as visible to nobody) is sent to the provider by
    // default, the opt-in does not embed them, or public documents stop being embedded.
    [Theory]
    [InlineData("public", false, false, true)]
    [InlineData("members", false, false, false)]
    [InlineData("roles", false, false, false)]
    [InlineData("public", true, false, false)]
    [InlineData("members", false, true, true)]
    [InlineData("roles", false, true, true)]
    public async Task WriteAsync_EmbedsDocumentsOfVisitorsWhoAreNotSignedIn_AndSecuredOnesOnlyWhenOptedIn(
        string access, bool itemSecured, bool embedSecured, bool embedded)
    {
        var embeddings = new FakeEmbeddings(_ => [1f, 0f]);
        var writer = new SuiteDocumentWriter<GuideDocument> { Embeddings = TestAccess.Embeddings(embeddings, new SuiteSemanticOptions { EmbedSecuredDocuments = embedSecured }) };
        var document = new GuideDocument
        {
            Title = "Payroll",
            Access = access switch { "members" => SuiteAccess.Members, "roles" => SuiteAccess.Roles(["HR"]), _ => SuiteAccess.Public },
        };

        var written = await writer.WriteAsync(document, new IndexEventReusableItemModel(1, Guid.NewGuid(), "en", "Shop.GuidePage", "item", itemSecured, 1, 1), TestAccess.For("Guides"));

        Assert.Equal(embedded, written.GetField(SuiteEmbedding.FieldName) is not null);
        Assert.Equal(embedded, embeddings.Calls.Count > 0);
    }

    // Bug: a provider failure fails the item's indexing, logs every item, or logs the document's text.
    [Fact]
    public async Task WriteAsync_WhenTheGeneratorFails_WritesTheDocumentWithoutAVector_AndWarnsOnceWithoutText()
    {
        var logger = new RecordingLogger<SemanticIndexingTests>();
        var writer = new SuiteDocumentWriter<FailingDocument>
        {
            Embeddings = TestAccess.Embeddings(new FakeEmbeddings(text => throw new HttpRequestException($"model rejected '{text}'"))),
            Logger = logger,
        };
        var item = Item();

        var first = await writer.WriteAsync(new FailingDocument { Title = "Secret plans" }, item, TestAccess.For("Guides"));
        var second = await writer.WriteAsync(new FailingDocument { Title = "Other secret" }, Item(), TestAccess.For("Guides"));

        Assert.Equal("Secret plans", first.Get(nameof(FailingDocument.Title)));
        Assert.Null(first.GetField(SuiteEmbedding.FieldName));
        Assert.Null(second.GetField(SuiteEmbedding.FieldName));
        var (level, message) = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, level);
        Assert.Contains(item.ItemGuid.ToString(), message);
        Assert.DoesNotContain("ecret", message);
        Assert.Empty(logger.Exceptions);
    }

    // Bug: a provider that hangs stalls the rebuild on each document, or the timed-out document is not written.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WriteAsync_WhenTheGeneratorTakesLongerThanTheTimeout_WritesTheDocumentWithoutAVector(bool ignoresCancellation)
    {
        var writer = new SuiteDocumentWriter<GuideDocument>
        {
            Embeddings = TestAccess.Embeddings(
                new FakeEmbeddings(_ => [1f, 0f], delay: TimeSpan.FromSeconds(30), ignoreCancellation: ignoresCancellation),
                new SuiteSemanticOptions { DocumentTimeout = TimeSpan.FromMilliseconds(100) }),
        };
        var stopwatch = Stopwatch.StartNew();

        var document = await writer.WriteAsync(new GuideDocument { Title = "Sharpening" }, Item(), TestAccess.For("Guides"));

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"The writer waited {stopwatch.Elapsed} for the provider.");
        Assert.Equal("Sharpening", document.Get(nameof(GuideDocument.Title)));
        Assert.Null(document.GetField(SuiteEmbedding.FieldName));
    }

    // Bug: a canceled rebuild is swallowed as a provider failure and the document is written without its vector.
    [Fact]
    public async Task WriteAsync_WithACanceledToken_Throws()
    {
        var writer = new SuiteDocumentWriter<GuideDocument> { Embeddings = TestAccess.Embeddings(new FakeEmbeddings(_ => [1f])) };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            writer.WriteAsync(new GuideDocument { Title = "Sharpening" }, Item(), TestAccess.For("Guides"), new CancellationToken(canceled: true)));
    }

    // Bug: fields are embedded out of declaration order, blank values add empty paragraphs, or the cut splits a word.
    [Theory]
    [InlineData(2000, "Hone the edge\n\nSharpening\n\nsteel\n\nstone")]
    [InlineData(18, "Hone the edge")]
    [InlineData(4, "Hone")]
    [InlineData(3, "Hon")]
    public async Task EmbeddingInput_IsTheSemanticFieldsInDeclarationOrder_CutOnAWordBoundary(int max, string expected)
    {
        var embeddings = new FakeEmbeddings(_ => [1f]);
        var writer = new SuiteDocumentWriter<GuideDocument> { Embeddings = TestAccess.Embeddings(embeddings), MaxEmbeddingCharacters = max };

        await writer.WriteAsync(new GuideDocument { Body = " Hone the edge ", Title = "Sharpening", Brand = "Hart", Tags = ["steel", " ", "stone"] }, Item(), TestAccess.For("Guides"));

        Assert.Equal(expected, Assert.Single(embeddings.Calls).Text);
    }

    // Bug: rich text reaches the model with its tags, script content or entities, a markup-only value adds an empty paragraph, or the length
    // limit counts the markup, so less of the text is embedded.
    [Theory]
    [InlineData(2000, "Bowl gouge & handle\n\nSharp")]
    [InlineData(19, "Bowl gouge & handle")]
    public async Task EmbeddingInput_IsPlainText_CutOnItsOwnLength(int max, string expected)
    {
        var embeddings = new FakeEmbeddings(_ => [1f]);
        var writer = new SuiteDocumentWriter<GuideDocument> { Embeddings = TestAccess.Embeddings(embeddings), MaxEmbeddingCharacters = max };

        await writer.WriteAsync(new GuideDocument { Body = "<p>Bowl <strong>gouge</strong></p><script>x()</script> &amp; handle", Title = "Sharp", Tags = ["<br/>"] }, Item(), TestAccess.For("Guides"));

        Assert.Equal(expected, Assert.Single(embeddings.Calls).Text);
    }

    // Bug: a document declares the embedding field itself and its text overwrites or corrupts the stored vector.
    [Fact]
    public void EmbeddingFieldName_IsReserved() =>
        Assert.Contains("'LuceneSuiteEmbedding' is a field every document gets", SuiteDocumentMapBuilder.Build(typeof(ReservedEmbedding)).Error);

    /// <summary>The stored embedding of <paramref name="document"/>.</summary>
    internal static float[]? StoredVector(Document document) =>
        document.GetBinaryValue(SuiteEmbedding.FieldName) is { } bytes ? SuiteEmbedding.Decode(bytes.Bytes.AsSpan(bytes.Offset, bytes.Length)) : null;

    private static IndexEventReusableItemModel Item() => new(1, Guid.NewGuid(), "en", "Shop.GuidePage", "item", false, 1, 1);

    public sealed class GuideDocument : SuiteDocument
    {
        [SuiteTextField(Semantic = true)]
        public string? Body { get; set; }

        [SuiteTextField(Semantic = true)]
        public string? Title { get; set; }

        [SuiteKeywordField]
        public string? Brand { get; set; }

        [SuiteTextField(Semantic = true)]
        public string[] Tags { get; set; } = [];
    }

    public sealed class PlainDocument : SuiteDocument
    {
        public string? Title { get; set; }
    }

    public sealed class FailingDocument : SuiteDocument
    {
        [SuiteTextField(Semantic = true)]
        public string? Title { get; set; }
    }

    public sealed class ReservedEmbedding : SuiteDocument
    {
        [SuiteStoredField("LuceneSuiteEmbedding")]
        public string? Vector { get; set; }
    }
}

/// <summary>
/// An embedding generator that answers each text with the vector <paramref name="vectors"/> returns, and records the texts and purposes it was
/// called with. It stands in for the embedding provider, the semantic features' only I/O.
/// </summary>
/// <param name="vectors">The vector of a text; may throw to fail the call.</param>
/// <param name="delay">How long each call takes, honoring cancellation.</param>
/// <param name="model">The model id the generator reports in its metadata; null reports no metadata.</param>
/// <param name="ignoreCancellation">Whether the delay ignores cancellation, like a provider client without a timeout.</param>
internal sealed class FakeEmbeddings(Func<string, float[]> vectors, TimeSpan delay = default, string? model = null, bool ignoreCancellation = false)
    : IEmbeddingGenerator<string, Embedding<float>>
{
    private readonly Lock gate = new();

    /// <summary>The texts embedded, with the purpose each call carried.</summary>
    public List<(string Text, string? Purpose)> Calls { get; } = [];

    public async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var texts = values.ToList();
        lock (gate)
        {
            Calls.AddRange(texts.Select(text => (text, options?.AdditionalProperties?.GetValueOrDefault(SuiteEmbeddingPurpose.PropertyName) as string)));
        }

        if (delay > TimeSpan.Zero)
        {
            await Task.Delay(delay, ignoreCancellation ? CancellationToken.None : cancellationToken);
        }

        return [.. texts.Select(text => new Embedding<float>(vectors(text)))];
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        model is not null && serviceType == typeof(EmbeddingGeneratorMetadata) ? new EmbeddingGeneratorMetadata("fake", defaultModelId: model) : null;

    public void Dispose()
    {
    }
}
