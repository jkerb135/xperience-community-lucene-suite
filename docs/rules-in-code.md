---
title: Rules in code
parent: Developers
nav_order: 47
---

# Rules in code

Give marketers rule conditions and actions of your own, and create, read, change and delete rules from code. The samples are the example store's, in `examples/LuceneSuite/Features/Search/Rules/`. How rules behave on a search, and how marketers edit them in the admin: [Rules and synonyms › Rules](rules-and-synonyms#rules).

See it in the example store: [Example store scenarios › A rule built from code](example-store-scenarios#a-rule-built-from-code).

The C# files compile against the Suite and `Kentico.Xperience.Admin` (.NET 10, `ImplicitUsings` on, as in the `Microsoft.NET.Sdk.Web` template).

## Custom rule types

The built-in conditions (*Query text*, *Facet value*, *Contact group*, *Signed-in member*, *Member is in role*, *Query matches a field value*) and actions (*Pin*, *Hide*, *Boost*, *Custom data*) work with what the search, the visitor's contact and the signed-in member know. A condition of your own decides with anything your code can read, such as the date, the visitor's cart or a feature flag. An action of your own turns a few settings into boosts, pins, hides, filters or custom data. Marketers pick both in the rule editor, next to the built-in ones.

### Write a condition

`Features/Search/Rules/SeasonalSaleProperties.cs` holds the settings a marketer gives each use of the condition:

```csharp
using Kentico.Xperience.Admin.Base.FormAnnotations;

using XperienceCommunity.Lucene.Suite.Rules;

namespace Heartwood.Features.Search.Rules;

public sealed class SeasonalSaleProperties : IRuleConditionProperties
{
    [MinimumIntegerValueValidationRule(1)]
    [MaximumIntegerValueValidationRule(12)]
    [NumberInputComponent(Label = "{$heartwood.rules.seasonalsale.frommonth.label$}", ExplanationText = "{$heartwood.rules.seasonalsale.frommonth.explain$}", Order = 1)]
    public int FromMonth { get; set; } = 1;

    [MinimumIntegerValueValidationRule(1)]
    [MaximumIntegerValueValidationRule(12)]
    [NumberInputComponent(Label = "{$heartwood.rules.seasonalsale.tomonth.label$}", ExplanationText = "{$heartwood.rules.seasonalsale.tomonth.explain$}", Order = 2)]
    public int ToMonth { get; set; } = 12;

    [RequiredValidationRule]
    [TextInputComponent(Label = "{$heartwood.rules.seasonalsale.label.label$}", ExplanationText = "{$heartwood.rules.seasonalsale.label.explain$}", Order = 3)]
    public string Label { get; set; } = string.Empty;
}
```

`Features/Search/Rules/SeasonalSaleCondition.cs` registers the condition and decides it:

```csharp
using Heartwood.Features.Search.Rules;

using Kentico.Xperience.Admin.Base;

using XperienceCommunity.Lucene.Suite.Rules;

[assembly: RegisterRuleCondition<SeasonalSaleCondition>(SeasonalSaleCondition.Identifier, "{$heartwood.rules.seasonalsale.name$}",
    Description = "{$heartwood.rules.seasonalsale.description$}", IconName = Icons.Calendar)]

namespace Heartwood.Features.Search.Rules;

public sealed class SeasonalSaleCondition(TimeProvider time) : RuleCondition<SeasonalSaleProperties>
{
    public const string Identifier = "Heartwood.SeasonalSale";

    public override ValueTask<bool> Evaluate(SeasonalSaleProperties properties, RuleConditionContext context, CancellationToken cancellationToken)
    {
        int month = time.GetUtcNow().Month;

        // December to February: a range whose end comes before its start wraps over the year end.
        bool inSale = properties.FromMonth <= properties.ToMonth
            ? month >= properties.FromMonth && month <= properties.ToMonth
            : month >= properties.FromMonth || month <= properties.ToMonth;
        return ValueTask.FromResult(inSale);
    }
}
```

- **Base class:** `RuleCondition<TProperties>` for a condition with settings, or `RuleCondition` for one without; its `Evaluate(RuleConditionContext context, CancellationToken cancellationToken)` has no settings parameter. Both return whether the condition matches. Keep `Evaluate` read-only: it runs on searches and must not change data.
- **Settings class:** a class with a public parameterless constructor that implements `IRuleConditionProperties`. Each public read-write property with an editing-component attribute is one field in the editor ([What the editor shows](#what-the-editor-shows)). The value a property starts with is the value a new condition shows. The settings are stored in the rule as JSON with camel-case member names and read back into the class on every search. Stored, they may take at most 4,096 bytes (UTF-8, compact JSON); larger settings are refused with `properties.toolarge`. A stored member the class no longer has, for example after a property was renamed, makes the settings unreadable: the card shows *The settings of this {type} could not be loaded. Its saved values are kept.* and searches [skip the rule](#failures-skip-the-rule).
- **Dependencies:** the Suite creates an instance for each search through dependency injection, so constructor parameters are injected. They come from a scope the Suite creates for the search, also inside a web request, and disposes once your code has finished, so scoped services are not the request's instances. To read the request, inject `IHttpContextAccessor`. `TimeProvider` is registered by `AddLuceneSuite` as `TimeProvider.System`.
- **Cancellation:** honor `cancellationToken`. It is canceled when the request is aborted or when the search's time for custom code runs out ([Time budget](#time-budget)).

What `RuleConditionContext` holds:

| Member | Value |
|---|---|
| `IndexName` | The searched index |
| `LanguageName` | The code name of the language the search is limited to, or null when it searches every language |
| `Query` | The query as the visitor typed it; empty for a browse search |
| `Words` | The query's words as *Query text* conditions compare them: trimmed, split on whitespace and lower-cased. Empty for a browse search. |
| `Facets` | The applied facet values, dimension to values, compared case-sensitively |
| `ContactGroups` | The code names of the current contact's contact groups, compared ordinally; read (cached) on first use. Empty without a contact, under the customer data platform, in preview and for the admin's searches, where the query tester supplies its simulated groups ([Rules and synonyms › Contact groups](rules-and-synonyms#contact-groups)). |
| `RuleId` | The id of the rule being evaluated |

### Write an action

`Features/Search/Rules/BrandOptions.cs` lists the choices of a drop-down:

```csharp
using Kentico.Xperience.Admin.Base.FormAnnotations;

namespace Heartwood.Features.Search.Rules;

public sealed class BrandOptions : IDropDownOptionsProvider
{
    private static readonly string[] Brands = ["Burlwood Works", "Copperleaf Finishing", "Heartwood House", "Ironbark Tool Co.", "Stillwater Lathe"];

    public Task<IEnumerable<DropDownOptionItem>> GetOptionItems() =>
        Task.FromResult(Brands.Select(brand => new DropDownOptionItem { Value = brand, Text = brand }));
}
```

`Features/Search/Rules/FeatureBrandProperties.cs`:

```csharp
using Kentico.Xperience.Admin.Base.FormAnnotations;

using XperienceCommunity.Lucene.Suite.Rules;

namespace Heartwood.Features.Search.Rules;

public sealed class FeatureBrandProperties : IRuleActionProperties
{
    [RequiredValidationRule]
    [DropDownComponent(Label = "{$heartwood.rules.featurebrand.brand.label$}", DataProviderType = typeof(BrandOptions), Order = 1)]
    public string Brand { get; set; } = string.Empty;

    [MinimumIntegerValueValidationRule(1)]
    [MaximumIntegerValueValidationRule(100)]
    [NumberInputComponent(Label = "{$heartwood.rules.featurebrand.strength.label$}", ExplanationText = "{$heartwood.rules.featurebrand.strength.explain$}", Order = 2)]
    public int Strength { get; set; } = 25;
}
```

`Features/Search/Rules/FeatureBrandAction.cs`:

```csharp
using Heartwood.Features.Search.Rules;

using Kentico.Xperience.Admin.Base;

using XperienceCommunity.Lucene.Suite.Rules;

[assembly: RegisterRuleAction<FeatureBrandAction>(FeatureBrandAction.Identifier, "{$heartwood.rules.featurebrand.name$}",
    Description = "{$heartwood.rules.featurebrand.description$}", IconName = Icons.StarFull)]

namespace Heartwood.Features.Search.Rules;

public sealed class FeatureBrandAction : RuleAction<FeatureBrandProperties>
{
    public const string Identifier = "Heartwood.FeatureBrand";

    public const string BrandField = "Brand";

    public override ValueTask Apply(FeatureBrandProperties properties, RuleActionContext context, RuleActionBuilder actions, CancellationToken cancellationToken)
    {
        actions.Boost(BrandField, properties.Brand, properties.Strength);
        return ValueTask.CompletedTask;
    }
}
```

An action derives from `RuleAction<TProperties>` (settings class implements `IRuleActionProperties`) or `RuleAction` (no settings). Settings, dependencies and cancellation work as for a [condition](#write-a-condition). `Apply` runs only when the rule fires, and records what the rule does on `actions`. `RuleActionContext` holds `IndexName`, `LanguageName`, `Query` and `RuleId`, with the same values as in a condition.

What `RuleActionBuilder` records:

| Method | Effect | Limits |
|---|---|---|
| `Boost(field, value, strength)` | Raises or lowers the documents whose field holds the value, like a built-in boost ([Boosts and buries](rules-and-synonyms#boosts-and-buries)) | Field up to 100 characters, value up to 200; strength −100 to 100, not 0; 50 boosts |
| `Pin(itemGuid, position)` | Places the content item at the 1-based position. The pin must match the request's filters, like a built-in pin with **Pinned items must match the applied filters** on ([Pins](rules-and-synonyms#pins)). | A non-empty GUID; position 1 to 300; 300 pins |
| `Hide(itemGuid)` | Removes the content item from the results, totals and facet counts | A non-empty GUID; 50 hidden items |
| `Filter(field, value)` | Keeps only the documents whose field holds exactly this value as one indexed term, like a typed filter on the request | Field up to 100 characters, value up to 200; 10 filters |
| `CustomData(data)` | Returns a JSON object (`JsonElement`) with the results, in `SuiteSearchResponse.UserData`. A later call replaces an earlier one, and it replaces the rule's own *Custom data* action. | A JSON object of at most 1,024 UTF-8 bytes |

- **Limits:** the counts are per rule, across all its custom actions. A call that breaks a limit throws (`ArgumentException`, `ArgumentOutOfRangeException` or `InvalidOperationException`), and the rule is skipped ([Failures skip the rule](#failures-skip-the-rule)).
- **Filters:** a filter on a field the index does not index would hide every result, so it skips the rule instead. The filters of all fired rules apply together: a result must pass every one.
- **Combining:** the recorded effects join the rule's built-in actions and the other fired rules' effects by the same rules as built-in actions ([When several rules fire](rules-and-synonyms#when-several-rules-fire)).
- **Raw queries:** the builder takes only these effects, never a Lucene query.

A rule holds at most 25 actions of types other than the built-in ones.

### Register the types

Register each type with an assembly attribute, as at the top of `SeasonalSaleCondition.cs` and `FeatureBrandAction.cs` above:

| Attribute | Registers |
|---|---|
| `RegisterRuleCondition<TCondition>(identifier, displayName)` | A condition: a concrete class derived from `RuleCondition` or `RuleCondition<TProperties>` |
| `RegisterRuleAction<TAction>(identifier, displayName)` | An action: a concrete class derived from `RuleAction` or `RuleAction<TProperties>` |

| Argument | Meaning |
|---|---|
| `identifier` | Stored in every rule that uses the type. Unique among conditions, or among actions, ignoring case. Prefix it with your company or site, such as `Heartwood.SeasonalSale`; the `LuceneSuite.` identifiers are the built-in types. Never change it once rules use it: a rule keeps the old identifier and is [skipped](#types-that-are-no-longer-registered). |
| `displayName` | The name marketers see on the card and in the type menu: plain text or a localization expression such as `{$heartwood.rules.seasonalsale.name$}` ([Name the types in the admin's language](#name-the-types-in-the-admins-language)) |
| `Description` | Optional. The line under the name in the type menu; plain text or a localization expression. |
| `IconName` | Optional. An admin icon, such as a `Kentico.Xperience.Admin.Base.Icons` constant (`Icons.Calendar`). Without it the type shows a puzzle piece (`xp-puzzle`). |

The Suite reads the attributes of Kentico's discoverable assemblies, so the assembly that holds them needs `[assembly: AssemblyDiscoverable]` (namespace `CMS`; Heartwood's is in `Program.cs`). The classes need no registration of their own in `Program.cs`: `AddLuceneSuite` does the rest.

A mistake in the registrations stops the Suite from reading any of them. The first search with a custom rule, the rule editor or `ISuiteRuleService` then throws an `InvalidOperationException` that lists every mistake, after *Rule condition and action registrations are not valid:*:

- a registered class is abstract;
- an identifier is empty;
- an identifier is registered for two classes;
- a class is registered twice.

**What you see when it worked:** in a rule, **Add condition** (or **Add action**) lists your type after the built-in ones, with its icon, name and description. Your types are sorted by name. [Rules › Conditions](rules-and-synonyms#conditions) and [Rules › Actions](rules-and-synonyms#actions) show both menus with Heartwood's *Seasonal sale* and *Feature a brand*.

### Name the types in the admin's language

The display name, the description, and the `Label` and `ExplanationText` of each settings field accept Kentico localization expressions. Heartwood keeps its English texts in `Resources/HeartwoodAdminResources.resx` (keys such as `heartwood.rules.seasonalsale.name` with the value *Seasonal sale*) and registers the file with a marker class, `Resources/HeartwoodAdminResources.cs`:

```csharp
using CMS.Base;
using CMS.Localization;

using Heartwood.Resources;

// English admin strings of Heartwood's rule condition and action, resolved in their {$heartwood.rules.*$} expressions.
[assembly: RegisterLocalizationResource(typeof(HeartwoodAdminResources), LocalizationTarget.Server, SystemContext.SYSTEM_CULTURE_NAME)]

namespace Heartwood.Resources;

public sealed class HeartwoodAdminResources;
```

The editor resolves the expressions in the editor's admin UI language. A key without a translation shows the English text. Other languages are added the same way as the Suite's own admin text: [Localization › The admin's text](localization#the-admins-text).

### What the editor shows

![A rule in the editor with Heartwood's own types: a Seasonal sale condition card with From month 12, To month 2 and Sale name "Winter workshop sale", each field with its explanation, and below it under Actions a Feature a brand card with Brand "Ironbark Tool Co." in a drop-down and Strength 40](assets/images/admin/rule-editor-developer-types.png)

Each use of your type is a card with its icon and display name. Its fields come from Kentico's form engine, in `Order`, with their labels, explanations, required marks and options. The editor renders these editing components:

| Attribute on the property | Control |
|---|---|
| `TextInputComponent` | Text box |
| `NumberInputComponent` | Number box |
| `CheckBoxComponent` | Checkbox |
| `DropDownComponent` | Drop-down, with the options of `DataProviderType` (an `IDropDownOptionsProvider`) or `Options` |
| `RadioGroupComponent` | Radio buttons, with the options of `Options` |

Any other editing component shows its label with *This field cannot be edited here. Its saved value is kept.*, and a save leaves its stored value unchanged. A type without settings shows *This {type} has no settings.* Without **Manage rules**, the fields are read-only.

### Validation

![The Seasonal sale card after an editor typed 13 into From month and left the field: the field is outlined in red with "Entered values cannot be larger than 12." under it](assets/images/admin/rule-editor-developer-validation.png)

Kentico's validation-rule attributes on the settings properties, such as `RequiredValidationRule`, `MinimumIntegerValueValidationRule` and `MaximumIntegerValueValidationRule`, apply in the rule editor:

- **When a field is left:** the editor checks the card's values and shows each failing field's message under it.
- **On Save:** every card is checked again; a failing field shows its message and nothing is saved.
- **When a rule opens:** a stored value that breaks a rule shows its message at once. Required rules are not checked until a field is left or the rule is saved.

`ISuiteRuleService` does not run these attributes: it checks only that the settings are written as JSON and read back into the class ([Errors](#errors)). Code that creates rules checks its own values.

### Failures skip the rule

A rule whose custom condition or action cannot run is skipped: it does not fire, and the search and the other rules go on without it. The reason is a `SuiteRuleSkipReason`:

| Reason | When |
|---|---|
| `Unregistered` | No type is registered under the identifier stored in the rule |
| `InvalidProperties` | The stored settings cannot be read into the settings class, or a *Query matches a field value* condition names a field the index does not index |
| `Failed` | The condition or action threw, could not be created (for example a constructor dependency is not registered), or recorded an effect the search cannot apply, such as a filter on a field the index does not index |
| `Timeout` | The search's [time budget](#time-budget) ran out, or the request was aborted |

Where a skipped rule shows up:

- **The response:** `SuiteSearchResponse.SkippedRules` lists each one as a `SuiteSkippedRule` with `RuleId`, `Type` (the stored identifier) and `Reason` ([Custom search code › Response fields](custom-search-code#response-fields)).
- **The log:** a warning names the rule id, index, type identifier, reason and the full name of the exception type, at most once a minute. It never holds the exception's message or the query text. A rule skipped because the request was aborted is not logged.
- **The query tester:** the **Rules** step lists **Skipped rules** with the reason ([Rules and synonyms › Results](rules-and-synonyms#results)).

### Time budget

All custom conditions and actions of one search share one time budget, `LuceneSuite:Rules:CustomConditionBudget` (default 50 ms; [Configuration › Rules](configuration#rules)). To give them 100 ms, set it in `appsettings.json`:

```json
{
  "LuceneSuite": {
    "Rules": { "CustomConditionBudget": "00:00:00.100" }
  }
}
```

- **What counts:** only your code. The built-in conditions and actions do not count, and the budget starts when the first custom condition or action runs.
- **Order:** the built-in conditions of a rule are decided first; your conditions run only when they can still change whether the rule fires.
- **When it runs out:** the `cancellationToken` is canceled, and every rule still waiting on custom code is skipped with `Timeout`. A call that ignores the token or blocks its thread is abandoned at the budget but keeps running in the background; the search's scope, and the services it created, stay alive until the call ends.
- **Abandoned calls are capped:** while 64 abandoned calls are still running in the site's process, no custom condition or action is started. Their rules are skipped with `Timeout` straight away, and a warning that the cap was reached is logged at most once a minute. Calls start again as soon as abandoned ones end.
- **Waiting:** the search API is synchronous, so a search waits for your code for up to the budget. Your code, its creation through dependency injection included, runs on a thread-pool thread, so the budget also bounds synchronous work such as a blocking database call. Rules without custom types cost nothing extra.

### Types that are no longer registered

When a type's registration is removed, for example with the package that held it, or its identifier changes, the rules that use it keep the entry as stored:

- **Searches** skip those rules with `Unregistered`.
- **The editor** shows the entry as an *Unknown condition type* or *Unknown action type* card that can only be removed. Saving the rule keeps the entry unchanged.
- **`ISuiteRuleService`** reads the entry with `Type` null, its stored `Identifier`, and its stored settings as a `JsonElement` in `Properties`. `UpdateAsync` writes it back unchanged.

Registering the type again under the same identifier brings the rules back.

## Manage rules from code

`ISuiteRuleService` (namespace `XperienceCommunity.Lucene.Suite.Rules`, registered by `AddLuceneSuite`) creates, reads, changes and deletes rules with typed conditions and actions, and runs the same checks as the rule editor's save. A saved change applies from the next search, on every web-farm server, without a restart, and is written to the event log like an admin change ([Rules and synonyms › Authoring in the admin](rules-and-synonyms#authoring-in-the-admin)).

### Create a rule on startup

`Features/Search/Rules/WinterSaleRuleSeeder.cs` creates Heartwood's winter sale rule once:

```csharp
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Rules;

namespace Heartwood.Features.Search.Rules;

internal sealed class WinterSaleRuleSeeder(ISuiteRuleService rules, ILogger<WinterSaleRuleSeeder> logger) : IHostedService
{
    public static readonly Guid RuleGuid = new("5c1d2e4a-7b3f-4e8a-9d06-2f4b8c1a7e53");

    public static SuiteRule Rule { get; } = new()
    {
        Guid = RuleGuid,
        IndexName = "Heartwood",
        Name = "Winter workshop sale: feature Ironbark",
        Description = "Created in code by the example on startup.",
        Groups =
        [
            new SuiteRuleGroup
            {
                Match = RuleMatch.All,
                Conditions =
                [
                    SuiteRuleCondition.Of<SeasonalSaleCondition, SeasonalSaleProperties>(new() { FromMonth = 12, ToMonth = 2, Label = "Winter workshop sale" }),
                    SuiteRuleCondition.QueryText(RuleAnchoring.Contains, "chisel"),
                ],
            },
        ],
        Actions = [SuiteRuleAction.Of<FeatureBrandAction, FeatureBrandProperties>(new() { Brand = "Ironbark Tool Co.", Strength = 40 })],
    };

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (await rules.GetAsync(RuleGuid, cancellationToken) is not null)
            {
                return;
            }

            var result = await rules.CreateAsync(Rule, cancellationToken);
            if (result.Succeeded)
            {
                logger.LogInformation("Created the rule {RuleName}.", Rule.Name);
            }
            else
            {
                logger.LogWarning("Could not create the rule {RuleName}: {Errors}", Rule.Name,
                    string.Join("; ", result.Errors.Select(error => $"{error.Path}: {error.Message}")));
            }
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to create the rule {RuleName}.", Rule.Name);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
```

Register it in `Program.cs` after `AddLuceneSuite`:

```csharp
builder.Services.AddHostedService<WinterSaleRuleSeeder>();
```

- **Once per GUID:** the fixed `Guid` makes the seeding idempotent. `GetAsync` finds the rule after the first start, so a marketer's later edits stay. A deleted rule is created again on the next start.
- **The GUID is kept:** `CreateAsync` saves the rule under the `Guid` you set, or a new one when it is `Guid.Empty`. A GUID another rule already has is refused with `rule.guidtaken`, also when several instances of a web farm create it at the same time: the database keeps one rule per GUID.
- **Never fail startup:** the seeder logs a refused or failed save and lets the site start.
- **Created as a draft:** the rule sets no `PublishedFromUtc`, so it is saved as a **Draft** and fires only once an editor publishes it ([Rules and synonyms › Publishing](rules-and-synonyms#publishing)). Set `PublishedFromUtc = DateTime.UtcNow` to create it live, or a future date to schedule it.

**What you see when it worked:** the log says *Created the rule Winter workshop sale: feature Ironbark.* on the first start, and the rule is in **Site search → Indexes → Heartwood → Rules** with the status **Draft**.

### The rule model

`SuiteRule`:

| Member | Default | Meaning |
|---|---|---|
| `Guid` | `Guid.Empty` | The rule's stable identifier; empty on a rule to create gives it a new one |
| `IndexName` | empty | The Kentico Lucene index the rule applies to, ignoring case |
| `Name` | empty | Required, at most 200 characters. Shown in the admin. |
| `Description` | null | Notes |
| `Priority` | `10` | 1 or greater; 1 runs first, and earlier rules win pin conflicts |
| `PublishedFromUtc` | null | When the rule goes live (inclusive), in UTC. Null keeps it a draft that never fires; a date in the future schedules it. A `DateTime` of kind `Local` is refused (`notutc`); `Unspecified` is read as UTC. |
| `PublishedUntilUtc` | null | When the rule stops firing (exclusive), in UTC; null keeps it live. Needs `PublishedFromUtc` (*Needs publishedFromUtc.*, `unpublishwithoutpublish`) and must be later than it (*Must be later than publishedFromUtc.*, `unpublishafterpublish`). Same kinds as `PublishedFromUtc`. |
| `Match` | `RuleMatch.Any` | Whether any or all of the groups must match |
| `Groups` | none | `SuiteRuleGroup`s. No groups fires the rule on every search of the index. |
| `Actions` | none | `SuiteRuleAction`s; at least one is required |

`SuiteRuleGroup` has `Match` (default `RuleMatch.All`) and `Conditions`. A group without conditions matches every search. `RuleMatch` is `Any` or `All`.

Conditions and actions are created with factories that take the class as a type argument, never an identifier:

| Factory | Creates |
|---|---|
| `SuiteRuleCondition.Of<TCondition>()` | Your condition without settings |
| `SuiteRuleCondition.Of<TCondition, TProperties>(properties)` | Your condition with its settings |
| `SuiteRuleCondition.QueryText(anchoring, pattern)` | *Query text*: `RuleAnchoring.Is`, `StartsWith`, `EndsWith` or `Contains` the words of `pattern`. An empty pattern with `Is` matches the browse query. |
| `SuiteRuleCondition.Facet(dimension, value)` | *Facet value*: the facet value is applied |
| `SuiteRuleCondition.ContactGroup(params contactGroups)` | *Contact group*: the visitor's contact is in at least one of the contact groups, 1–20 code names of existing groups |
| `SuiteRuleCondition.SignedInMember()` | *Signed-in member*: the visitor is signed in as a member |
| `SuiteRuleCondition.MemberRole(params memberRoles)` | *Member is in role*: the visitor is a signed-in member with at least one of the roles, 1–20 code names of existing member roles |
| `SuiteRuleCondition.QueryMatchesField(field)` | *Query matches a field value*: the whole query equals a value of the field |
| `SuiteRuleAction.Of<TAction>()` | Your action without settings |
| `SuiteRuleAction.Of<TAction, TProperties>(properties)` | Your action with its settings |
| `SuiteRuleAction.Pin(itemGuid, position, respectFilters = true)` | *Pin* at the 1-based position; `respectFilters` is **Pinned items must match the applied filters** |
| `SuiteRuleAction.Hide(itemGuid)` | *Hide* |
| `SuiteRuleAction.Boost(field, value, strength)` | *Boost*, strength −100 to 100, not 0 |
| `SuiteRuleAction.CustomData(data)` | *Custom data*: any object serialized to a JSON object with camel-case member names, or a `JsonElement`; one per rule |

What the built-in conditions and actions match and do, and their limits: [Rules and synonyms › Rules](rules-and-synonyms#rules). A group is stored with its built-in conditions before yours, so a rule read back lists them in that order.

### Read, change and delete rules

`Search/SaleRuleMaintenance.cs`:

```csharp
using XperienceCommunity.Lucene.Suite.Rules;

namespace MySite.Search;

public sealed class SaleRuleMaintenance(ISuiteRuleService rules)
{
    private static readonly Guid SaleRule = new("0b6f3c52-9d1e-4f7a-8a43-5e2c71d0b9a4");

    public async Task<IReadOnlyList<string>> ProblemsAsync(SuiteRule rule, CancellationToken cancellationToken) =>
        [.. (await rules.ValidateAsync(rule, cancellationToken)).Select(error => $"{error.Path}: {error.Message} ({error.Code})")];

    public async Task<bool> ScheduleAsync(DateTime fromUtc, DateTime? untilUtc, CancellationToken cancellationToken)
    {
        if (await rules.GetAsync(SaleRule, cancellationToken) is not { } rule)
        {
            return false;
        }

        var result = await rules.UpdateAsync(rule with { PublishedFromUtc = fromUtc, PublishedUntilUtc = untilUtc }, cancellationToken);
        return result.Succeeded;
    }

    public async Task<IReadOnlyList<string>> NamesAsync(CancellationToken cancellationToken) =>
        [.. (await rules.ListAsync("SiteSearch", cancellationToken)).Select(rule => $"{rule.Priority} {rule.Name}")];

    public Task<bool> DeleteAsync(CancellationToken cancellationToken) => rules.DeleteAsync(SaleRule, cancellationToken);
}
```

Register it with `builder.Services.AddSingleton<SaleRuleMaintenance>();` (`ISuiteRuleService` is a singleton).

| Method | Returns | Throws |
|---|---|---|
| `ValidateAsync(rule)` | Every reason the rule cannot be saved; empty when it can. Saves nothing. | `ArgumentNullException` for a null rule |
| `CreateAsync(rule)` | A `SuiteRuleResult`: the rule as saved, or every error when nothing was saved | `ArgumentNullException` |
| `UpdateAsync(rule)` | A `SuiteRuleResult`. Replaces the stored rule with the same `Guid`; a GUID no rule has is an error (`rule.unknown`). | `ArgumentNullException` |
| `GetAsync(guid)` | The rule, or null when no rule has the GUID | `InvalidOperationException` when the stored rule is not valid, for example after a hand edit of the database |
| `ListAsync(indexName)` | The index's rules by priority, then by id; empty when it has none. The index name ignores case. Stored rules that are not valid are left out, as searches leave them out. | |
| `DeleteAsync(guid)` | `true` when the rule was deleted; `false` when no rule has the GUID | |

Every method takes an optional `CancellationToken`. To change a rule, read it, change it with a `with` expression and pass it to `UpdateAsync`, as `ScheduleAsync` does: entries of types that are no longer registered then go back unchanged ([Types that are no longer registered](#types-that-are-no-longer-registered)).

### Errors

A `SuiteRuleResult` has `Rule` (the rule as saved, with its GUID and normalized values; null when nothing was saved), `Errors` and `Succeeded` (no errors). Each `SuiteRuleError` has:

- `Path`: where in the `SuiteRule` the problem is, such as `name`, `groups[0].conditions[1]` or `actions[0].properties.position`;
- `Code`: the reason's stable code, such as `pattern.empty`;
- `Message`: the reason in English, as the admin words it.

Every error is reported at once. For example, a rule with a blank name, an unknown index, 26 groups, a *Query text* `Contains` with no words, an unregistered condition, a condition whose settings cannot be written as JSON and a pin at position 301 returns:

| Path | Code |
|---|---|
| `actions[0].properties.position` | `oneto` |
| `groups` | `groups.toomany` |
| `groups[0].conditions[0].properties.pattern` | `pattern.empty` |
| `groups[0].conditions[1]` | `rule.type.unregistered` |
| `groups[0].conditions[2].properties` | `wrongtype` |
| `indexName` | `rule.index.unknown` |
| `name` | `requiredmaxlength` |

The codes only `ISuiteRuleService` reports:

| Code | Path | Means |
|---|---|---|
| `rule.index.unknown` | `indexName` | No Lucene index has this name |
| `rule.type.unregistered` | The entry | The class is not registered with `RegisterRuleCondition` or `RegisterRuleAction` |
| `wrongtype` | The entry's `properties` | The settings cannot be written as JSON and read back into the registered settings class |
| `rule.guidtaken` | `guid` | `CreateAsync`: another rule already has this GUID |
| `rule.unknown` | `guid` | `UpdateAsync`: no rule has this GUID |

A *Contact group* condition that names a group that doesn't exist returns `contactgroup.unknown` at that name, such as `groups[0].conditions[0].properties.contactGroups[1]`; a *Member is in role* condition that names a role that doesn't exist returns `memberrole.unknown` at that name, such as `groups[0].conditions[0].properties.memberRoles[0]`. The rule editor refuses both too.

The other codes are the rule editor's checks, with the same limits; their English texts are the `lucenesuite.admin.validation.<code>` keys ([Localization › The admin's text](localization#the-admins-text)).

### Permissions

`ISuiteRuleService` checks no permissions: it saves for any caller. The admin's **Manage rules** permission guards only the Site search application's own pages. Code that changes rules on behalf of a signed-in user checks that user's rights before it calls the service, for example in an admin UI page with Kentico's `[PageCommand(Permission = …)]` ([Kentico: UI page permission checks](https://docs.kentico.com/documentation/developers-and-admins/customization/extend-the-administration-interface/ui-pages/ui-page-permission-checks)).

### Related pages

- [Rules and synonyms](rules-and-synonyms)
- [Configuration › Rules](configuration#rules)
- [Custom search code › Response fields](custom-search-code#response-fields)
- [Example store scenarios › A rule built from code](example-store-scenarios#a-rule-built-from-code)
- [Public API](public-api)
