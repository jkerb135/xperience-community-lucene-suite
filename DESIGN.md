---
name: Lucene Suite documentation
description: Reference documentation for the Lucene Suite packages, set like a technical specification.
colors:
  ink: "#111111"
  paper: "#ffffff"
  mute-grey: "#5c5c5c"
  hairline: "#d9d9d9"
  control-blue: "#0b3d91"
  line-highlight: "#eef2f9"
typography:
  display:
    fontFamily: "Source Serif 4, Georgia, Times New Roman, serif"
    fontSize: "2.625rem"
    fontWeight: 600
    lineHeight: 1.15
    letterSpacing: "-0.01em"
  headline:
    fontFamily: "Source Serif 4, Georgia, Times New Roman, serif"
    fontSize: "1.5rem"
    fontWeight: 600
  title:
    fontFamily: "Source Serif 4, Georgia, Times New Roman, serif"
    fontSize: "1.1875rem"
    fontWeight: 600
  lede:
    fontFamily: "Source Serif 4, Georgia, Times New Roman, serif"
    fontSize: "1.25rem"
    fontWeight: 400
    lineHeight: 1.55
  body:
    fontFamily: "Source Serif 4, Georgia, Times New Roman, serif"
    fontSize: "1.0625rem"
    fontWeight: 400
    lineHeight: 1.65
  site-title:
    fontFamily: "Archivo Narrow, Arial Narrow, Roboto Condensed, sans-serif"
    fontSize: "1.375rem"
    fontWeight: 700
    letterSpacing: "0.04em"
  label:
    fontFamily: "Archivo Narrow, Arial Narrow, Roboto Condensed, sans-serif"
    fontSize: "0.8125rem"
    fontWeight: 600
    letterSpacing: "0.06em"
  nav:
    fontFamily: "Archivo Narrow, Arial Narrow, Roboto Condensed, sans-serif"
    fontSize: "0.9375rem"
    fontWeight: 500
  caption:
    fontFamily: "Archivo Narrow, Arial Narrow, Roboto Condensed, sans-serif"
    fontSize: "0.875rem"
    fontWeight: 500
    lineHeight: 1.45
  code:
    fontFamily: "JetBrains Mono, Consolas, SFMono-Regular, monospace"
    fontSize: "0.875rem"
    fontWeight: 400
    lineHeight: 1.7
  paragraph-number:
    fontFamily: "JetBrains Mono, Consolas, SFMono-Regular, monospace"
    fontSize: "0.75rem"
    fontWeight: 400
rounded:
  none: "0"
spacing:
  xs: "0.25rem"
  sm: "0.5rem"
  md: "0.75rem"
  lg: "1.5rem"
  xl: "2.5rem"
  margin-column: "5.5rem"
  measure: "68ch"
  nav-width: "17rem"
  content-width: "56rem"
components:
  field-block:
    backgroundColor: "{colors.paper}"
    textColor: "{colors.ink}"
    typography: "{typography.caption}"
    rounded: "{rounded.none}"
    padding: "0.75rem 0"
  nav-link-active:
    textColor: "{colors.ink}"
    typography: "{typography.nav}"
    rounded: "{rounded.none}"
  nav-group-label:
    textColor: "{colors.mute-grey}"
    typography: "{typography.label}"
  table-header:
    textColor: "{colors.mute-grey}"
    typography: "{typography.label}"
    padding: "0.5rem 0.75rem 0.5rem 0"
  code-inline:
    backgroundColor: "{colors.paper}"
    textColor: "{colors.ink}"
    rounded: "{rounded.none}"
    padding: "0.1em 0.3em"
  code-block:
    backgroundColor: "{colors.paper}"
    typography: "{typography.code}"
    rounded: "{rounded.none}"
    padding: "0.75rem 0"
  figure-caption:
    textColor: "{colors.ink}"
    typography: "{typography.caption}"
  path-item:
    textColor: "{colors.ink}"
    padding: "0.625rem 0"
  button-outline:
    backgroundColor: "{colors.paper}"
    textColor: "{colors.control-blue}"
    rounded: "{rounded.none}"
  button-primary:
    backgroundColor: "{colors.control-blue}"
    textColor: "{colors.paper}"
    rounded: "{rounded.none}"
---

# Design System: Lucene Suite documentation

## Overview

**Creative North Star: "The Specification Sheet"**

The documentation reads like a published technical specification: black ink on white paper, a bibliographic field block heading every content page, paragraphs numbered in the margin so any statement can be cited by link, and admin screenshots set as numbered figures. Authority comes from exactness and order, not from color or decoration. The site is a skin over Just the Docs v0.12.0 (remote theme): the theme supplies structure and search, and the Specification layer replaces its tints, rounding and shadows.

