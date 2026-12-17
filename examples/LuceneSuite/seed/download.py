"""Downloads the seed photos from Unsplash's image CDN into ./images and writes ./images/CREDITS.md.

Skips files that already exist. Photos are free to use under the Unsplash License.
"""
import pathlib
import urllib.request

from photos import PHOTOS

OUT = pathlib.Path(__file__).parent / "images"


def main():
    """Fetches every photo at 1400 px wide, JPEG quality 70, and writes the credits file."""
    OUT.mkdir(exist_ok=True)
    for key, (photo, *_rest) in PHOTOS.items():
        target = OUT / f"{key}.jpg"
        if not target.exists():
            url = f"https://images.unsplash.com/{photo}?w=1400&q=70&fm=jpg&fit=max"
            with urllib.request.urlopen(url, timeout=60) as response:
                target.write_bytes(response.read())
    lines = ["# Photo credits", "", "All photos are from [Unsplash](https://unsplash.com) under the [Unsplash License](https://unsplash.com/license).", ""]
    lines += [f"- `{key}.jpg`: {alt}. Photo by [{name}](https://unsplash.com/@{handle})"
              for key, (_, name, handle, alt) in PHOTOS.items()]
    (OUT / "CREDITS.md").write_text("\n".join(lines) + "\n", encoding="utf-8")
    print(len(PHOTOS), "photos ready,", sum(f.stat().st_size for f in OUT.glob("*.jpg")) // 1024, "KB")


if __name__ == "__main__":
    main()
