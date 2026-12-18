"""Creates the Heartwood content model: taxonomies with tags, and the reusable and page content types.

Idempotent: existing taxonomies, tags, types and fields (matched by name) are left as they are.
"""
from api import all_items, by_name, call
from data import CATEGORIES as CATEGORY_PAGES, PROJECTS

CATEGORIES = [category[0] for category in CATEGORY_PAGES]



def ensure_taxonomy(name, display_name, tags):
    """Creates the taxonomy and its tags if missing; returns the taxonomy id."""
    taxonomy = by_name("/taxonomies", name) or call("POST", "/taxonomies", {"name": name, "displayName": display_name})
    for order, tag in enumerate(tags, start=1):
        code = name.split(".")[-1] + "." + "".join(ch for ch in tag.title() if ch.isalnum())
        try:
            call("POST", "/tags", {"name": code, "displayName": tag, "order": order, "taxonomyId": taxonomy["id"]})
        except RuntimeError as error:
            if "NameAlreadyExists" not in str(error):
                raise
    return taxonomy["id"]


def ensure_type(name, display_name, kind, icon, **extra):
    """Creates the content type if missing; returns its id."""
    found = by_name("/content-types", name)
    if found:
        return found["id"]
    body = {"$type": kind, "name": name, "displayName": display_name, "iconName": icon, **extra}
    return call("POST", "/content-types", body)["id"]


def field(type_id, name, data_type, caption, component, required=False, **extra):
    """Adds a visible field to a content type; skips it when a field of that name exists."""
    body = {"$type": "Field", "name": name, "dataTypeName": data_type, "caption": caption,
            "visible": True, "required": required, "formComponent": component, **extra}
    try:
        call("POST", f"/content-types/{type_id}/fields", body)
    except RuntimeError as error:
        if "DuplicateFieldName" not in str(error):
            raise


def text(rows=None):
    """Text input, or a text area when `rows` is given."""
    if rows:
        return {"name": "Kentico.Administration.TextArea", "properties": {"copyButtonVisible": False, "minRowsNumber": rows, "maxRowsNumber": rows * 3}}
    return {"name": "Kentico.Administration.TextInput", "properties": {}}


def tags(taxonomy_id, max_tags=None):
    """Tag selector over one taxonomy."""
    return {"name": "Kentico.Administration.TagSelector", "properties": {"taxonomyGroup": [taxonomy_id], "maxSelectedTagsCount": max_tags}}


def items(type_id, max_items=None):
    """Content item selector limited to one content type."""
    return {"name": "Kentico.Administration.ContentItemSelector",
            "properties": {"selectionType": "contentTypes", "allowedContentItemTypeIdentifiers": [type_id], "maximumItems": max_items}}


RICH = {"name": "Kentico.Administration.RichTextEditor", "properties": {}}
ASSET = {"name": "Kentico.Administration.ContentItemAssetUploader",
         "properties": {"isFormatConversionEnabled": False, "allowedExtensions": "jpg;jpeg;png;webp"}}