Density is that of a reference document: a 68ch reading column, tables with tabular figures, code blocks ruled top and bottom. Two audiences share one frame. The home page splits into two equal numbered paths, Developers and Marketers, and the sidebar lists both groups permanently expanded. Nothing on the site uses Kentico's visual identity; the community status is stated in the sidebar footer.

The world refuses the default docs look: no tinted brand sidebar, no rounded cards, no hero banner.

**Key Characteristics:**
- Black ink on white; blue only on links and controls.
- Double rules (4px double ink) under the header bar, under the field block and above the home paths.
- Archivo Narrow caps for labels and navigation, Source Serif 4 for reading text and headings, JetBrains Mono for code and paragraph numbers.
- Square corners everywhere; no drop shadows.
- Margin paragraph numbers ([0001]) and numbered figures (Fig. n) generated at load by `docs/assets/js/spec.js`.

**Known ceiling (not built; not part of the system yet):** figure callouts with reference numerals and leader lines; a full-bleed header rule; inline paragraph numbers on mobile; a NuGet link in the header (waits until the packages are published).

## Colors

A monochrome page with one working blue; the palette is ink, paper and two greys.

### Primary
- **Control Blue** (control-blue): links, sidebar child links, the outline/primary button, the focus ring, form accent color, heading anchor icons and the GitHub header link. Nothing that cannot be clicked or operated is blue.

### Neutral
- **Ink** (ink): body text, headings, the active-page bar, double rules, the sidebar rule, code-block rules, table header rules and figure frames.
- **Paper** (paper): every surface, including sidebar, code, tables, search and buttons at rest.
- **Mute Grey** (mute-grey): secondary text only: field-block terms, table headers, sidebar group labels, h4 labels, paragraph numbers, path descriptions, footer, search result previews.
- **Hairline** (hairline): inline-code boxes, table row rules, path-item rules, note frames, and the theme border color.
- **Line Highlight** (line-highlight): the one tint; highlighted code lines and text selection.

### Named Rules
**The Clickable Blue Rule.** Blue marks what can be clicked or operated, and nothing else. A blue heading, rule or label is a defect.

**The One Tint Rule.** Surfaces are white. The only tint is the pale line highlight, used for highlighted code lines and selection.

## Typography

**Display Font:** Source Serif 4 (with Georgia, Times New Roman)
**Body Font:** Source Serif 4 (with Georgia, Times New Roman)
**Label/Mono Font:** Archivo Narrow (with Arial Narrow, Roboto Condensed) for labels; JetBrains Mono (with Consolas) for code

**Character:** A bookish serif for everything that is read, a condensed grotesque in caps for everything that is scanned or operated, and a mono for everything that is copied or cited.

### Hierarchy
- **Display** (600, 2.625rem, 1.15, -0.01em): the page title (h1).
- **Headline** (600, 1.5rem): h2 sections, 2.5rem above.
- **Title** (600, 1.1875rem): h3, 2rem above. h2 to h4 balance their wrapping.
- **Lede** (400, 1.25rem, 1.55): the home page's one-sentence definition.
- **Body** (400, 1.0625rem, 1.65): reading text, paragraphs and lists capped at 68ch.
- **Label** (Archivo Narrow 600, caps, 0.06em): table headers and sidebar group labels at 0.8125rem; h4 and figure labels at 0.875rem; the GitHub header link at 0.9375rem. Grey except the figure label, which is ink, and the header link, which is blue.
- **Site title** (Archivo Narrow 700, caps, 1.375rem, 0.04em).
- **Navigation and fields** (Archivo Narrow, 0.9375rem nav, 0.875rem field block and captions, 1rem search input).
- **Code** (JetBrains Mono 0.875rem, 1.7 in blocks; inline code at 0.875em). Paragraph numbers and path counters in mono 0.75rem / 0.8125rem.

### Named Rules
**The Three Voices Rule.** Read in serif, scan in narrow caps, copy in mono. A family used outside its voice is a defect.

**The Exact Case Rule.** Identifiers keep their case even inside caps labels: code in a table heading drops the caps and tracking.

## Layout

Just the Docs frame: a 17rem sidebar and a 56rem content area. From 50rem the sidebar sits left with a 1px ink rule on its right; below 50rem it collapses to the theme menu, and the header bar with search stays visible on phones. The header bar carries search across the width and the GitHub link at the right, closed by the double rule; the sidebar title shares that height and rule.

