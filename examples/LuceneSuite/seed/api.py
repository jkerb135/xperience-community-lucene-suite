"""Minimal client for the Xperience Management API used by the seed scripts (development only)."""
import json
import mimetypes
import os
import urllib.error
import urllib.request
import uuid

BASE = os.environ.get("MANAGEMENT_API_URL", "http://localhost:41413/kentico-api/management/v1")
SECRET = os.environ["XBYK_MANAGEMENT_SECRET"]


def call(method, path, body=None, content_type=None):
    """Sends one request and returns the parsed JSON response (None for an empty body).

    `body` is sent as JSON, or as it is when it is bytes, which need a `content_type`.
    Raises RuntimeError with the status and the API's error body when the call fails.
    """
    data = body if body is None or isinstance(body, bytes) else json.dumps(body).encode()
    request = urllib.request.Request(BASE + path, data=data, method=method)
    request.add_header("Authorization", "Bearer " + SECRET)
    if data is not None:
        # PATCH endpoints accept JSON Merge Patch only.
        request.add_header("Content-Type", content_type or ("application/merge-patch+json" if method == "PATCH" else "application/json"))
    try:
        with urllib.request.urlopen(request, timeout=120) as response:
            raw = response.read()
            return json.loads(raw) if raw else None
    except urllib.error.HTTPError as error:
        raise RuntimeError(f"{method} {path} -> {error.code}: {error.read().decode()[:800]}") from None


def upload(type_id, field_name, file_name, content):
    """Uploads a file's bytes for an asset field of a content type and returns the field value.

    Raises RuntimeError when the type has no such field or the API refuses the file.
    """
    items = call("GET", f"/content-types/{type_id}")["formItems"]
    field_id = next((item["id"] for item in items if item.get("name") == field_name), None)
    if field_id is None:
        raise RuntimeError(f"content type {type_id} has no field {field_name}")
    boundary = uuid.uuid4().hex
    head = (f'--{boundary}\r\nContent-Disposition: form-data; name="file"; filename="{file_name}"\r\n'
            f"Content-Type: {mimetypes.guess_type(file_name)[0] or 'application/octet-stream'}\r\n\r\n")
    up = call("POST", f"/content-items/assets/content-type/{type_id}/field/{field_id}",
              head.encode() + content + f"\r\n--{boundary}--\r\n".encode(), f"multipart/form-data; boundary={boundary}")
    # The asset name must carry the extension; the API derives the file type from it. Only images have a width and height.
    value = {"Identifier": up["id"], "Name": up["fileName"], "Extension": up["extension"], "Size": up["size"], "LastModified": up["lastModified"]}
    return value if up.get("width") is None else {**value, "Width": up["width"], "Height": up["height"]}


def all_items(path):
    """Returns every item of a paginated list endpoint."""
    items, cursor = [], None
    while True:
        query = ("&" if "?" in path else "?") + "limit=100" + (f"&cursor={cursor}" if cursor else "")
        page = call("GET", path + query)
        items += page["items"]
        if not page.get("hasMore"):
            return items
        cursor = page["cursor"]


def by_name(path, name):
    """Returns the first item of a list endpoint whose name equals `name`, or None."""
    return next((item for item in all_items(path) if item.get("name") == name), None)
