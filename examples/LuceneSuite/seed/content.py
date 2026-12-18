"""Seeds the Heartwood content: images, products, pages and Page Builder widgets.

Idempotent by code name / URL slug: items and pages that already exist are reused, so a failed run can be rerun.
Run after model.py and download.py, with the sample running in Development.
"""
import datetime
import pathlib
import re

from api import all_items, by_name, call
from data import ARTICLES, CATEGORIES, GBP_PRICES, PRODUCTS
from photos import PHOTOS

IMAGES = pathlib.Path(__file__).parent / "images"


def code(text):
    """Code name from a display name: letters and digits only, words capitalized."""
    return "".join(word.capitalize() for word in re.findall(r"[A-Za-z0-9]+", text))


class Seeder:
    """Holds the ids looked up once and the items created so far."""

    def __init__(self):
        self.lang = call("GET", "/languages")["items"][0]["id"]
        self.workspace = call("GET", "/workspaces")["items"][0]["id"]
        self.channel = by_name("/channels", "Heartwood")["id"]
        self.types = {t["name"]: t["id"] for t in all_items("/content-types")}
        self.tags = {t["displayName"]: t["id"] for t in all_items("/tags")}
        self.items = {i["name"]: i["id"] for i in all_items("/content-items")}
        self.assets = {}

    def tag_refs(self, names):
        """Taxonomy field value for tag display names."""
        return [{"Identifier": self.tags[name]} for name in names]

    def upload(self, key, type_name, field):
        """Uploads a photo for an asset field; returns the field value."""
        path = (IMAGES / f"{key}.jpg").resolve()
        up = call("POST", "/assets/upload", {"filePath": str(path), "contentTypeId": self.types[type_name], "fieldName": field})
        # The asset name must carry the extension; the API derives the file type from it.
        return {"Identifier": up["id"], "Name": up["fileName"], "Extension": up["extension"], "Size": up["size"],
                "Width": up["width"], "Height": up["height"], "LastModified": up["lastModified"]}

    def item(self, type_name, name, display, fields):
        """Creates a reusable item unless one with the code name exists, publishing a draft left by a failed run; returns its id."""
        if name not in self.items:
            self.items[name] = call("POST", "/content-items", {
                "contentTypeId": self.types[type_name], "languageId": self.lang, "workspaceId": self.workspace,
                "displayName": display, "name": name, "fields": fields})["id"]
        else:
            self.publish(self.items[name])
        return self.items[name]

    def publish(self, item_id):
        """Publishes an item whose variant is still a draft, which happens when a create failed after the insert."""
        variant = call("GET", f"/content-items/{item_id}/language/{self.lang}")
        if variant["versionStatus"] != "Published":
            # Saving a variant through the API publishes it; resend its plain text fields.
            text = {k: v for k, v in variant["fields"].items() if isinstance(v, str)}
            call("PATCH", f"/content-items/{item_id}/language/{self.lang}", {"fields": text})

    def price_gbp(self, item_id, sku):
        """Sets an existing product's GBP price from GBP_PRICES when its variant holds another value; a product without one is left as it is.

        Saving the variant publishes it, so a product whose price already matches is not saved again.
        """
        if sku not in GBP_PRICES:
            return
        variant = call("GET", f"/content-items/{item_id}/language/{self.lang}")
        current = variant["fields"].get("ProductPriceGBP")
        # The API may answer the decimal as a number or a string; compare the amounts.
        if current is None or float(current) != GBP_PRICES[sku]:
            call("PATCH", f"/content-items/{item_id}/language/{self.lang}", {"fields": {"ProductPriceGBP": GBP_PRICES[sku]}})

    def image(self, key):
        """Image item for a photo key; returns its id."""
        name = "Image" + code(key)
        if name in self.items:
            self.publish(self.items[name])
        else:
            _, who, handle, alt = PHOTOS[key]
            self.item("Heartwood.Image", name, alt, {
                "ImageFile": self.upload(key, "Heartwood.Image", "ImageFile"),
                "ImageAlt": alt, "ImageCredit": f"{who} on Unsplash"})
        return self.items[name]

    def page(self, parent, type_name, display, slug, fields=None):
        """Creates a page under `parent` (None for the root) unless a page with the URL slug exists in the channel; returns its id."""
        found = call("GET", f"/web-pages?channelId={self.channel}&urlSlug={slug}&limit=1")["items"]
        if found:
            return found[0]["id"]
        created = call("POST", "/web-pages", {
            "parentWebPageId": parent, "channelId": self.channel, "contentTypeId": self.types[type_name],
            "languageId": self.lang, "displayName": display, "urlSlug": slug, "fields": fields or {}})
        return created.get("webPageId") or created.get("id")


