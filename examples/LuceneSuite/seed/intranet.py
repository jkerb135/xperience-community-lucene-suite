"""Seeds the intranet example: its website channel, the Heartwood.IntranetPage type and the pages, secured by member role, and the
Heartwood.StaffDocument type with two PDF documents in the Content hub, one for the HR team and one for every member.

Idempotent: the channel, types, fields, pages (matched by name and URL slug) and documents (matched by code name) that exist are
left as they are, and the channel's allowed types and home page are written only when they differ. Run through Heartwood's
Management API, after the intranet has started once: its member seeder creates the HRAdmin and BillingAdmin roles the pages and
documents require. Run it while the intranet is running, so Kentico's web farm copies the PDF files to the intranet, which reads
their text when it indexes them. The PDFs are written here, with text only; nothing is downloaded.
"""
import pathlib
import sys

from api import all_items, by_name, call
from model import ensure_type, field, text

CHANNEL = "HeartwoodIntranet"
PAGE_TYPE = "Heartwood.IntranetPage"
ROLES = ["HRAdmin", "BillingAdmin"]

RICH = {"name": "Kentico.Administration.RichTextEditor",
        "properties": {"configurationName": "Kentico.Administration.WebsitesStructuredContent"}}

# (parent slug or None, display name, URL slug, summary, body, access): access is None for a public page,
# [] for any signed-in member, or the member roles that open the page.
PAGES = [
    (None, "Heartwood intranet", "home", "News and policies for the Heartwood Supply team.",
     "<p>Welcome to the Heartwood Supply intranet. Find the staff handbook, the holiday calendar and your team's policies here.</p>", None),
    (None, "Holiday calendar", "holiday-calendar", "Workshop closures and public holidays this year.",
     "<p>The workshop closes for the winter break and on public holidays. Orders placed during a closure ship on the next working day.</p>", None),
    (None, "Staff handbook", "staff-handbook", "How we work: timesheets, safety and the workshop rules.",
     "<p>Record your timesheet every Friday. Wear eye protection at the lathe and keep the dust extraction running while turning.</p>", []),
    (None, "Human Resources", "human-resources", "Policies for the HR team.",
     "<p>Salary band reviews run each spring. Keep personnel files in the HR drive only.</p>", ["HRAdmin"]),
    ("human-resources", "Leave policy", "leave-policy", "Annual leave, parental leave and sabbaticals.",
     "<p>After five years staff may take a sabbatical of up to three months. Parental leave requests go to the HR team eight weeks ahead.</p>", ["HRAdmin"]),
    ("human-resources", "Payroll calendar", "payroll-calendar", "Pay dates and the payroll cutoff.",
     "<p>Submit overtime claims before the payroll cutoff on the twentieth.</p>", ["HRAdmin"]),
    (None, "Billing", "billing", "Procedures for the billing team.",
     "<p>Billing closes the ledger on the last working day of each month.</p>", ["BillingAdmin"]),
    ("billing", "Invoice approvals", "invoice-approvals", "Who approves supplier invoices and remittance runs.",
     "<p>Invoices above the approval limit need a second signature. The remittance run happens every second Thursday after the quarterly ledger reconciliation.</p>", ["BillingAdmin"]),
]

HOME_SLUG = "home"

DOCUMENT_TYPE = "Heartwood.StaffDocument"
PDF_ASSET = {"name": "Kentico.Administration.ContentItemAssetUploader",
             "properties": {"isFormatConversionEnabled": False, "allowedExtensions": "pdf"}}

# (code name, title, summary, access, pages): access is [] for any signed-in member, or the member roles that open the document.
# Each page is a list of lines. The HR document's phrase "confidential mediation panel" appears in no title, summary or page, so
# finding it shows that the PDF's own text was indexed, and only for the HR team.
DOCUMENTS = [
    ("GrievanceProcedure", "Grievance procedure", "How HR handles a formal grievance, from the first meeting to the appeal.", ["HRAdmin"], [
        ["Grievance procedure", "",
         "1. Raise the grievance in writing with your line manager within ten working days.",
         "2. HR arranges a meeting within five working days of receiving it."],
        ["3. If the meeting does not settle it, the case goes to a confidential mediation panel.",
         "4. The panel writes its decision within ten working days.",
         "5. You may appeal the decision once, to the managing director."],
    ]),
    ("WorkshopSafetyChecklist", "Workshop safety checklist", "The checks every member of staff makes before using the workshop machines.", [], [
        ["Workshop safety checklist", "",
         "Before starting a machine:",
         "- Check the guard is fitted and the spindle lock is released.",
         "- Start the dust extraction and wear eye protection."],
        ["After finishing:",
         "- Stop the machine and wait for the spindle to come to rest.",
         "- Sweep the bench and empty the extractor bag on Fridays."],
    ]),
]


