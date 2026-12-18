using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Resources;

using CMS.Base;
using CMS.Localization;

using Kentico.PageBuilder.Web.Mvc;
using Kentico.Xperience.Admin.Base.FormAnnotations;

using Microsoft.AspNetCore.Mvc;

using XperienceCommunity.Lucene.Suite.Widgets.PageBuilder;
using XperienceCommunity.Lucene.Suite.Widgets.PageBuilder.RelatedItems;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Conventions every Page Builder widget in the Widgets package follows, checked over its <see cref="RegisterWidgetAttribute"/>s.</summary>
public sealed class WidgetConventionTests
{
    private const string Prefix = "XperienceCommunity.LuceneSuite.";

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
    public void Admin_strings_are_resource_keys() =>
        Assert.All(Widgets, widget => Assert.True(AdminStrings(widget).All(IsResourceKey),
            $"{widget.Identifier}: every name, description, label and explanation must be a {{$lucenesuite.…$}} resource key."));

    [Fact]
    public void Every_widget_key_is_in_the_English_builder_resources_and_they_hold_no_unused_widget_key()
    {
        // The attribute keeps its target internally, so read the constructor arguments as written.
        var registration = Assert.Single(typeof(LuceneSuiteSearchBoxWidget).Assembly.GetCustomAttributesData(), a => a.AttributeType == typeof(RegisterLocalizationResourceAttribute));
        Assert.Equal(LocalizationTarget.Builder, (LocalizationTarget)registration.ConstructorArguments[1].Value!);
        Assert.Equal([SystemContext.SYSTEM_CULTURE_NAME], ((IEnumerable<CustomAttributeTypedArgument>)registration.ConstructorArguments[2].Value!).Select(culture => (string)culture.Value!));

        var defined = new ResourceManager((Type)registration.ConstructorArguments[0].Value!).GetResourceSet(CultureInfo.InvariantCulture, createIfNotExists: true, tryParents: false)!
            .Cast<DictionaryEntry>()
            .Select(entry => (string)entry.Key)
            .Where(key => key.StartsWith("lucenesuite.widget.", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);
        var used = Widgets.SelectMany(AdminStrings)
            .Select(text => text[2..^2])
            .Append(WidgetSearch.UnconfiguredKey)
            .Append(WidgetSearch.UnconfiguredPageKey)
            .Append(WidgetSearch.PageSearchKey)
            .Append(WidgetSearch.FiltersPlaceholderKey)
            .Append(WidgetSearch.ResultsPlaceholderKey)
            .Append(LuceneSuiteRelatedItemsWidget.PlaceholderKey)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);

        Assert.Equal(used, defined);
    }

    /// <summary>The widget's name, description, and each editor's label and explanation that is set.</summary>
    private static IEnumerable<string> AdminStrings(RegisterWidgetAttribute widget) =>
        new[] { widget.Name, widget.Description }
            .Concat(Editors(widget).SelectMany(e => new[] { e.Editor.Label, e.Editor.ExplanationText }))
            .OfType<string>()
            .Where(text => text.Length > 0);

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