def main():
    """Creates the website channel and the whole model, and assigns the page types to the channel."""
    channel = by_name("/channels", "Heartwood") or call("POST", "/channels", {
        "$type": "Website", "name": "Heartwood", "displayName": "Heartwood Supply", "channelSize": "Standard",
        "primaryLanguageId": call("GET", "/languages")["items"][0]["id"], "domain": "heartwood.localhost:41413"})
    category = ensure_taxonomy("Heartwood.Category", "Shop category", CATEGORIES)
    project = ensure_taxonomy("Heartwood.Project", "Project type", PROJECTS)

    image = ensure_type("Heartwood.Image", "Image", "ReusableContent", "xp-picture")
    field(image, "ImageFile", "contentitemasset", "Image file", ASSET, required=True)
    field(image, "ImageAlt", "text", "Alternative text", text(), required=True, dataTypeSize=300)
    field(image, "ImageCredit", "text", "Credit", text(), dataTypeSize=300)

    product = ensure_type("Heartwood.Product", "Product", "ReusableContent", "xp-box")
    field(product, "ProductName", "text", "Name", text(), required=True, dataTypeSize=200)
    field(product, "ProductSku", "text", "SKU", text(), required=True, dataTypeSize=50)
    field(product, "ProductBrand", "text", "Brand", text(), required=True, dataTypeSize=100)
    field(product, "ProductPrice", "decimal", "Price (USD)", {"name": "Kentico.Administration.DecimalNumberInput", "properties": {}}, required=True, dataTypeSize=19, dataTypePrecision=2)
    # Optional: a product without a GBP price is not sold in the UK and stays out of the UK market's index.
    field(product, "ProductPriceGBP", "decimal", "Price (GBP)", {"name": "Kentico.Administration.DecimalNumberInput", "properties": {}}, dataTypeSize=19, dataTypePrecision=2)
    field(product, "ProductSummary", "longtext", "Summary", text(rows=2), required=True)
    field(product, "ProductDescription", "richtexthtml", "Description", RICH)
    field(product, "ProductImage", "contentitemasset", "Image", ASSET, required=True)
    field(product, "ProductCategory", "taxonomy", "Category", tags(category, 1), required=True)
    field(product, "ProductProjects", "taxonomy", "Project types", tags(project))

    page_kw = {"includeInRouting": True, "allowedInChannels": [channel["id"]]}
    landing = ensure_type("Heartwood.LandingPage", "Landing page", "Pages", "xp-layout", **page_kw)
    field(landing, "LandingPageTitle", "text", "Title", text(), required=True, dataTypeSize=200)

    category_page = ensure_type("Heartwood.CategoryPage", "Category page", "Pages", "xp-folder", **page_kw)
    field(category_page, "CategoryPageTitle", "text", "Title", text(), required=True, dataTypeSize=200)
    field(category_page, "CategoryPageIntro", "longtext", "Introduction", text(rows=2))
    field(category_page, "CategoryPageCategory", "taxonomy", "Category", tags(category, 1), required=True)
    field(category_page, "CategoryPageImage", "contentitemreference", "Image", items(image, 1))

    product_page = ensure_type("Heartwood.ProductPage", "Product page", "Pages", "xp-box", **page_kw)
    field(product_page, "ProductPageProduct", "contentitemreference", "Product", items(product, 1), required=True)

    journal = ensure_type("Heartwood.JournalPage", "Journal page", "Pages", "xp-newspaper", **page_kw)
    field(journal, "JournalPageTitle", "text", "Title", text(), required=True, dataTypeSize=200)
    field(journal, "JournalPageIntro", "longtext", "Introduction", text(rows=2))

    article = ensure_type("Heartwood.ArticlePage", "Article page", "Pages", "xp-l-list-article", **page_kw)
    field(article, "ArticleTitle", "text", "Title", text(), required=True, dataTypeSize=200)
    field(article, "ArticleSummary", "longtext", "Summary", text(rows=2), required=True)
    field(article, "ArticleBody", "richtexthtml", "Body", RICH, required=True)
    field(article, "ArticleImage", "contentitemreference", "Image", items(image, 1), required=True)
    field(article, "ArticleDate", "datetime", "Published", {"name": "Kentico.Administration.DateTimeInput", "properties": {}}, required=True)
    field(article, "ArticleProjects", "taxonomy", "Project types", tags(project))
    field(article, "ArticleProducts", "contentitemreference", "Products in this article", items(product, 4))

    # Page tree rules: home, shop, journal and search at the root; categories under the shop, products under
    # categories, articles under the journal.
    scopes = call("GET", f"/channels/{channel['id']}/scopes")
    root = next((scope for scope in scopes if scope.get("webPageId") is None), None)
    if root is None:
        call("POST", f"/channels/{channel['id']}/scopes", {"webPageId": None, "includeChildren": False, "allowedContentTypes": [landing, journal]})
    else:
        call("PATCH", f"/channels/{channel['id']}/scopes/{root['id']}", {"allowedContentTypes": [landing, journal]})
    for parent, child in [(landing, category_page), (category_page, product_page), (journal, article)]:
        try:
            call("POST", f"/content-types/{parent}/child", {"childContentTypeId": child})
        except RuntimeError as error:
            if "409" not in str(error) and "Already" not in str(error):
                raise

    print("model ready")


if __name__ == "__main__":
    main()
