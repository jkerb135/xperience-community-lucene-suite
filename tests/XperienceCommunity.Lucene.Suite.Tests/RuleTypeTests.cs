using System.Reflection;
using System.Reflection.Emit;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Tests;

[assembly: RegisterRuleCondition<RuleTypeTests.MinimumWordsCondition>("Tests.MinimumWords", "Minimum words", Description = "Long queries.", IconName = "xp-magnifier")]
[assembly: RegisterRuleCondition<RuleTypeTests.KnownWordCondition>("Tests.KnownWord", "Known word")]
[assembly: RegisterRuleAction<RuleTypeTests.PromoteAction>("Tests.Promote", "Promote")]

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class RuleTypeTests
{
    private static readonly Guid A = new("aaaaaaaa-0000-0000-0000-000000000000");
    private static readonly Guid B = new("bbbbbbbb-0000-0000-0000-000000000000");

    [Theory]
    [InlineData("  Coffee   GRINDER ", new[] { "coffee", "grinder" })]
    [InlineData("Straße\tÉCLAIR", new[] { "straße", "éclair" })]
    [InlineData(null, new string[0])]
    [InlineData("   ", new string[0])]
    public void ConditionContext_Words_AreWhatAnIsConditionMatches(string? query, string[] expected)
    {
        var context = new RuleConditionContext("articles", null, query, new Dictionary<string, IReadOnlyList<string>>(), new Lazy<IReadOnlySet<string>>(new HashSet<string>()), 1);
        var rule = new RuleDefinition(1, "articles", 1, Publication.Always,
            [new RuleQueryCondition(RuleAnchoring.Is, string.Join(' ', context.Words), [], null)], new RuleActions([], [A], [], null));

        var outcome = RuleEngine.Evaluate([rule], new RuleInput("articles", query, new Dictionary<string, IReadOnlyList<string>>(), new Lazy<IReadOnlySet<string>>(new HashSet<string>()), DateTime.UtcNow, new Lazy<bool>(() => false), new Lazy<IReadOnlySet<string>>(new HashSet<string>())));

        Assert.Equal(expected, context.Words);
        Assert.Equal([1], outcome.FiredRuleIds);
    }

    [Fact]
    public void ActionBuilder_RecordsValidCalls_InOrder()
    {
        var builder = new RuleActionBuilder();
        using var first = JsonDocument.Parse("""{"banner":"old"}""");
        using var second = JsonDocument.Parse("""{"banner":"sale"}""");

        builder.Boost("Brand", "Acme", 100).Pin(A, 1).Hide(B).Filter("Color", "red").Boost("Brand", "Other", -100).Pin(B, 300)
            .Filter("Size", "L").CustomData(first.RootElement).CustomData(second.RootElement);

        Assert.Equal([new RuleBoost("Brand", "Acme", 100), new RuleBoost("Brand", "Other", -100)], builder.Boosts);
        Assert.Equal([new RulePin(A, 1), new RulePin(B, 300)], builder.Pins);
        Assert.Equal([B], builder.Hides);
        Assert.Equal([new RuleFilter("Color", "red"), new RuleFilter("Size", "L")], builder.Filters);
        Assert.Equal("sale", builder.Data!.Value.GetProperty("banner").GetString());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    [InlineData(-101)]
    public void ActionBuilder_RefusesAStrengthOutOfRange(int strength) =>
        Assert.Equal("strength", Assert.Throws<ArgumentOutOfRangeException>(() => new RuleActionBuilder().Boost("Brand", "Acme", strength)).ParamName);

    [Theory]
    [InlineData(0)]
    [InlineData(301)]
    public void ActionBuilder_RefusesAPositionOutOfRange(int position) =>
        Assert.Equal("position", Assert.Throws<ArgumentOutOfRangeException>(() => new RuleActionBuilder().Pin(A, position)).ParamName);

    [Fact]
    public void ActionBuilder_RefusesCustomDataOver1KB()
    {
        using var large = JsonDocument.Parse(JsonSerializer.Serialize(new { text = new string('x', RuleLimits.UserDataBytes) }));

        Assert.Equal("data", Assert.Throws<ArgumentOutOfRangeException>(() => new RuleActionBuilder().CustomData(large.RootElement)).ParamName);
    }

    [Fact]
    public void ActionBuilder_RefusesMoreBoostsThanARuleMayHave()
    {
        var builder = new RuleActionBuilder();
        for (int i = 0; i < RuleLimits.Boosts; i++)
        {
            builder.Boost("Brand", $"b{i}", 10);
        }

        Assert.Throws<InvalidOperationException>(() => builder.Boost("Brand", "one more", 10));
        Assert.Equal(RuleLimits.Boosts, builder.Boosts.Count);
    }

    [Fact]
    public void Registry_FindsConditionsWithAndWithoutPropertiesAndActions_WithTheirMetadata()
    {
        var registry = Registry();

        Assert.Equal(
            new RuleTypeRegistration(RuleTypeKind.Condition, "Tests.MinimumWords", "Minimum words", "Long queries.", "xp-magnifier",
                typeof(MinimumWordsCondition), typeof(MinimumWordsProperties)),
            registry.Find(RuleTypeKind.Condition, "tests.minimumwords"));
        Assert.Equal(
            new RuleTypeRegistration(RuleTypeKind.Condition, "Tests.KnownWord", "Known word", null, null, typeof(KnownWordCondition), null),
            registry.Find(RuleTypeKind.Condition, "Tests.KnownWord"));
        Assert.Equal(
            new RuleTypeRegistration(RuleTypeKind.Action, "Tests.Promote", "Promote", null, null, typeof(PromoteAction), typeof(PromoteProperties)),
            registry.Find(RuleTypeKind.Action, "Tests.Promote"));
        Assert.Null(registry.Find(RuleTypeKind.Action, "Tests.KnownWord"));
    }

    [Fact]
    public void Registry_ListsEveryRegistrationMistake_InOneException()
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("RuleRegistrations"), AssemblyBuilderAccess.Run);
        assembly.SetCustomAttribute(Condition<KnownWordCondition>("Acme.Same"));
        assembly.SetCustomAttribute(Condition<MinimumWordsCondition>("acme.same"));
        assembly.SetCustomAttribute(Condition<SecondCondition>(" "));
        assembly.SetCustomAttribute(Condition<AbstractCondition>("Acme.Abstract"));
        assembly.SetCustomAttribute(Action<PromoteAction>("Acme.Promote"));
        assembly.SetCustomAttribute(Action<PromoteAction>("Acme.PromoteAgain"));

        // A condition and an action may share an identifier.
        assembly.SetCustomAttribute(Action<SecondAction>("Acme.Same"));

        var error = Assert.Throws<InvalidOperationException>(() => new RuleTypeRegistry([assembly])).Message;

        Assert.Contains($"Condition acme.same: registered for both {typeof(KnownWordCondition).FullName} and {typeof(MinimumWordsCondition).FullName}.", error);
        Assert.Contains($"Condition {typeof(SecondCondition).FullName}: the identifier is empty.", error);
        Assert.Contains($"Condition Acme.Abstract: {typeof(AbstractCondition).FullName} is abstract.", error);
        Assert.Contains($"Action {typeof(PromoteAction).FullName}: registered twice.", error);
        Assert.DoesNotContain("Action Acme.Same", error);
    }

    [Theory]
    [InlineData(RuleTypeKind.Condition, "LuceneSuite.QueryText", typeof(QueryTextConditionProperties))]
    [InlineData(RuleTypeKind.Condition, "LuceneSuite.Facet", typeof(FacetConditionProperties))]
    [InlineData(RuleTypeKind.Condition, "LuceneSuite.ContactGroup", typeof(ContactGroupConditionProperties))]
    [InlineData(RuleTypeKind.Condition, "LuceneSuite.QueryMatchesField", typeof(QueryMatchesFieldConditionProperties))]
    [InlineData(RuleTypeKind.Action, "LuceneSuite.Pin", typeof(PinActionProperties))]
    [InlineData(RuleTypeKind.Action, "LuceneSuite.Hide", typeof(HideActionProperties))]
    [InlineData(RuleTypeKind.Action, "LuceneSuite.Boost", typeof(BoostActionProperties))]
    [InlineData(RuleTypeKind.Action, "LuceneSuite.CustomData", typeof(CustomDataActionProperties))]
    public void Registry_FindsThePresets_InTheSuitesOwnAssembly(object kind, string identifier, Type propertiesType) =>
        Assert.Equal(propertiesType, new RuleTypeRegistry([typeof(RuleTypeRegistry).Assembly]).Find((RuleTypeKind)kind, identifier)?.PropertiesType);

    [Fact]
    public async Task Registry_CreatesAConditionWithItsConstructorDependencyFromDI()
    {
        using var services = new ServiceCollection().AddSingleton(new KnownWords(["espresso"])).BuildServiceProvider();
        var registration = Registry().Find(RuleTypeKind.Condition, "Tests.KnownWord")!;

        var condition = (RuleConditionBase)registration.Create(services);

        Assert.True(await condition.EvaluateCore(null, Context("Espresso machine"), CancellationToken.None));
        Assert.False(await condition.EvaluateCore(null, Context("tea"), CancellationToken.None));
    }

    [Fact]
    public async Task ConditionWithProperties_ReceivesTheStoredSettings()
    {
        var condition = (RuleConditionBase)Registry().Find(RuleTypeKind.Condition, "Tests.MinimumWords")!.Create(new ServiceCollection().BuildServiceProvider());

        Assert.True(await condition.EvaluateCore(new MinimumWordsProperties { Words = 2 }, Context("red shoes"), CancellationToken.None));
        Assert.False(await condition.EvaluateCore(new MinimumWordsProperties { Words = 3 }, Context("red shoes"), CancellationToken.None));
    }

    private static RuleTypeRegistry Registry() => new([typeof(RuleTypeTests).Assembly, typeof(RuleTypeRegistry).Assembly]);

    private static RuleConditionContext Context(string query) =>
        new("articles", null, query, new Dictionary<string, IReadOnlyList<string>>(), new Lazy<IReadOnlySet<string>>(new HashSet<string>()), 1);

    private static CustomAttributeBuilder Condition<T>(string identifier)
        where T : RuleConditionBase =>
        new(typeof(RegisterRuleConditionAttribute<T>).GetConstructors()[0], [identifier, "Name"]);

    private static CustomAttributeBuilder Action<T>(string identifier)
        where T : RuleActionBase =>
        new(typeof(RegisterRuleActionAttribute<T>).GetConstructors()[0], [identifier, "Name"]);

    /// <summary>Words a <see cref="KnownWordCondition"/> looks for.</summary>
    /// <param name="Words">The words.</param>
    public sealed record KnownWords(IReadOnlyList<string> Words);

    /// <summary>Settings of <see cref="MinimumWordsCondition"/>.</summary>
    public sealed class MinimumWordsProperties : IRuleConditionProperties
    {
        /// <summary>The fewest words a matching query has.</summary>
        public int Words { get; set; } = 1;
    }

    /// <summary>Matches queries with at least the configured number of words.</summary>
    public sealed class MinimumWordsCondition : RuleCondition<MinimumWordsProperties>
    {
        /// <inheritdoc />
        public override ValueTask<bool> Evaluate(MinimumWordsProperties properties, RuleConditionContext context, CancellationToken cancellationToken) =>
            ValueTask.FromResult(context.Words.Count >= properties.Words);
    }

    /// <summary>Matches queries containing a word from an injected service.</summary>
    /// <param name="known">The words to look for.</param>
    public sealed class KnownWordCondition(KnownWords known) : RuleCondition
    {
        /// <inheritdoc />
        public override ValueTask<bool> Evaluate(RuleConditionContext context, CancellationToken cancellationToken) =>
            ValueTask.FromResult(context.Words.Any(known.Words.Contains));
    }

    /// <summary>A second condition class, for registration mistakes.</summary>
    public sealed class SecondCondition : RuleCondition
    {
        /// <inheritdoc />
        public override ValueTask<bool> Evaluate(RuleConditionContext context, CancellationToken cancellationToken) => ValueTask.FromResult(true);
    }

    /// <summary>An abstract condition, which cannot be registered.</summary>
    public abstract class AbstractCondition : RuleCondition;

    /// <summary>Settings of <see cref="PromoteAction"/>.</summary>
    public sealed class PromoteProperties : IRuleActionProperties;

    /// <summary>An action with settings.</summary>
    public sealed class PromoteAction : RuleAction<PromoteProperties>
    {
        /// <inheritdoc />
        public override ValueTask Apply(PromoteProperties properties, RuleActionContext context, RuleActionBuilder actions, CancellationToken cancellationToken) =>
            ValueTask.CompletedTask;
    }

    /// <summary>An action without settings, for registration mistakes.</summary>
    public sealed class SecondAction : RuleAction
    {
        /// <inheritdoc />
        public override ValueTask Apply(RuleActionContext context, RuleActionBuilder actions, CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }
}
