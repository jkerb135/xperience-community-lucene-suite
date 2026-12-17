using System.Text.Json;
using System.Text.Json.Serialization;

using Kentico.Xperience.Admin.Base.Forms;
using Kentico.Xperience.Admin.Base.Forms.Internal;

using XperienceCommunity.Lucene.Suite.Rules;

namespace XperienceCommunity.Lucene.Suite.Admin.Rules;

/// <summary>
/// Kentico's form engine over a developer's properties class (a class whose properties carry editing-component and validation-rule
/// attributes): its form items for the client, and posted values validated and bound back onto a new instance. Stored values are the
/// instance as JSON in the options the rule engine reads them with.
/// </summary>
internal sealed class RulePropertiesForm(IFormItemCollectionProvider formItems, IFormDataBinder binder)
{
    /// <summary>
    /// The client form items of <paramref name="propertiesType"/> holding <paramref name="stored"/>, validated as Kentico validates a
    /// loaded edit form (required rules skipped), so a stored value that breaks a rule shows its error at once.
    /// </summary>
    /// <param name="propertiesType">The properties class; needs a parameterless constructor.</param>
    /// <param name="stored">The stored values, or null for the class's defaults.</param>
    /// <param name="cancellationToken">Cancels the form engine's work.</param>
    /// <returns>The visible items as Kentico sends them to its own forms: component name, name, label, explanation, value, rules and options.</returns>
    /// <exception cref="JsonException">The stored values do not fit the class.</exception>
    public async Task<ICollection<IFormItemClientProperties>> Items(Type propertiesType, JsonElement? stored, CancellationToken cancellationToken)
    {
        var items = await formItems.GetFormItems(Instance(propertiesType, stored), cancellationToken);
        await Validate(items, skipRequired: true);
        return await items.OnlyVisible().GetClientProperties();
    }

    /// <summary>Validates posted field values with the class's rules, all of them, and binds them onto a new instance when they pass.</summary>
    /// <param name="propertiesType">The properties class; needs a parameterless constructor.</param>
    /// <param name="posted">Field values keyed by property name, as the form items name them; a field left out keeps the class's default.</param>
    /// <param name="cancellationToken">Cancels the form engine's work.</param>
    /// <returns>The bound instance and its stored JSON, or each failing field's own error message.</returns>
    public async Task<RulePropertiesBinding> Bind(Type propertiesType, Dictionary<string, JsonElement> posted, CancellationToken cancellationToken)
    {
        object model = Activator.CreateInstance(propertiesType)!;
        var items = await formItems.GetFormItems(model, posted, cancellationToken);
        await Validate(items, skipRequired: false);

        var components = items.OfType<IFormComponent>().ToList();
        var errors = await Errors(components);
        if (errors.Count > 0)
        {
            return new RulePropertiesBinding(null, null, errors);
        }

        binder.BindSubmittedData(model, components);
        return new RulePropertiesBinding(model, JsonSerializer.SerializeToElement(model, propertiesType, RuleSerializer.Options), errors);
    }

    /// <summary>Checks stored values with all the class's rules, as a save does, without binding anything.</summary>
    /// <param name="propertiesType">The properties class; needs a parameterless constructor.</param>
    /// <param name="stored">The stored values, or null for the class's defaults.</param>
    /// <param name="cancellationToken">Cancels the form engine's work.</param>
    /// <returns>Each failing field's own error message by field name; empty when all pass.</returns>
    /// <exception cref="JsonException">The stored values do not fit the class.</exception>
    public async Task<IReadOnlyDictionary<string, string>> Check(Type propertiesType, JsonElement? stored, CancellationToken cancellationToken)
    {
        var items = await formItems.GetFormItems(Instance(propertiesType, stored), cancellationToken);
        await Validate(items, skipRequired: false);
        return await Errors(items.OfType<IFormComponent>());
    }

    /// <summary>An instance of the class holding the stored values.</summary>
    /// <param name="propertiesType">The properties class; needs a parameterless constructor.</param>
    /// <param name="stored">The stored values, or null for the class's defaults.</param>
    /// <returns>The instance.</returns>
    /// <exception cref="JsonException">The stored values do not fit the class.</exception>
    private static object Instance(Type propertiesType, JsonElement? stored) =>
        (stored is { ValueKind: JsonValueKind.Object } json ? json.Deserialize(propertiesType, RuleSerializer.Options) : null) ?? Activator.CreateInstance(propertiesType)!;

    /// <summary>Each validated component's first failing rule's message.</summary>
    /// <param name="components">The components, validated.</param>
    /// <returns>The messages by field name; empty when all passed.</returns>
    private static async Task<Dictionary<string, string>> Errors(IEnumerable<IFormComponent> components)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var component in components.Where(component => !component.IsValid()))
        {
            foreach (var rule in component.ValidationRules)
            {
                // The client properties carry the rule's formatted message, such as the minimum it names.
                var result = await rule.GetClientProperties();
                if (!result.IsValid)
                {
                    errors[component.Name] = result.ErrorMessage;
                    break;
                }
            }
        }

        return errors;
    }

    /// <summary>Runs the validation rules of each visible component on its bound value, as Kentico's edit pages do; each rule keeps its result.</summary>
    /// <param name="items">The bound form items.</param>
    /// <param name="skipRequired">Whether required rules are skipped, as on a form that was only loaded.</param>
    private static async Task Validate(ICollection<IFormItem> items, bool skipRequired)
    {
        var values = new ComponentValues(items);
        foreach (var component in items.OfType<IFormComponent>().Where(component => component.IsVisible()))
        {
            foreach (var rule in component.ValidationRules.Where(rule => !(skipRequired && rule is RequiredValidationRule)))
            {
                await rule.Validate(component.GetObjectValue(), values);
            }
        }
    }

    /// <summary>The bound components' values by field name, for rules that compare one field with another.</summary>
    private sealed class ComponentValues(IEnumerable<IFormItem> items) : IFormFieldValueProvider
    {
        /// <summary>The value of the component named <paramref name="fieldName"/>, ignoring case as Kentico's own provider does.</summary>
        /// <returns>False when the form has no such field.</returns>
        public bool TryGet<TValue>(string fieldName, out TValue value)
        {
            var component = items.OfType<IFormComponent>().FirstOrDefault(component => string.Equals(component.Name, fieldName, StringComparison.OrdinalIgnoreCase));
            value = component is null ? default! : (TValue)component.GetObjectValue();
            return component is not null;
        }
    }
}

/// <summary>The outcome of binding posted values onto a properties class.</summary>
/// <param name="Model">The bound instance; null when a field failed validation. Never sent to the client.</param>
/// <param name="Values">The instance as stored JSON; null when a field failed validation.</param>
/// <param name="Errors">Each failing field's error message by field name; empty when all passed.</param>
internal sealed record RulePropertiesBinding([property: JsonIgnore] object? Model, JsonElement? Values, IReadOnlyDictionary<string, string> Errors);
