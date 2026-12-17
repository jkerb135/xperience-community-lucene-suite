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