def main():
    """Creates everything and prints the page ids the Page Builder step needs."""
    s = Seeder()
    products = {}
    for name, sku, brand, price, category, projects, photo, summary, description in PRODUCTS:
        product_code = "Product" + code(name)
        if product_code not in s.items:
            fields = {"ProductName": name, "ProductSku": sku, "ProductBrand": brand, "ProductPrice": price,
                      "ProductSummary": summary, "ProductDescription": description,
                      "ProductImage": s.upload(photo, "Heartwood.Product", "ProductImage"),
                      "ProductCategory": s.tag_refs([category]), "ProductProjects": s.tag_refs(projects)}
            if sku in GBP_PRICES:
                fields["ProductPriceGBP"] = GBP_PRICES[sku]
            s.item("Heartwood.Product", product_code, name, fields)
        else:
            # Products created before the UK market get their GBP price here.
            s.price_gbp(s.items[product_code], sku)
        products[name] = s.items[product_code]
    print("products", len(products))

    home = s.page(None, "Heartwood.LandingPage", "Home", "home", {"LandingPageTitle": "Heartwood Supply"})
    shop = s.page(None, "Heartwood.LandingPage", "Shop", "shop", {"LandingPageTitle": "Shop"})
    journal = s.page(None, "Heartwood.JournalPage", "Journal", "journal", {
        "JournalPageTitle": "Journal", "JournalPageIntro": "Techniques, projects and tool notes from the people who turn with what we sell."})
    search = s.page(None, "Heartwood.LandingPage", "Search", "search", {"LandingPageTitle": "Search"})

    categories = {}
    for tag, title, slug, intro, photo in CATEGORIES:
        categories[tag] = s.page(shop, "Heartwood.CategoryPage", title, slug, {
            "CategoryPageTitle": title, "CategoryPageIntro": intro,
            "CategoryPageCategory": s.tag_refs([tag]), "CategoryPageImage": [{"Identifier": s.image(photo)}]})
    for name, sku, brand, price, category, projects, photo, summary, description in PRODUCTS:
        s.page(categories[category], "Heartwood.ProductPage", name, re.sub(r"[^a-z0-9]+", "-", name.lower()).strip("-"),
               {"ProductPageProduct": [{"Identifier": products[name]}]})
    print("product pages done")

    articles = {}
    for title, slug, date, projects, photo, summary, body, product_names in ARTICLES:
        articles[slug] = s.page(journal, "Heartwood.ArticlePage", title, slug, {
            "ArticleTitle": title, "ArticleSummary": summary, "ArticleBody": body,
            "ArticleImage": [{"Identifier": s.image(photo)}],
            "ArticleDate": datetime.datetime.fromisoformat(date).isoformat(),
            "ArticleProjects": s.tag_refs(projects),
            "ArticleProducts": [{"Identifier": products[n]} for n in product_names]})
    print("articles", len(articles))

    call("PATCH", f"/channels/{s.channel}", {"$type": "Website", "homePage": "/home"})
    print({"home": home, "shop": shop, "search": search, "journal": journal, "categories": categories, "featured": articles["your-first-bowl"]})


if __name__ == "__main__":
    main()