def member_roles():
    """Returns the ids of the roles the pages require, by name; exits with the steps to follow when one is missing."""
    roles = {role["name"]: role["id"] for role in all_items("/member-roles")}
    missing = [name for name in ROLES if name not in roles]
    if missing:
        sys.exit(f"Member roles {', '.join(missing)} do not exist. Start the intranet once (dotnet run --project examples/Heartwood.Intranet) "
                 "with Heartwood:DemoMemberPassword set, so its member seeder creates them, then run this script again.")
    return roles


def ensure_channel(language_id):
    """Creates the intranet's website channel if missing; returns its id."""
    channel = by_name("/channels", CHANNEL) or call("POST", "/channels", {
        "$type": "Website", "name": CHANNEL, "displayName": "Heartwood Intranet", "channelSize": "Standard",
        "primaryLanguageId": language_id, "domain": "localhost:41435", "defaultCookieLevel": 1000})
    return channel["id"]


def allow_at_root(channel_id, type_id):
    """Lets the type be created at the channel's root (the channel setting and its root scope) and under itself."""
    channel = call("GET", f"/channels/{channel_id}")
    if type_id not in (channel.get("allowedContentTypes") or []):
        call("PATCH", f"/channels/{channel_id}", {"$type": "Website", "allowedContentTypes": [*(channel.get("allowedContentTypes") or []), type_id]})

    # The channel setting alone does not open the root: its scope lists the types allowed there.
    scopes = call("GET", f"/channels/{channel_id}/scopes")
    root = next((scope for scope in scopes if scope.get("webPageId") is None), None)
    if root is None:
        call("POST", f"/channels/{channel_id}/scopes", {"webPageId": None, "includeChildren": False, "allowedContentTypes": [type_id]})
    elif type_id not in (root.get("allowedContentTypes") or []):
        call("PATCH", f"/channels/{channel_id}/scopes/{root['id']}", {"allowedContentTypes": [*(root.get("allowedContentTypes") or []), type_id]})

    try:
        call("POST", f"/content-types/{type_id}/child", {"childContentTypeId": type_id})
    except RuntimeError as error:
        if "409" not in str(error) and "Already" not in str(error):
            raise


def page(channel_id, type_id, language_id, parent_id, display, slug, summary, body, access_roles):
    """Creates a page under `parent_id` (None for the root) unless a page with the URL slug exists in the channel; returns its id.

    `access_roles` is None for a public page, or the role ids that open it (empty for any signed-in member).
    """
    found = call("GET", f"/web-pages?channelId={channel_id}&urlSlug={slug}&limit=1")["items"]
    if found:
        return found[0]["id"]
    request = {"channelId": channel_id, "contentTypeId": type_id, "languageId": language_id, "displayName": display, "urlSlug": slug,
               "fields": {"Title": display, "Summary": summary, "Body": body}}
    if parent_id is not None:
        request["parentWebPageId"] = parent_id
    if access_roles is not None:
        request["accessSettings"] = {"isSecured": True, "roles": access_roles}
    created = call("POST", "/web-pages", request)
    return created.get("webPageId") or created.get("id")


def set_home_page(channel_id, home_id):
    """Points the channel's Home page setting at the home page's tree path, read from the API, unless it already does."""
    tree_path = call("GET", f"/web-pages/{home_id}")["treePath"]
    if call("GET", f"/channels/{channel_id}").get("homePage") != tree_path:
        call("PATCH", f"/channels/{channel_id}", {"$type": "Website", "homePage": tree_path})
    return tree_path


