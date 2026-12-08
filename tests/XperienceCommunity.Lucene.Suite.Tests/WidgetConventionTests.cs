using System.Reflection;

using Kentico.PageBuilder.Web.Mvc;
using Kentico.Xperience.Admin.Base.FormAnnotations;

using Microsoft.AspNetCore.Mvc;

using XperienceCommunity.Lucene.Suite.Widgets.PageBuilder;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Conventions every Page Builder widget in the Widgets package follows, checked over its <see cref="RegisterWidgetAttribute"/>s.</summary>
public sealed class WidgetConventionTests
{
    private const string Prefix = "XperienceCommunity.LuceneSuite.";

    /// <summary>
    /// Widgets whose admin strings are still plain English instead of resource keys, each with the reason.
    /// A widget listed here that becomes localized fails <see cref="Admin_strings_are_resource_keys"/>, so the entry gets removed.
    /// </summary>
    private static readonly Dictionary<string, string> NotLocalized = new()
    {
        [LuceneSuiteSearchBoxWidget.Identifier] = "Shipped before widget localization; retrofit pending.",
        [LuceneSuiteResultsWidget.Identifier] = "Shipped before widget localization; retrofit pending.",
        [LuceneSuiteFiltersWidget.Identifier] = "Shipped before widget localization; retrofit pending.",
    };

    private static readonly RegisterWidgetAttribute[] Widgets =
        typeof(LuceneSuiteSearchBoxWidget).Assembly.GetCustomAttributes<RegisterWidgetAttribute>().ToArray();

    [Fact]
    public void The_package_registers_widgets() => Assert.NotEmpty(Widgets);

    [Fact]
    public void Identifiers_use_the_package_prefix_and_match_the_widget_constant()
    {
        Assert.All(Widgets, widget =>
        {
            Assert.StartsWith(Prefix, widget.Identifier, StringComparison.Ordinal);
            var constant = widget.MarkedType.GetField("Identifier", BindingFlags.Public | BindingFlags.Static);
            Assert.True(constant is { IsLiteral: true }, $"{widget.MarkedType.Name} needs a public const string Identifier.");
            Assert.Equal(widget.Identifier, constant!.GetRawConstantValue());
        });
    }

    [Fact]
    public void Widgets_are_sealed_view_components_with_sealed_properties()
    {
        Assert.All(Widgets, widget =>
        {
            Assert.True(widget.MarkedType.IsSealed && typeof(ViewComponent).IsAssignableFrom(widget.MarkedType), $"{widget.MarkedType.Name} must be a sealed ViewComponent.");
            var properties = PropertiesOf(widget);
            Assert.True(properties is not null, $"{widget.MarkedType.Name} needs an Invoke or InvokeAsync taking ComponentViewModel<TProperties>.");
            Assert.True(properties!.IsSealed && typeof(IWidgetProperties).IsAssignableFrom(properties), $"{properties.Name} must be sealed and implement IWidgetProperties.");
        });
    }

    [Fact]
    public void Widgets_have_a_name_description_and_icon()
    {
        Assert.All(Widgets, widget =>
        {
            Assert.False(string.IsNullOrWhiteSpace(widget.Name), $"{widget.Identifier}: name");
            Assert.False(string.IsNullOrWhiteSpace(widget.Description), $"{widget.Identifier}: description");
            Assert.False(string.IsNullOrWhiteSpace(widget.IconClass), $"{widget.Identifier}: icon");
        });
    }

    [Fact]
    public void Every_editable_property_has_a_label_an_explanation_and_a_unique_order()
    {
        Assert.All(Widgets, widget =>
        {
            var editors = Editors(widget).ToArray();
            Assert.All(editors, e =>
            {
                Assert.False(string.IsNullOrWhiteSpace(e.Editor.Label), $"{widget.Identifier}.{e.Property.Name}: Label");
                Assert.False(string.IsNullOrWhiteSpace(e.Editor.ExplanationText), $"{widget.Identifier}.{e.Property.Name}: ExplanationText");
            });
            var orders = editors.Select(e => e.Editor.Order).ToArray();
            Assert.Equal(orders.Length, orders.Distinct().Count());
        });
    }

    [Fact]
    public void Admin_strings_are_resource_keys()
    {
        Assert.All(Widgets, widget =>
        {
            var strings = new[] { widget.Name, widget.Description }
                .Concat(Editors(widget).SelectMany(e => new[] { e.Editor.Label, e.Editor.ExplanationText }))
                .Where(text => !string.IsNullOrEmpty(text))
                .ToArray();
            bool localized = strings.All(IsResourceKey);

            if (NotLocalized.ContainsKey(widget.Identifier))
            {
                // A stale exemption fails too, so the table only lists widgets that still need the retrofit.
                Assert.False(localized, $"{widget.Identifier} is localized now; remove it from NotLocalized.");
            }
            else
            {
                Assert.True(localized, $"{widget.Identifier}: every name, description, label and explanation must be a {{$lucenesuite.…$}} resource key.");
            }
        });
    }

    [Fact]
    public void Exemptions_name_registered_widgets_and_give_a_reason()
    {
        var registered = Widgets.Select(w => w.Identifier).ToHashSet(StringComparer.Ordinal);
        Assert.All(NotLocalized, entry =>
        {
            Assert.Contains(entry.Key, registered);
            Assert.False(string.IsNullOrWhiteSpace(entry.Value));
        });
    }

    /// <summary>Returns each property of the widget's properties class that has an admin form component, with that attribute.</summary>
    private static IEnumerable<(PropertyInfo Property, FormComponentAttribute Editor)> Editors(RegisterWidgetAttribute widget) =>
        (PropertiesOf(widget) ?? throw new InvalidOperationException($"{widget.Identifier} has no properties type."))
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => (Property: p, Editor: p.GetCustomAttribute<FormComponentAttribute>(inherit: true)))
            .Where(x => x.Editor is not null)
            .Select(x => (x.Property, x.Editor!));

    /// <summary>Returns the properties type from the widget's <c>Invoke</c>/<c>InvokeAsync(ComponentViewModel&lt;T&gt;)</c> parameter; null when there is none.</summary>
    private static Type? PropertiesOf(RegisterWidgetAttribute widget) =>
        widget.MarkedType.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => m.Name is "Invoke" or "InvokeAsync")
            .SelectMany(m => m.GetParameters())
            .Select(p => p.ParameterType)
            .Where(t => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(ComponentViewModel<>))
            .Select(t => t.GetGenericArguments()[0])
            .FirstOrDefault();

    /// <summary>True when the text is a Kentico resource-string macro in the package's key space.</summary>
    private static bool IsResourceKey(string? text) =>
        text is not null && text.StartsWith("{$lucenesuite.", StringComparison.Ordinal) && text.EndsWith("$}", StringComparison.Ordinal);
}
