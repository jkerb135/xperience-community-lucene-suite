"""Fills the Page Builder areas of the home, shop and search pages. Skips a page whose area already has sections."""
from api import by_name, call
from data import CATEGORIES


def build(page, lang, sections):
    """Adds sections with their widgets to the page's "main" area.

    `sections` is a list of (section type, section properties, [(zone index, widget type, widget properties)]).
    """
    base = f"/web-pages/{page}/language/{lang}/page-builder"
    config = call("GET", f"{base}/configuration")
    area = next((a for a in config["editableAreas"] if a["identifier"] == "main"), None)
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
    ])
    build(page("shop"), lang, [
        ("Heartwood.Band", {}, [(0, shelf, {"Category": ref(slug), "Count": 4}) for slug in categories]),
    ])
    search = ref("search")
    build(page("search"), lang, [
        ("Heartwood.Band", {}, [(0, "Heartwood.SearchSwitcher", {}), (0, "XperienceCommunity.LuceneSuite.SearchBox", {
            "Search": "Store", "ResultsPage": search, "Label": "Search", "Placeholder": "Gouges, chucks, bowl blanks"})]),
        ("Heartwood.Sidebar", {}, [
            (0, "XperienceCommunity.LuceneSuite.SearchFilters", {"Search": "Store"}),
            (1, "XperienceCommunity.LuceneSuite.SearchResults", {"Search": "Store", "ShowRuleOutput": True, "ShowDidYouMean": True,
                                                                  "ShowCount": True, "ShowPagination": True}),
        ]),
    ])


if __name__ == "__main__":
    main()
