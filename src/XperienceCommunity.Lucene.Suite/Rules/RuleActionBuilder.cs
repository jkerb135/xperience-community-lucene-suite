using System.Runtime.CompilerServices;
using System.Text.Json;

namespace XperienceCommunity.Lucene.Suite.Rules;

/// <summary>
/// Records what a rule action does to a search's results: boosts, pins, hides, filters on a field value and custom data. It accepts only
/// these effects, never a raw Lucene query. Arguments outside the limits throw, since they are a bug in the action.
/// </summary>
public sealed class RuleActionBuilder
{
    private readonly List<RuleBoost> boosts = [];
    private readonly List<RulePin> pins = [];
    private readonly List<Guid> hides = [];
    private readonly List<RuleFilter> filters = [];

    /// <summary>Creates an empty builder for one fired rule.</summary>
    internal RuleActionBuilder()
    {
    }

    /// <summary>The recorded boosts, in call order.</summary>
    internal IReadOnlyList<RuleBoost> Boosts => boosts;

    /// <summary>The recorded pins, in call order.</summary>
    internal IReadOnlyList<RulePin> Pins => pins;

    /// <summary>The recorded hidden items, in call order.</summary>
    internal IReadOnlyList<Guid> Hides => hides;

    /// <summary>The recorded filters, in call order.</summary>
    internal IReadOnlyList<RuleFilter> Filters => filters;

    /// <summary>The recorded custom data, or null when none was set.</summary>
    internal JsonElement? Data { get; private set; }

    /// <summary>Raises or lowers the score of documents whose field has the value.</summary>
    /// <param name="field">The index field name, at most 100 characters.</param>
    /// <param name="value">The field value, at most 200 characters.</param>
    /// <param name="strength">−100 to 100, not 0; a negative strength buries the documents.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentException">When <paramref name="field"/> or <paramref name="value"/> is null, empty or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException">When a text is too long, or <paramref name="strength"/> is 0 or beyond ±100.</exception>
    /// <exception cref="InvalidOperationException">When the rule already has 50 boosts.</exception>
    public RuleActionBuilder Boost(string field, string value, int strength)
    {
        CheckText(field, RuleLimits.BoostFieldLength);
        CheckText(value, RuleLimits.ValueLength);
        if (strength == 0 || Math.Abs(strength) > RuleLimits.MaxStrength)
        {
            throw new ArgumentOutOfRangeException(nameof(strength), strength, $"The strength must be between -{RuleLimits.MaxStrength} and {RuleLimits.MaxStrength}, and not 0.");
        }

        CheckCount(boosts.Count, RuleLimits.Boosts, "boosts");
        boosts.Add(new RuleBoost(field, value, strength));
        return this;
    }

    /// <summary>Places an item at a fixed position of the results.</summary>
    /// <param name="itemGuid">The content item to pin.</param>
    /// <param name="position">The 1-based position, at most 300.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentException">When <paramref name="itemGuid"/> is empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException">When <paramref name="position"/> is below 1 or above 300.</exception>
    /// <exception cref="InvalidOperationException">When the rule already has 300 pins.</exception>
    public RuleActionBuilder Pin(Guid itemGuid, int position)
    {
        CheckItem(itemGuid);
        ArgumentOutOfRangeException.ThrowIfLessThan(position, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(position, RuleLimits.MaxPosition);
        CheckCount(pins.Count, RuleLimits.Pins, "pins");
        pins.Add(new RulePin(itemGuid, position));
        return this;
    }

    /// <summary>Removes an item from the results.</summary>
    /// <param name="itemGuid">The content item to hide.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentException">When <paramref name="itemGuid"/> is empty.</exception>
    /// <exception cref="InvalidOperationException">When the rule already hides 50 items.</exception>
    public RuleActionBuilder Hide(Guid itemGuid)
    {
        CheckItem(itemGuid);
        CheckCount(hides.Count, RuleLimits.Hides, "hidden items");
        hides.Add(itemGuid);
        return this;
    }

    /// <summary>Keeps only documents whose field has the value.</summary>
    /// <param name="field">The index field name, at most 100 characters.</param>
    /// <param name="value">The field value, at most 200 characters.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentException">When <paramref name="field"/> or <paramref name="value"/> is null, empty or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException">When a text is too long.</exception>
    /// <exception cref="InvalidOperationException">When the rule already has 10 filters.</exception>
    public RuleActionBuilder Filter(string field, string value)
    {
        CheckText(field, RuleLimits.BoostFieldLength);
        CheckText(value, RuleLimits.ValueLength);
        CheckCount(filters.Count, RuleLimits.Filters, "filters");
        filters.Add(new RuleFilter(field, value));
        return this;
    }

    /// <summary>Returns a JSON object with the search results, for the site to read; a later call replaces an earlier one.</summary>
    /// <param name="data">A JSON object of at most 1024 UTF-8 bytes.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentException">When <paramref name="data"/> is not a JSON object.</exception>
    /// <exception cref="ArgumentOutOfRangeException">When <paramref name="data"/> is larger than 1024 bytes.</exception>
    public RuleActionBuilder CustomData(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException("The custom data must be a JSON object.", nameof(data));
        }

        if (JsonSerializer.SerializeToUtf8Bytes(data).Length > RuleLimits.UserDataBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(data), $"The custom data must be at most {RuleLimits.UserDataBytes} bytes.");
        }

        // Clone so the data outlives the JsonDocument the action read it from.
        Data = data.Clone();
        return this;
    }

    /// <summary>Throws when a text argument is blank or longer than <paramref name="maxLength"/>.</summary>
    /// <param name="text">The argument.</param>
    /// <param name="maxLength">Its longest allowed length.</param>
    /// <param name="name">The argument's name, filled in by the compiler.</param>
    /// <exception cref="ArgumentException">When the text is null, empty or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException">When the text is too long.</exception>
    private static void CheckText(string text, int maxLength, [CallerArgumentExpression(nameof(text))] string? name = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text, name);
        if (text.Length > maxLength)
        {
            throw new ArgumentOutOfRangeException(name, $"The text must be at most {maxLength} characters.");
        }
    }

    /// <summary>Throws when an item Guid is empty.</summary>
    /// <param name="itemGuid">The item.</param>
    /// <exception cref="ArgumentException">When the Guid is empty.</exception>
    private static void CheckItem(Guid itemGuid)
    {
        if (itemGuid == Guid.Empty)
        {
            throw new ArgumentException("The item Guid must not be empty.", nameof(itemGuid));
        }
    }

    /// <summary>Throws when a list already holds its most entries.</summary>
    /// <param name="count">The entries recorded so far.</param>
    /// <param name="max">The most entries a rule may have.</param>
    /// <param name="what">The entries' name, for the message.</param>
    /// <exception cref="InvalidOperationException">When <paramref name="count"/> reached <paramref name="max"/>.</exception>
    private static void CheckCount(int count, int max, string what)
    {
        if (count >= max)
        {
            throw new InvalidOperationException($"A rule can have at most {max} {what}.");
        }
    }
}
