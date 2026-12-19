## 2026-12-08 · The store is a woodturning supply store named Heartwood Supply
- Decided by: the designer
- Why: Woodturning is the designer's hobby. It gives categories, project types, brands and prices that facet well, and misspellable tool names (gouge, skew, scroll chuck) that exercise typo tolerance and Did you mean.
- Rejected: The outdoor-gear store Northbound Outfitters (replaced; its content was deleted and reseeded).
- Rests on: the designer's answer in conversation, 2026-12-08

## 2026-12-08 · The catalog has no cart or checkout
- Decided by: the designer
- Why: The Suite searches content, so cart and orders add code without showing any Suite feature.
- Rejected: Kentico Digital Commerce.
- Rests on: the designer's answer in conversation, 2026-12-08

## 2026-12-08 · Item autocomplete is built in the sample on ISuiteSearchService, not added to the Suite
- Decided by: Claude, default
- Why: The Suite's suggest endpoint returns query texts only. Building item autocomplete on the public search API shows the customization path without adding public API that one sample would be the only caller of.
- Rejected: A new Suite endpoint with view hooks (new public surface with one caller).
- Rests on: docs/suggestions.md; src/XperienceCommunity.Lucene.Suite.Widgets/PublicAPI.Shipped.txt

## 2026-12-08 · One index covers products and journal articles
- Decided by: Claude, default
- Why: Global search means one box over the whole site; a content-type facet separates products from articles.
- Rejected: Separate product and journal indexes (listed as an open question).
- Rests on: context-heartwood.md, Product

## 2026-12-08 · The storefront's look is End Grain
- Decided by: the designer
- Why: A quiet gallery on a pale maple ground lets the turned work and the photographs lead.
- Rejected: Shop Floor (dark garage, amber, condensed caps); Hardware Catalog (cream stock, oxblood, Fraunces). Both were shown as comps over the same pages.
- Rests on: the designer's pick in conversation, 2026-12-08; the three comps were drafted by hand, with no concept roll behind them.

## 2026-12-08 · Products carry no index numbers
- Decided by: Claude, default
- Why: The numbered keys belonged to the park-brochure look; in End Grain they compete with the photographs, and a result's position says nothing a visitor needs.
- Rejected: Keeping the keys as small badges.
- Rests on: .impeccable/surfaces/views.md, Direction contract

## 2026-12-19 · The store's chat assistant is named Burl
- Decided by: Josh (name may be anything after the site except "Woody"); Claude picked Burl
- Why: A burl is the knotted growth woodturners prize, so the name belongs to the craft without a mascot or a person's name.
- Rejected: "Ask Heartwood" (reads as a feature label, not a name); "Woody" (excluded by Josh).
- Rests on: conversation, 2026-12-19

## 2026-12-19 · Burl answers only from the store's search index, through one read-only tool
- Decided by: Josh
- Why: The sample shows a chat bot on the Suite's public search API; one read-only tool keeps prompt injection in product text from causing any write, and admin data (reports, rules) never reaches visitors.
- Rejected: Exposing the Suite's admin AI functions to visitors; running the text-to-filters feature from the tool (a second model call to interpret what the assistant's model already read).
- Rests on: conversation, 2026-12-19; .paul/ROADMAP.md, "Heartwood chat assistant Burl"

## 2026-12-19 · Burl's limits are 20 messages an hour, 500 characters and 10 turns
- Decided by: Claude, default
- Why: Enough for a shopping conversation, small enough that a public demo cannot run up model costs; the values live in Heartwood's configuration.
- Rejected: No limits (a public endpoint calling a paid model); a global limit only (one visitor could exhaust it for everyone).
- Rests on: context-heartwood.md, Constraints

## 2026-12-19 · Burl is labeled as AI, names its provider and has no persona
- Decided by: Claude, default
- Why: Prevents undisclosed AI, anthropomorphic manipulation and simulated understanding; the visitor knows where their words go.
- Rejected: A character avatar with a personality; hiding the provider.
- Rests on: context-heartwood.md, Ethical stance

## 2026-12-19 · Burl never opens or nudges on its own and does not store conversations
- Decided by: Claude, default
- Why: An auto-opening or pulsing assistant is attention exploitation, and a stored transcript is personal data the sample has no use for.
- Rejected: Opening on the first visit; an unread badge; keeping transcripts for review.
- Rests on: context-heartwood.md, Ethical stance

## 2026-12-19 · Artifacts for Burl
- Decided by: Claude, default
- Why: The panel is a new surface, so it gets an impeccable shape and a build; the copy (labels, limits, empty and error states) is written with it; the accessibility checks go into the phase's verification.
- Rejected: A separate journey document (one short loop: open, ask, follow a link).
- Rests on: .paul/ROADMAP.md, phases 58–60

## 2026-12-19 · Burl's panel is the store's second raised layer
- Decided by: Claude, default
- Why: A panel floating over the page needs the same lift and corner as the autocomplete layer to read as above the content; a flat bordered box over photographs loses its edge.
- Rejected: A flat panel with only a Rule border; a full-height side drawer that pushes the page.
- Rests on: DESIGN.md, Elevation & Depth and Shapes; .paul/phases/59-burl-ui/burl-ui-shape.md

## 2026-12-19 · Burl's conversation is a transcript, not chat bubbles
- Decided by: Claude, default
- Why: End Grain divides with rules and never boxes content; labeled turns between hairlines keep the panel in the store's language and avoid a persona.
- Rejected: Colored speech bubbles; an avatar beside each answer.
- Rests on: DESIGN.md, Don'ts; context-heartwood.md, Ethical stance

## 2026-12-19 · Burl's result links come from the search, never from the model's text
- Decided by: Claude, default
- Why: A row built from a returned document always points at a real page; model text is shown as plain text, so it can name nothing it can link to and inject no markup.
- Rejected: Rendering Markdown links from the answer.
- Rests on: context-heartwood.md, Ethical stance

## 2026-12-19 · Burl keeps its transcript in the tab's sessionStorage only
- Decided by: Claude, default
- Why: Following a result link loads a new page; the transcript must survive that, and must not outlive the tab or reach the server.
- Rejected: No persistence (every link loses the conversation); localStorage (keeps it after the visit).
- Rests on: context-heartwood.md, Ethical stance

## 2026-12-19 · Burl's replies arrive whole, not streamed
- Decided by: Claude, default
- Why: One complete reply gives one screen reader announcement and lets the server check the rows before anything is shown.
- Rejected: Token streaming (repeated announcements, partial text before the rows exist).
- Rests on: .paul/phases/59-burl-ui/burl-ui-shape.md, Accessibility

## 2026-12-19 · Burl searches with the visitor's own access
- Decided by: Claude, default
- Why: Burl must find what the search page finds for the same visitor; the library has no public way to run a visitor search as signed out, and adding one for a sample is not justified.
- Rejected: Public-only results for everyone (needs a new library option); hiding Burl from signed-in members.
- Rests on: context-heartwood.md, Ethical stance

## 2026-12-19 · Burl's questions are recorded in search analytics like the search box's
- Decided by: Josh
- Why: A chat question is the same first-party site search as a typed query; Search reports must show what shoppers asked, under its own source, with clicks that count. Text is masked at capture like the search box's, and redacting anything else personal is the site developer's job, as for Kentico's activities and form submissions.
- Rejected: Recording the model's keywords (reports would show words no visitor typed); not recording chat searches (chat would be invisible as a channel).
- Rests on: context-heartwood.md, Ethical stance
