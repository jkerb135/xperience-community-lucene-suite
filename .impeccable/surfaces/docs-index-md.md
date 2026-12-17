---
version: 1
slug: "docs-index-md"
primary_target: "docs/index.md"
related_targets: ["docs/_config.yml"]
---

## Scope

The GitHub Pages documentation site in `docs/` (all pages share one frame). Visitor mode: Read.

## Audience and job

Developers install, register and configure the packages and build against the public API. Marketers learn the Site search admin screens and what report numbers mean. Two first-class paths from the home page. Constraint: no Kentico visual identity; Jekyll + Just the Docs v0.12.0 on the existing Pages workflow; `analytics-test-vectors.json` stays at its path.

## Direction contract

THESIS: Precise reference documentation set like a technical specification: a field block heads every page, paragraphs carry margin numbers, admin screens are numbered figures. Refuses the default docs look of a tinted brand sidebar, rounded cards and a hero banner.

OWN-WORLD: Black ink on white, grey #5c5c5c for secondary text, #d9d9d9 hairlines, double rules under the header and the field block. Blue #0b3d91 only on links and controls. Archivo Narrow caps for labels and navigation, Source Serif 4 for reading text and headings, JetBrains Mono for code and paragraph numbers. Square corners, no shadows, no tints except the code-line highlight.

STORY: A developer sees the install path and is copying commands within one screen; a marketer sees the Marketers path and reaches the screen they are on. Both trust the numbers because every value is exact and tabular.

FIRST VIEWPORT: Sidebar left (site name over the Developers and Marketers groups, current page marked by a black bar). Top bar: search across the width, GitHub link right, double rule under. Home: title and one-sentence definition, then two equal columns, Developers and Marketers, each a numbered list of its pages with one line per page; primary action is the first item of each list. Content pages: field block (section, version, built against), title, reading column at 68ch with margin paragraph numbers.

FORM: Specification sheet, position 6 of the grounded list. seed:78e61bda97968a86

FINISH: unreviewed and undocumented is unfinished; this build ends with the finish review, the verdict, DESIGN.md, and every shipping raster carrying its provenance
