using System.Text.Json;
using System.Text.Json.Nodes;

using XperienceCommunity.Lucene.Suite.Admin.Resources;

namespace XperienceCommunity.Lucene.Suite.Admin.Rules;

/// <summary>One-line summaries of stored rule JSON for the rules listing.</summary>
internal static class RuleSummaries
{
    /// <summary>The summary of stored JSON that cannot be read.</summary>
    internal static string Invalid => LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.summary.invalid");

    public static string Conditions(string? json)
    {
        if (Parse(string.IsNullOrWhiteSpace(json) ? "[]" : json) is not JsonArray conditions)
        {
            return Invalid;
        }

        if (conditions.Count == 0)
        {
            return LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.summary.everysearch");
        }

        string first = Describe(conditions[0] as JsonObject);
        return conditions.Count == 1 ? first : LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.summary.more", first, conditions.Count - 1);
    }

    public static string Actions(string? json)
    {
        if (Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json) is not JsonObject actions)
        {
            return Invalid;
        }

        var parts = new List<string>();
        void Count(string property, string one, string other)
        {
            if (actions[property] is JsonArray { Count: > 0 } items)
            {
                parts.Add(items.Count == 1 ? LuceneSuiteAdminResources.Get(one) : LuceneSuiteAdminResources.Format(other, items.Count));
            }
        }

        Count("pins", "lucenesuite.admin.rules.summary.pins.one", "lucenesuite.admin.rules.summary.pins.other");
        Count("hides", "lucenesuite.admin.rules.summary.hides.one", "lucenesuite.admin.rules.summary.hides.other");
        Count("boosts", "lucenesuite.admin.rules.summary.boosts.one", "lucenesuite.admin.rules.summary.boosts.other");
        if (actions["userData"] is JsonObject)
        {
            parts.Add(LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.summary.data"));
        }

        return parts.Count == 0 ? LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.summary.none") : string.Join(", ", parts);
    }

    /// <summary>The action a fired-rule chip shows: "pin", "boost", "hide" or "data", first that applies; null for no actions or invalid JSON, never throws.</summary>
    public static string? PrimaryAction(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || Parse(json) is not JsonObject actions)
        {
            return null;
        }

        return actions["pins"] is JsonArray { Count: > 0 } ? "pin"
            : actions["boosts"] is JsonArray { Count: > 0 } ? "boost"
            : actions["hides"] is JsonArray { Count: > 0 } ? "hide"
            : actions["userData"] is JsonObject ? "data"
            : null;
    }

    private static string Describe(JsonObject? condition)
    {
        if (condition is null)
        {
            return Invalid;
        }

        string? anchoring = condition["anchoring"]?.GetValue<string>();
        string? pattern = condition["pattern"]?.GetValue<string>();
        string text = anchoring is null || pattern is null
            ? LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.summary.anyquery")
            : anchoring == "is" && pattern.Trim().Length == 0
                ? LuceneSuiteAdminResources.Get("lucenesuite.admin.rules.summary.emptyquery")
                : Matching(anchoring, pattern);

        int facets = (condition["facets"] as JsonArray)?.Count ?? 0;
        int contexts = (condition["contexts"] as JsonArray)?.Count ?? 0;
        if (facets > 0)
        {
            text = facets == 1
                ? LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.summary.facets.one", text)
                : LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.summary.facets.other", text, facets);
        }

        if (contexts > 0)
        {
            text = contexts == 1
                ? LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.summary.contexts.one", text)
                : LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.summary.contexts.other", text, contexts);
        }

        return text;
    }

    /// <summary>A condition's query test in words, such as "starts with 'coffee'".</summary>
    /// <param name="anchoring">The stored anchoring; an unknown one is shown as stored.</param>
    /// <param name="pattern">The stored pattern.</param>
    /// <returns>The words.</returns>
    private static string Matching(string anchoring, string pattern) => anchoring switch
    {
        "is" => LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.summary.is", pattern),
        "startsWith" => LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.summary.startswith", pattern),
        "endsWith" => LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.summary.endswith", pattern),
        "contains" => LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.summary.contains", pattern),
        _ => LuceneSuiteAdminResources.Format("lucenesuite.admin.rules.summary.anchoring", anchoring, pattern),
    };

    private static JsonNode? Parse(string json)
    {
        try
        {
            var node = JsonNode.Parse(json);

            // A JsonObject builds its dictionary on first access and throws there on duplicate property names.
            _ = (node as JsonObject)?.Count;
            return node;
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException)
        {
            return null;
        }
    }
}
