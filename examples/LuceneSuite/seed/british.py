"""Seeds the British English store: the en-GB content language (falling back to English), en-GB variants of every product, product page and
journal article with British spellings (BRITISH_SPELLINGS in data.py) and the product's GBP price, and an en-GB variant of the search page
over the declared search "Store en-GB".

Idempotent: the language and variants that exist are left as they are, except a product's GBP price, which is set again when it differs.
Run after model.py (which adds the GBP price field), content.py and pagebuilder.py, with the sample running in Development, then restart the site: on startup it creates the HeartwoodUK
index over en-GB once the language exists, and the British spelling synonyms.
"""
import json
import re

from api import all_items, by_name, call
from content import code
from data import ARTICLES, BRITISH_SPELLINGS, GBP_PRICES, PRODUCTS
from pagebuilder import search_page

LANGUAGE = "en-GB"
SEARCH = "Store en-GB"
SPELLING = re.compile(r"\b(" + "|".join(BRITISH_SPELLINGS) + r")\b", re.IGNORECASE)


def british(text):
    """`text` with each US spelling of BRITISH_SPELLINGS replaced by the British one, keeping a leading capital."""
    def swap(match):
        word = match.group(0)
        spelled = BRITISH_SPELLINGS[word.lower()]
        return spelled.capitalize() if word[0].isupper() else spelled
    return SPELLING.sub(swap, text)


def british_fields(fields):
    """A copy of variant fields with British spellings in every text value; references, assets, numbers and dates are kept as they are.

    The API reads references and assets back as JSON text but takes them only as lists, so those values are parsed into lists.
    """
    return {name: _reference(value) if _is_reference(value) else british(value) if isinstance(value, str) else value
            for name, value in fields.items()}


def _is_reference(value):
    """Whether a field value is a reference or asset list the API returned as JSON text."""
    return isinstance(value, str) and value.startswith("[") and isinstance(_reference(value), list)


def _reference(value):
    """The list a JSON reference or asset value holds, or None when the text is not JSON."""
    try:
        return json.loads(value)
    except ValueError:
        return None


def ensure_language(english_id):
    """Creates the en-GB language, falling back to English, unless it exists; returns its id."""
    found = by_name("/languages", LANGUAGE)
    if found:
        return found["id"]
    created = call("POST", "/languages", {"name": LANGUAGE, "displayName": "English (UK)", "cultureFormat": "en-GB", "isDefault": False,
                                          "fallbackLanguageId": english_id, "flagIconName": "xp-flag-united-kingdom"})
    print("language", LANGUAGE)
    return created["id"]


def existing(path):
    """The variant at `path`, or None when the language has no variant (404)."""
    try:
        return call("GET", path)
    except RuntimeError as error:
        if "-> 404" not in str(error):
            raise
        return None


def product(item_id, sku, english, british_id):
    """Creates the product's en-GB variant from its English one, with British spellings and the GBP price, or corrects the price of one that exists."""
    path = f"/content-items/{item_id}/language/{british_id}"
    gbp = GBP_PRICES.get(sku)
    variant = existing(path)
    if variant is None:
        source = call("GET", f"/content-items/{item_id}/language/{english}")
        fields = british_fields(source["fields"])
        if gbp is not None:
            fields["ProductPriceGBP"] = gbp
        call("POST", path, {"displayName": british(source["displayName"]), "fields": fields})
        return "created"
    current = variant["fields"].get("ProductPriceGBP")
    # The API may answer the decimal as a number or a string; compare the amounts. Saving the variant publishes it.
    if gbp is not None and (current is None or float(current) != gbp):
        call("PATCH", path, {"fields": {"ProductPriceGBP": gbp}})
        return "priced"
    return "kept"


def page(slug, page_id, english, british_id, template=None):
    """Creates the page's en-GB variant from its English one, with British spellings and the English URL slug `slug`, unless it exists.

    The same slug keeps every page at the same path under the /en-GB prefix, which the store's language switch relies on.
    """
    path = f"/web-pages/{page_id}/language/{british_id}"
    if existing(path) is not None:
        return "kept"
    source = call("GET", f"/web-pages/{page_id}/language/{english}")
    body = {"displayName": british(source["displayName"]), "urlSlug": slug, "fields": british_fields(source["fields"])}
    # A page type on Page Builder needs a template when the variant is created: `template` when given, else the English page's.
    if template or source.get("pageTemplateName"):
        body["pageTemplateName"] = template or source["pageTemplateName"]
    return call("POST", path, body)["versionStatus"]


def main():
    """Creates the language and the variants, printing what each step did."""
    english = by_name("/languages", "en")["id"]
    british_id = ensure_language(english)
    channel = by_name("/channels", "Heartwood")["id"]
    items = {item["name"]: item["id"] for item in all_items("/content-items")}

    def page_id(slug):
        return call("GET", f"/web-pages?channelId={channel}&urlSlug={slug}&limit=1")["items"][0]["id"]

    for name, sku, *_ in PRODUCTS:
        print("product", sku, product(items["Product" + code(name)], sku, english, british_id))
        slug = re.sub(r"[^a-z0-9]+", "-", name.lower()).strip("-")
        print("product page", slug, page(slug, page_id(slug), english, british_id))
    for _, slug, *_ in ARTICLES:
        print("article", slug, page(slug, page_id(slug), english, british_id))

    # The search page's variant starts on the Search template; search_page sets its search to the British store's and adds the widgets.
    search = page_id("search")
    print("search page", page("search", search, english, british_id, template="Heartwood.SearchPage"))
    search_page(search, british_id, SEARCH)


if __name__ == "__main__":
    main()