Content pages open with the field block (Section, Built against, Source), then the title and the reading column. From 66.5rem the reading column is indented 5.5rem and the field block aligns with it; that margin holds the paragraph numbers. Below 66.5rem the numbers are hidden.

The home page has no field block: title, lede, then the two paths in two equal columns from 50rem (2.5rem gap), stacked below. Each path is a list with zero-padded mono counters (01, 02) in a 2.25rem column, a bold link and a grey one-line description, each item closed by a hairline.

Rhythm runs on 0.25 / 0.5 / 0.75 / 1.5 / 2.5rem steps: field items gap 0.25rem by 2.25rem, cells padded 0.5rem by 0.75rem, field block and tables 1.5rem off the text, figures 2rem, h2 2.5rem.

## Elevation & Depth

Flat. There are no drop shadows anywhere: the theme's shadows on code blocks, tables and buttons are removed. Depth and grouping come from rules: the double rule for frame boundaries, a single ink rule for structure (sidebar edge, code-block top and bottom, table header), and hairlines for rows and boxes. The active sidebar item's black bar is a 4px inset ink edge, a mark rather than an elevation.

### Named Rules
**The Ruled Not Raised Rule.** Separate with a rule, never with a shadow or a tinted panel. Double rule for the frame, ink rule for structure, hairline for rows.

## Shapes

Every corner is square (0): inline code, code blocks, tables, buttons, figures and notes. Screenshots sit in a 1px ink frame. Inline code sits in a 1px hairline box on white. Notes (blockquotes) are a hairline frame with no side bar.

## Components

### Field block
The page's bibliographic header. A definition list in Archivo Narrow 0.875rem: grey terms, semibold values, items in a wrapping row, closed by a double ink rule. Fields: Section (the parent page, linked; omitted on top-level pages), Built against (from `built_against` in `_config.yml`), Source (link to the page's Markdown on GitHub). Not shown on the home page.

### Navigation
- **Sidebar:** white, Archivo Narrow 0.9375rem; Developers and Marketers group headings in grey caps label; both groups always expanded with the expanders removed.
- **Active page:** ink text, bold, with a 4px ink bar on its left edge; no background tint.
- **Hover:** underline, no tint.
- **Header:** search input in Archivo Narrow 1rem; the GitHub link in blue caps label.
- **Footer:** "Lucene Suite is a community package. It is not made or supported by Kentico." in grey Archivo Narrow.

### Paragraph numbers
Every direct paragraph of the reading column gets an id and a mono [0001]-style anchor in the left margin (wide screens only), grey, blue and underlined on hover, hidden from assistive technology and the tab order.

### Figures
A paragraph holding only an image becomes a numbered figure: the screenshot in a 1px ink frame, then a caption in Archivo Narrow 0.875rem led by an ink caps label "Fig. n". The caption is the image's alt text; the image is then marked decorative so it is not read twice.

### Tables
Caps grey headers over a 2px ink rule, 1px hairline row rules, collapsed borders, no vertical rules, tabular figures, top-aligned cells at 0.9375rem. On phones cells tighten to 0.5rem, inline code wraps, and a hairline on the right edge signals a table that scrolls.

### Code
- **Blocks:** white, ruled top and bottom in ink, 0.75rem vertical padding, mono 0.875rem / 1.7; highlighted lines in the line highlight.
- **Inline:** hairline box, square, 0.875em.

### Home paths
Two equal numbered lists under a double rule, one per audience; the first item of each is its primary action.

### Buttons
Square, Archivo Narrow 600, 1px blue border, no shadow; primary fills blue. Defined as a theme override; no current page uses one.

## Do's and Don'ts

### Do:
- **Do** keep blue on links and controls only.
- **Do** close frame boundaries with the 4px double ink rule and separate rows with hairlines.
- **Do** set labels, table headers and navigation in Archivo Narrow caps (600, 0.06em tracking), and leave identifiers in their exact case.
- **Do** put admin screenshots in their own paragraph with descriptive alt text so they become numbered figures.
- **Do** keep reading text at 68ch and numbers in tables tabular.
- **Do** start every content page with the field block; keep `built_against` in step with Getting started.

### Don't:
- **Don't** use Kentico's logo, colors or visual identity, or style the site as official Kentico documentation.
- **Don't** add drop shadows, rounded corners or tinted panels; the only tint is the code-line highlight and selection.
- **Don't** use a tinted brand sidebar, cards or a hero banner.
- **Don't** add short caps labels above headings; caps labels name table columns, navigation groups, fields and figures.
- **Don't** let field codes or paragraph numbers into the prose; they live in the margin and the field block.