def pdf(pages):
    """Returns a PDF file, as bytes, with one A4 page per list of text lines, set in Helvetica 12 pt.

    Uses no library: the file holds a catalog, a page tree, the standard Helvetica font, and one page with one content stream per
    page, followed by the cross-reference table. Lines must be Latin-1 text.
    """
    def escape(line):
        return line.replace("\\", "\\\\").replace("(", "\\(").replace(")", "\\)")

    objects = ["<< /Type /Catalog /Pages 2 0 R >>", None, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"]
    kids = []
    for lines in pages:
        text = "BT /F1 12 Tf 16 TL 72 770 Td " + " ".join(f"({escape(line)}) Tj T*" for line in lines) + " ET"
        objects.append(f"<< /Length {len(text.encode('latin-1'))} >>\nstream\n{text}\nendstream")
        objects.append(f"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R >> >> "
                       f"/Contents {len(objects)} 0 R >>")
        kids.append(f"{len(objects)} 0 R")
    objects[1] = f"<< /Type /Pages /Kids [{' '.join(kids)}] /Count {len(kids)} >>"

    out = bytearray(b"%PDF-1.4\n")
    offsets = []
    for number, body in enumerate(objects, start=1):
        offsets.append(len(out))
        out += f"{number} 0 obj\n{body}\nendobj\n".encode("latin-1")
    xref = len(out)
    out += f"xref\n0 {len(objects) + 1}\n0000000000 65535 f \n".encode("ascii")
    out += "".join(f"{offset:010d} 00000 n \n" for offset in offsets).encode("ascii")
    out += f"trailer\n<< /Size {len(objects) + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n".encode("ascii")
    return bytes(out)


def document(type_id, language_id, workspace_id, existing, name, title, summary, access_roles, pages):
    """Creates a staff document with its PDF unless an item with the code name exists; returns its id.

    The PDF is written to `images/generated` (inside the Management API's asset upload directory), uploaded, then deleted.
    `access_roles` are the role ids that open the document; empty for any signed-in member.
    """
    if name in existing:
        return existing[name]
    # The Management API uploads only from its asset upload directory, ~/seed/images.
    folder = pathlib.Path(__file__).parent / "images" / "generated"
    folder.mkdir(exist_ok=True)
    path = folder / f"{name}.pdf"
    path.write_bytes(pdf(pages))
    try:
        up = call("POST", "/assets/upload", {"filePath": str(path.resolve()), "contentTypeId": type_id, "fieldName": "File"})
    finally:
        path.unlink(missing_ok=True)
    # The asset name must carry the extension; the API derives the file type from it.
    file = {"Identifier": up["id"], "Name": up["fileName"], "Extension": up["extension"], "Size": up["size"],
            "LastModified": up["lastModified"]}
    return call("POST", "/content-items", {
        "contentTypeId": type_id, "languageId": language_id, "workspaceId": workspace_id, "displayName": title, "name": name,
        "fields": {"Title": title, "Summary": summary, "File": file},
        "accessSettings": {"isSecured": True, "roles": access_roles}})["id"]


def main():
    """Creates the channel, the page type with its fields, the page tree rules and the pages, sets the home page, and creates the
    document type with its fields and the documents."""
    roles = member_roles()
    language_id = next(language["id"] for language in all_items("/languages") if language.get("name") == "en")
    channel_id = ensure_channel(language_id)

    type_id = ensure_type(PAGE_TYPE, "Intranet page", "Pages", "xp-l-list-article", includeInRouting=True, allowedInChannels=[channel_id])
    field(type_id, "Title", "text", "Title", text(), required=True, dataTypeSize=200)
    field(type_id, "Summary", "text", "Summary", text(rows=2), dataTypeSize=500)
    field(type_id, "Body", "richtexthtml", "Body", RICH)
    allow_at_root(channel_id, type_id)

    ids = {}
    for parent, display, slug, summary, body, access in PAGES:
        ids[slug] = page(channel_id, type_id, language_id, ids[parent] if parent else None, display, slug, summary, body,
                         None if access is None else [roles[name] for name in access])

    home = set_home_page(channel_id, ids[HOME_SLUG])

    document_type = ensure_type(DOCUMENT_TYPE, "Staff document", "ReusableContent", "xp-doc-inverted")
    field(document_type, "Title", "text", "Title", text(), required=True, dataTypeSize=200)
    field(document_type, "Summary", "text", "Summary", text(rows=2), dataTypeSize=500)
    field(document_type, "File", "contentitemasset", "File", PDF_ASSET, required=True)
    workspace_id = call("GET", "/workspaces")["items"][0]["id"]
    existing = {item["name"]: item["id"] for item in all_items("/content-items")}
    for name, title, summary, access, pages in DOCUMENTS:
        document(document_type, language_id, workspace_id, existing, name, title, summary, [roles[role] for role in access], pages)

    print("intranet ready; home page", home, "and", len(DOCUMENTS), "documents")


if __name__ == "__main__":
    main()
