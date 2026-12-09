## 2026-12-08 · Did you mean is measured as shown, accepted and accepted-with-results
- Decided by: Claude (default; the designer has not answered)
- Why: the acceptance rate alone rewards clicks; accepted searches that found results measure whether the suggestion helped the visitor, which matches the stance of measuring success, not engagement.
- Rejected: acceptance rate only (cannot tell a helpful suggestion from a misleading one).
- Rests on: context-did-you-mean-reports.md (Ethical stance, Success); 18-02 host finding "Colom bia" → "color bia".

## 2026-12-08 · Search reports gets a Quality tile and per-query visibility
- Decided by: Claude (default; the designer has not answered)
- Why: the marketer's actions (synonym, block, fix content) are per query; a site-wide rate alone shows no query to act on.
- Rejected: tile only (no path from the number to an action).
- Rests on: context-did-you-mean-reports.md (Users, Success).

## 2026-12-08 · The design brief is confirmed: one "Did you mean helped" tile and a "Did you mean" query view
- Decided by: the designer
- Why: one success measure on the panel; the per-query view carries accepted and helped for action.
- Rejected: a second "accepted" tile.
- Rests on: design-brief-did-you-mean-reports.md.

## 2026-12-08 · Counts are stored per source, shown as totals only
- Decided by: the designer
- Why: lets a later quality floor for index-term corrections be decided from data without UI now.
- Rejected: no split; split with a UI filter.
- Rests on: 18-02 host finding "Colom bia" → "color bia".

## 2026-12-08 · Acceptance is linked to the showing search by its search id, not by continuing it
- Decided by: Claude
- Why: a continuation (same sid, next seq) makes the rollup count the logical search under the suggested text (CountedText takes the clicked or last row), so shown and accepted would land on different rows.
- Rejected: sid/seq continuation; carrying the typed text in the link.
- Rests on: RollupEngine.Segment and CountedText.
