---
name: Heartwood Supply
description: End Grain, a quiet gallery storefront for a fictional woodturning supply store whose search is the product.
colors:
  maple-ground: "#f7f3ec"
  maple-raised: "#fffdf9"
  maple-sunk: "#efe8dd"
  walnut-ink: "#3a2a1e"
  walnut-soft: "#6c5d50"
  rule: "#d9cebf"
  hairline: "#e6ddd0"
  photo-bed: "#ece4d8"
  sage: "#4c6a47"
  sage-tint: "#e9efe5"
  caption-ink: "#fbf8f3"
typography:
  display:
    fontFamily: "Newsreader, Georgia, serif"
    fontSize: "clamp(2.5rem, 5.5vw, 4.25rem)"
    fontWeight: 400
    lineHeight: 1.04
    letterSpacing: "-0.01em"
  headline:
    fontFamily: "Newsreader, Georgia, serif"
    fontSize: "clamp(2.25rem, 4.5vw, 3.25rem)"
    fontWeight: 400
    lineHeight: 1.05
  title:
    fontFamily: "Newsreader, Georgia, serif"
    fontSize: "1.75rem"
    fontWeight: 400
    lineHeight: 1.08
    letterSpacing: "-0.01em"
  section-title:
    fontFamily: "Newsreader, Georgia, serif"
    fontSize: "1.5rem"
    fontWeight: 400
    lineHeight: 1.08
  item-name:
    fontFamily: "Newsreader, Georgia, serif"
    fontSize: "1.25rem"
    fontWeight: 400
    lineHeight: 1.2
  body:
    fontFamily: "Public Sans, Helvetica Neue, Arial, sans-serif"
    fontSize: "1rem"
    fontWeight: 400
    lineHeight: 1.6
    fontFeature: "tnum"
  lede:
    fontFamily: "Public Sans, Helvetica Neue, Arial, sans-serif"
    fontSize: "1.25rem"
    fontWeight: 400
    lineHeight: 1.6
  label:
    fontFamily: "Public Sans, Helvetica Neue, Arial, sans-serif"
    fontSize: "0.875rem"
    fontWeight: 400
    lineHeight: 1.6
rounded:
  photo: "10px"
  pill: "999px"
spacing:
  gutter: "clamp(1.25rem, 3.5vw, 3rem)"
  section: "clamp(3rem, 7vw, 6rem)"
  max: "90rem"
  measure: "42rem"
components:
  search-input:
    backgroundColor: "{colors.maple-raised}"
    textColor: "{colors.walnut-ink}"
    typography: "{typography.lede}"
    rounded: "{rounded.pill}"
    height: "3.25rem"
    padding: "0 1.1rem"
  search-submit:
    backgroundColor: "{colors.walnut-ink}"
    textColor: "{colors.maple-ground}"
    rounded: "{rounded.pill}"
    height: "3.25rem"
    padding: "0 1.4rem"
  switcher-pill:
    backgroundColor: "{colors.maple-ground}"
    textColor: "{colors.walnut-ink}"
    typography: "{typography.label}"
    rounded: "{rounded.pill}"
    padding: "0.35rem 0.85rem"
  switcher-pill-current:
    backgroundColor: "{colors.walnut-ink}"
    textColor: "{colors.maple-ground}"
    rounded: "{rounded.pill}"
    padding: "0.35rem 0.85rem"
  pager-link:
    backgroundColor: "{colors.maple-ground}"
    textColor: "{colors.walnut-ink}"
    rounded: "{rounded.pill}"
    padding: "0.4rem 0.8rem"
  pager-link-current:
    backgroundColor: "{colors.walnut-ink}"
    textColor: "{colors.maple-ground}"
    rounded: "{rounded.pill}"
    padding: "0.4rem 0.8rem"
  facet-link-selected:
    textColor: "{colors.sage}"
    padding: "0.45rem 0"
  product-panel-image:
    backgroundColor: "{colors.photo-bed}"
    rounded: "{rounded.photo}"
  autocomplete-layer:
    backgroundColor: "{colors.maple-raised}"
    textColor: "{colors.walnut-ink}"
  autocomplete-option-active:
    backgroundColor: "{colors.sage-tint}"
    padding: "0.5rem 1rem"
---

# Design System: Heartwood Supply

## Overview

**Creative North Star: "End Grain"**

The store is a quiet gallery of turned work. A pale maple ground, walnut ink and wide margins hold the page still so the photographs carry all the color. Display and titles are set in a reading serif (Newsreader); text, prices and data in a plain grotesque (Public Sans) with tabular figures. Structure comes from thin rules and the 12-column module, not from boxes, fills or shadows.

Search is the product, so the pill search field is the strongest control on every page, sitting at full measure in the header. One quiet accent, sage, appears only where the visitor has made or is making a choice. Everything else is walnut on maple.

The world refuses the category default of a hero carousel over a row of equal product cards, and the hardware-store default of dense badges and prices in red.

