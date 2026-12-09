"""Deletes everything a seed run created for one brand prefix: pages, reusable items, content types, taxonomies
and the website channel. Development databases only; deletions cannot be undone.

Usage: python purge.py <Prefix> <channel code name> --yes
"""
import sys

from api import all_items, by_name, call


def main(prefix, channel_name):
    """Removes the prefix's objects in dependency order: pages, items, types, taxonomies, channel."""
    lang = call("GET", "/languages")["items"][0]["id"]
    channel = by_name("/channels", channel_name)
    types = [t for t in all_items("/content-types") if t["name"].startswith(prefix + ".")]
    type_ids = {t["id"] for t in types}

    if channel:
        # Deepest pages first: a page with children cannot be deleted.
        pages = sorted(all_items(f"/web-pages?channelId={channel['id']}"), key=lambda p: -p["treePath"].count("/"))
        for page in pages:
            call("DELETE", f"/web-pages/{page['id']}/language/{lang}")
        print("pages", len(pages))

    items = [i for i in all_items("/content-items") if i.get("contentTypeId") in type_ids]
    for item in items:
        call("DELETE", f"/content-items/{item['id']}/language/{lang}")
    print("items", len(items))

    if channel:
        call("DELETE", f"/channels/{channel['id']}")
        print("channel", channel_name)
    # Page types first: they reference the reusable types through their fields.
    for t in sorted(types, key=lambda t: t["$type"] != "Pages"):
        call("DELETE", f"/content-types/{t['id']}")
    print("types", len(types))

    for taxonomy in [x for x in all_items("/taxonomies") if x["name"].startswith(prefix + ".")]:
        for tag in all_items(f"/tags?taxonomyId={taxonomy['id']}"):
            call("DELETE", f"/tags/{tag['id']}")
        call("DELETE", f"/taxonomies/{taxonomy['id']}")
        print("taxonomy", taxonomy["name"])


if __name__ == "__main__":
    if len(sys.argv) != 4 or sys.argv[3] != "--yes":
        sys.exit(__doc__)
    main(sys.argv[1], sys.argv[2])
