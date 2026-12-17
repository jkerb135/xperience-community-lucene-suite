"""Minimal client for the Xperience Management API used by the seed scripts (development only)."""
import json
import os
import urllib.error
import urllib.request

BASE = os.environ.get("MANAGEMENT_API_URL", "http://localhost:41413/kentico-api/management/v1")
SECRET = os.environ["XBYK_MANAGEMENT_SECRET"]


def call(method, path, body=None, content_type=None):
    """Sends one request and returns the parsed JSON response (None for an empty body).

    Raises RuntimeError with the status and the API's error body when the call fails.
    """
    data = json.dumps(body).encode() if body is not None else None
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