**Key Characteristics:**
- Pale maple ground, walnut ink, no colored surfaces; photographs supply the color.
- Newsreader for display and titles, italic for section titles; Public Sans for text and data.
- Thin rules divide; nothing is boxed.
- Rounded corners belong to photographs; pills belong to search fields, the interface switcher and the pager.
- Two raised layers carry the only shadow: the autocomplete layer and the Burl panel.

## Colors

A warm, near-monochrome wood palette with a single muted green that marks choice.

### Primary
- **Sage Marker** (#4c6a47): the selected facet (text and a 2px underline), the focus ring (2px), and the Did you mean link. Nothing else.
- **Sage Tint** (#e9efe5): the active autocomplete option and text selection; the quiet companion of the marker, never a surface of its own.

### Neutral
- **Maple Ground** (#f7f3ec): the page background, header included.
- **Maple Raised** (#fffdf9): inside search fields and the raised layers (the autocomplete layer and the Burl panel).
- **Maple Sunk** (#efe8dd): the footer band.
- **Walnut Ink** (#3a2a1e): all text, the search button, the filled current pill.
- **Walnut Soft** (#6c5d50): secondary text: counts, meta, ledes, field labels, the italic half of the wordmark.
- **Rule** (#d9cebf): section rules, header and page-head borders, field and pill outlines.
- **Hairline** (#e6ddd0): list dividers inside the category index, facet lists and autocomplete groups.
- **Photo Bed** (#ece4d8): the placeholder behind product and thumbnail images while they load.
- **Caption Ink** (#fbf8f3): type set on a photograph, over a walnut gradient.

### Named Rules
**The Three Sage Uses Rule.** Sage is used for exactly three things: the selected facet, the 2px focus ring, and the Did you mean link. A fourth use is a defect.

**The Photographs Carry Color Rule.** No surface, badge or price is colored. If a screen needs color, it comes from a photograph.

## Typography

**Display Font:** Newsreader (with Georgia, serif), self-hosted, weights 400 to 600
**Body Font:** Public Sans (with Helvetica Neue, Arial, sans-serif), self-hosted, variable 100 to 900

**Character:** A bookish serif for anything that names a thing, and a neutral, numerate sans for anything you read or compare. Tabular figures run site-wide so prices align.

### Hierarchy
- **Display** (400, clamp(2.5rem, 5.5vw, 4.25rem), 1.04): page titles (h1), including the presentational Search title.
- **Headline** (400, clamp(2.25rem, 4.5vw, 3.25rem), 1.05): the title set on the feature photograph, max 22ch.
- **Title** (400, 1.75rem, 1.08): h2 in prose and journal entries; the product price on the detail page.
- **Section title** (400 italic, 1.5rem): section and facet-group titles, always under a 1px rule with 0.75rem above.
- **Item name** (400, 1.25rem, 1.2): product panel names, category index names, shelf titles.
- **Body** (400, 1rem, 1.6): running text; prose at 1.0625rem with a 42rem measure.
- **Lede** (400, 1.25rem): page intros in Walnut Soft, max 40rem; also the search input size.
- **Label** (400, 0.875rem): meta, counts, field labels and switcher pills, in Walnut Soft. Emphasis in Public Sans is weight 600, never caps.

### Named Rules
**The Italic Section Rule.** A section is introduced by an italic Newsreader title sitting on a 1px rule. That rule-and-italic pair is the only section device.

**The No Label Above Headings Rule.** Nothing sits above a heading: no kicker, no eyebrow, no category tag. Meta (dates, counts, categories) goes under the title it describes.

## Layout

A centered frame (max 90rem) with a fluid gutter (clamp(1.25rem, 3.5vw, 3rem)) used both as page padding and as grid gap. Composition sits on one 12-column module; the shipped spans are 3/9, 5/7 and 7/5 (feature photo 7, category index 5; product photo 7, text 5; journal photo 5, entry 7). Product panels fill an auto grid of min 16rem columns. Sections are separated by clamp(3rem, 7vw, 6rem). Reading text is held to 42rem.

The header is a three-part grid on the page ground: wordmark, search field taking the free width, then the Shop and Journal links. Below 56rem the search drops to its own full-width row under the wordmark and nav, and every column span collapses to full width.

**The Results First Rule.** Below 56rem, filters collapse behind a "Filters" disclosure (with the selected count) so the first result is near the top; from 56rem up they are always open and the summary is hidden.

**The One Search Box Rule.** On search pages under 56rem the header search box is hidden; the page's own search form is the interface being shown.

## Elevation & Depth

The system is flat. Depth comes from the rule hierarchy (Rule over Hairline) and from the three maple tones (sunk footer, ground page, raised fields), never from lifted cards.

### Shadow Vocabulary
- **Autocomplete lift** (`box-shadow: 0 20px 44px rgb(58 42 30 / 0.16)`): the raised layers: the autocomplete layer and the Burl panel, because they float over content.

### Named Rules
**The Single Shadow Rule.** The page's only shadow goes on the raised layers: the autocomplete layer and the Burl panel. Any other shadow is a defect.

## Shapes

Square by default. Photographs (product panels, feature and detail photos, journal photos, autocomplete and Burl thumbnails) take soft 10px corners; a credited photo keeps the corners on the image and sets the credit beneath it, square. Pills (999px) are reserved for interactive controls the visitor steers search with: the search field and its button read as one pill split between raised maple and walnut, the interface switcher pills, the pager, and Burl's launcher, composer and example questions. The 10px corner also goes on the raised layers: the autocomplete layer and the Burl panel. Rules are 1px; the only 2px lines are the selected facet underline and the focus ring.

**The Photo Corner Rule.** The 10px radius goes on photographs and on the raised layers: the autocomplete layer and the Burl panel. Pills are the exception: search fields, switcher, pager and Burl's controls.

## Components

### Search field (signature)
- **Shape:** a single pill (3.25rem tall): input with the left half-pill, submit with the right.
- **Input:** Maple Raised, 1px Rule border, 1.25rem text, placeholder in Walnut Soft; the clear button is redrawn as a walnut cross.
- **Submit:** Walnut Ink fill, Maple Ground text, weight 600.
- **Focus:** border turns Sage and a 2px Sage ring is drawn as an outline substitute.
- **Label:** a small Walnut Soft label above the field in the header; a bold field label above the page form.

### Autocomplete layer
- Raised maple, 1px Rule border, the site's one shadow, scrolls within min(70vh, 34rem).
- Groups (Searches, products, journal) open with an italic Newsreader heading in Walnut Soft, divided by hairlines.
- Query suggestions are one line: the typed part regular, the completion bold.
- Product rows: 4rem x 3rem thumbnail with photo corners, bold title, meta beneath, price right. Page rows: title, type and a two-line summary.
- The active option takes Sage Tint.

### Burl panel
- **Launcher:** a Walnut Ink pill, Maple Ground "Ask Burl" in weight 600, 3.25rem tall, fixed 1.5rem from the bottom-right (1rem below 56rem), with a 1px Maple Raised outline so it reads over photographs; hover darkens to #2a1e15.
- **Panel:** the second raised layer: Maple Raised, 1px Rule border, the autocomplete lift and the 10px corner; 24rem wide beside the page from 56rem, a modal bottom sheet (85dvh, top corners only, walnut scrim at 40%) below it.
- **Header:** "Burl" in italic Newsreader at item-name size, the provider line beneath in Label Walnut Soft, then "New conversation" and the walnut close cross; a 1px Rule beneath.
- **Transcript:** a list of turns under small "You" and "Burl" labels in Walnut Soft, divided by hairlines; plain text, no bubbles, avatars or typing dots. Results are the autocomplete rows; the search link is a weight 600 text link.
- **Composer:** the search pill with a one-to-four-line textarea and a walnut "Ask" half; a Label Walnut Soft "0 / 500" counter beneath. Example questions are outlined pills at Label size.

### Product panel
- Image first (4:3, photo corners, Photo Bed behind), then the Newsreader name, then a meta row with category left and price right in weight 600. No badges, no numbers, no card box.
- **Hover:** the name underlines.

### Feature photograph
- Walnut behind the image, 3:2 or 16:7, photo corners, title set on the photo in Caption Ink over a bottom walnut gradient. **Hover:** the title underlines.

### Chips: interface switcher and pager
- **Style:** pills with a 1px Rule outline on the ground, Label size, weight 500.
- **State:** the current interface or page is filled Walnut Ink with Maple Ground text; alternatives stay outlined. A "Built with" label sits beside the switcher.

### Facets
- Group title uses the italic section treatment. Options are full-width rows divided by hairlines with the count right-aligned in Walnut Soft.
- **Selected:** Sage text, weight 600, a 2px Sage underline; marked `aria-current`.

### Did you mean
- One Lede-size line between two Rule lines; the corrected term is the Sage link, weight 600.

### Navigation
- Wordmark in Newsreader 600, 1.6rem, with "Supply" in italic 400 Walnut Soft. Shop and Journal links in Public Sans 500, no underline at rest, underline on hover.

## Do's and Don'ts

### Do:
- **Do** keep sage (#4c6a47) to its three uses: the selected facet, the 2px focus ring, the Did you mean link.
- **Do** show hover as an underline only (1px, offset 0.2em) on text links, panel names and photo titles. The one exception is the walnut submit button, which darkens to #2a1e15.
- **Do** put the 10px radius on photographs and the pill on search fields, the switcher, the pager and Burl's launcher, composer and example buttons; leave everything else square.
- **Do** introduce sections with an italic Newsreader title on a 1px rule.
- **Do** align every block to the 12-column module and the shared gutter.
- **Do** show prices in full in weight 600 walnut, with tabular figures.
- **Do** collapse filters behind a "Filters" disclosure below 56rem, and hide the header search box on search pages there.

### Don't:
- **Don't** add a shadow anywhere except the raised layers: the autocomplete layer and the Burl panel.
- **Don't** place a label, kicker or eyebrow above a heading.
- **Don't** number products or results, or add sale badges, urgency, stock counts or social-proof counters.
- **Don't** color surfaces, prices or badges; color comes from photographs.
- **Don't** box content in cards or mark it with colored side stripes; divide with rules.
- **Don't** open a page with a hero carousel above a row of equal product cards.
