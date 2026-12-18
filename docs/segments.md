---
title: Report segments
parent: Marketers
nav_order: 72
---

# Report segments

A segment names a group of visitors, such as *Signed-in members* or *Wholesale buyers*, so search reports can show how that group searches. A segment is a set of conditions, written with the same editor as a [rule's conditions](rules-and-synonyms#conditions), without actions.

Segments are global: one list for the whole site, not one per index.

## Open the segments

In the admin, open **Site search → Segments**, next to **Indexes**. The listing shows each segment's name, whether it is enabled, its conditions in words, and **Recorded since (UTC)**: the date the segment was first enabled, or *Not yet*.

| Task | Permission |
|---|---|
| See the list and open a segment read-only | Site search → **View** |
| Create, edit, enable, disable and delete segments | Site search → **Manage report segments** |

Without **Manage report segments**, the listing has no **New segment** button and no delete action, and a segment opens read-only. The server checks the permission on every save, check and delete, so hidden buttons are not the only guard.

## Create a segment

Select **New segment**, then fill in:

- **Name**: what reports call the segment, up to 200 characters.
- **Enabled**: whether searches are counted for the segment.
- **Conditions**: the visitors the segment describes, in Any/All groups like a rule's. A search belongs to the segment when the conditions match, as they would for a rule on the same search.

Every condition a rule can use works in a segment, the built-in ones and those your developers registered, except *Query matches a field value*: it reads the searched index's fields, and a segment belongs to no index. Saving a segment that has one is refused at that condition with *Segments can't use this condition.* Saving checks the conditions as a rule's save does, so a contact group or member role that doesn't exist is refused at its field.

Useful conditions for segments:

- *Contact group*: visitors in a contact group, for example `HeartwoodSearchers`.
- *Signed-in member* and *Member is in role*: visitors signed in as members, or members with a role. See [Rules and synonyms › Members](rules-and-synonyms#members).
- *Query text* and *Facet value*: searches for a topic, or within a category.

## Enable, disable and delete

At most **20** segments can be enabled at a time. Enabling a 21st is refused with *At most 20 segments can be enabled. Disable another segment first.*; it can still be saved disabled.

**Recorded since** is set the first time a segment is saved enabled and never moves afterward: disabling a segment and enabling it again keeps its start date, so reports can tell when counting began.

Delete a segment with the delete action on its row. The confirmation names the segment; its report data is deleted with it. Rules and searches are not affected.

## What is logged and stored

Each save and delete writes one line to the event log (source `LuceneSuite`, codes `SEGMENT_SAVE` and `SEGMENT_DELETE`) with the segment's name, clipped to 100 characters, and its ID. Conditions are not logged.

A segment stores only its name, its conditions and its dates. Nothing about the visitors it matches, such as a member's name, email or roles, is stored with it.

Segments are part of the CI/CD repository, like rules, so they deploy with the site's other admin objects.
