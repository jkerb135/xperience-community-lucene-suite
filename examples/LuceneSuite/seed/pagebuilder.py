"""Fills the Page Builder areas of the home, shop and search pages and puts the search page on its template. Skips a page whose area already has sections."""
from api import by_name, call
from data import CATEGORIES


def build(page, lang, sections):
    """Adds sections with their widgets to the page's "main" area.

    `sections` is a list of (section type, section properties, [(zone index, widget type, widget properties)]).
    """
    base = f"/web-pages/{page}/language/{lang}/page-builder"
    config = call("GET", f"{base}/configuration")
    area = next((a for a in config["editableAreas"] if a["name"] == "main"), None)
    if area and area["sections"]:
        print("skip", page)
        return
    for section_type, section_props, widgets in sections:
        section = call("POST", f"{base}/sections", {"editableAreaName": "main", "typeName": section_type, "properties": section_props})["id"]
        config = call("GET", f"{base}/configuration")
        zones = next(s for a in config["editableAreas"] for s in a["sections"] if s["id"] == section)["zones"]
        for zone, widget_type, widget_props in widgets:
            call("POST", f"{base}/widgets", {"zoneId": zones[zone]["id"], "typeName": widget_type, "properties": widget_props})
    print("built", page)


def use_template(page, lang, template, properties):
    """Puts the page on `template` with `properties`; a page already on it gets any differing properties set instead. Changing the template empties the page's areas."""
    base = f"/web-pages/{page}/language/{lang}/page-builder/page-template"
    try:
        current = call("GET", base)
    except RuntimeError as error:
        # A page without a template answers with this error; any other failure stops the seed before the change empties the page.
        if "PageTemplateNotAssigned" not in str(error):
            raise
        current = None
    if current and current["pageTemplateName"] == template:
        # Merging properties keeps the page's areas; a variant created on the template starts with empty properties.
        changed = {name: value for name, value in properties.items() if (current.get("properties") or {}).get(name) != value}
        if changed:
            call("PATCH", base, {"properties": changed})
            print("template properties", template, page)
        return
    call("PUT", f"{base}/change", {"pageTemplateName": template, "properties": properties})
    print("template", template, page)


def search_page(page, lang, search_name):
    """Puts the search page's variant in `lang` on the Search page template over the declared search `search_name`, and adds its widgets.

    The template sets the search; the widgets leave Search empty ("Use the page's search"), and the search box submits to the page itself.
    """
    use_template(page, lang, "Heartwood.SearchPage", {"Search": search_name})
    build(page, lang, [
        ("Heartwood.Band", {}, [(0, "Heartwood.SearchSwitcher", {}), (0, "XperienceCommunity.LuceneSuite.SearchBox", {
            "ResultsPage": [{"WebPageGuid": page}], "Label": "Search", "Placeholder": "Gouges, chucks, bowl blanks"})]),
        ("Heartwood.Sidebar", {}, [
            (0, "XperienceCommunity.LuceneSuite.SearchFilters", {}),
            (1, "XperienceCommunity.LuceneSuite.SearchResults", {"ShowRuleOutput": True, "ShowDidYouMean": True,
                                                                  "ShowCount": True, "ShowPagination": True}),
        ]),
    ])


def main():
    """Looks the pages up by URL slug and builds their layouts."""
    lang = call("GET", "/languages")["items"][0]["id"]
    channel = by_name("/channels", "Heartwood")["id"]

    def page(slug):
        return call("GET", f"/web-pages?channelId={channel}&urlSlug={slug}&limit=1")["items"][0]["id"]

    def ref(slug):
        return [{"WebPageGuid": page(slug)}]

    categories = [slug for _, _, slug, _, _ in CATEGORIES]
    shelf = "Heartwood.Shelf"

    build(page("home"), lang, [
        ("Heartwood.Band", {}, [(0, "Heartwood.Hero", {"Article": ref("your-first-bowl")})]),
        ("Heartwood.Band", {"Heading": "On the bench"}, [(0, shelf, {"Category": ref("turning-tools"), "Count": 4}),
                                                           (0, shelf, {"Category": ref("turning-blanks"), "Count": 4})]),
        # The products most like the hero's article, from the products-only related tools search.
        ("Heartwood.Band", {"Heading": "Tools for your first bowl"}, [(0, "XperienceCommunity.LuceneSuite.RelatedItems", {
            "Search": "Related tools", "RelatedTo": ref("your-first-bowl"), "Count": 4})]),
    ])
    build(page("shop"), lang, [
        ("Heartwood.Band", {}, [(0, shelf, {"Category": ref(slug), "Count": 4}) for slug in categories]),
    ])
    search_page(page("search"), lang, "Store")


if __name__ == "__main__":
    main()
