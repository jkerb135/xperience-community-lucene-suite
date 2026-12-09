---
title: Search activities
parent: Marketers
nav_order: 60
---

# Search activities for Kentico contacts

The Suite can log what tracked contacts search for and click as Kentico **custom activities**. Marketers see them in a contact's activity log and can use them in contact-group conditions and personalization.

Suite analytics stay identity-free. Activities are a separate, opt-in channel that exists only through Kentico's own contact tracking.

## Enabling

Installing or upgrading the Suite (schema version 7) adds three custom activity types, all **disabled**:

| Activity type | Code name (`SuiteActivityTypes`) | Logged when |
|---|---|---|
| Search performed | `lucenesuite_search` (`Search`) | A search is submitted with a non-empty query |
| Search without results | `lucenesuite_search_noresults` (`SearchNoResults`) | In addition to *Search performed*, when that search returned 0 hits |
| Search result clicked | `lucenesuite_resultclick` (`ResultClick`) | A tracked result link is clicked |

![Activity types filtered to "lucenesuite": Search performed, Search without results and Search result clicked, each Disabled and custom]({{ "/assets/images/activities/activity-types-disabled.png" | relative_url }})

To start logging, open **Contact management → Activity types**, open a type, check **Enabled** and save. This takes effect at once on every web-farm node, with no restart. Clear the box to stop.

![The Search performed activity type with Enabled checked after saving]({{ "/assets/images/activities/activity-type-enabled.png" | relative_url }})

The Suite creates each type once and never changes it again, so your Enabled choice, names and description survive upgrades.

When the [customer data platform](#customer-data-platform-preview) is enabled, the types are not created at all.

## Who is tracked

Kentico decides, not the Suite:
- Activities are logged only for the **current contact**, when the visitor has consented to tracking and the cookie level is *Visitor* or *All* (Kentico's [custom activity rules](https://docs.kentico.com/documentation/developers-and-admins/digital-marketing-setup/set-up-activities/custom-activities)).
- The Suite adds no gate of its own.
- It logs nothing for:
  - bots, prefetch/prerender requests and Page Builder preview;
  - searches with analytics tracking turned off;
  - calls without an HTTP request.

## Configuration scenarios

Whether anything reaches a contact's activity log depends on three things: Kentico's customer data platform, the activity type's **Enabled** flag, and the channel's cookie level.

| Customer data platform | Activity type | Channel default cookie level / consent | Result |
|---|---|---|---|
| Off | Disabled (the default) | Any | Nothing logged |
| Off | Enabled | *Essential*, and the visitor has not raised it through consent | Nothing logged: Kentico does not track the contact |
| Off | Enabled | *Visitor* or *All*, or raised by the visitor's consent | Activities appear in the contact's activity log |
| On | Not created | Any | Nothing logged; the types are not installed |
| On, enabled after the types were installed | Enabled | Any | Nothing logged; the types stay in the database and can be disabled or deleted |

With tracking in place, a contact's **Activities** tab shows the Suite activities next to Kentico's own page visits:

![A test contact's activity log: Searched for "coffee", Search without results "zzqxv", and Search result clicked "Coffee Plunger" (position 1), between Kentico page visits]({{ "/assets/images/activities/contact-activities.png" | relative_url }})

## What is logged

| Type | Title | Value | Comment | URL |
|---|---|---|---|---|
| Search performed | `Searched for "coffee grinder"` | `coffee grinder` | index name | results page, without its query string |
| Search without results | `Search without results: "decaf pods"` | `decaf pods` | index name | as above |
| Search result clicked | `Search result clicked: "Hario V60" (position 11)` | the search query | – | results page, without its query string; the clicked page is linked when it is a web page |

- **Query text is scrubbed** exactly as for analytics. E-mail addresses and long numbers become `{email}` / `{number}`, for example `mail {email}`.
- **Only submitted searches count.** Paging, facet changes (continuations of the same search) and empty "browse" searches log nothing.
- **Conversions** log no activity.
- **Texts** are cut to 250 characters, with control characters removed.

## Click text (events contract v2)

The click beacon can send the search `query` and the result `title` (optional, at most 100 characters each). The Suite widgets send both; custom UIs can add them to `ISearchInteractionLogger.LogClick(new SearchClick(..., queryText, resultTitle))` or to the `/lucenesuite/events` body. See [analytics-client-contract.md](analytics-client-contract) §3.

- Both values come from the browser and are **untrusted**. They are used only for the activity title and value and are never stored in Suite analytics. A forged beacon can only write text into the activities of the forging visitor's own contact.
- Without them, the click activity title falls back to the item GUID and has no value.

## Privacy note: Kentico's own page visits

Kentico's built-in **Page visit** and **Landing page** activities record the full URL of the results page, so `/site-search?q=…` is stored **with the raw query**, unscrubbed. That happens outside the Suite.

If visitors might type personal data into the search box, either exclude the results page from page-visit logging or customize Kentico's activity URL handling for it.

## Contact groups

Use Kentico's standard activity conditions (for example *Contact has performed activity* with type *Search performed*) or the `SuiteActivityTypes` constants in custom macro conditions.

Under the customer data platform, the Suite's activity types do not exist, so they are not available for activity conditions.

## Customer data platform (preview)

Kentico's [customer data platform](https://docs.kentico.com/documentation/developers-and-admins/digital-marketing-setup/customer-data-platform) is a preview feature. It cannot be turned off once a site enables it, and it does not support custom activities. The Suite follows Kentico's own switch: when the host calls `UseCustomerDataPlatform()` and `AddCustomerDataPlatform()`, the Suite turns off its search activities. There is no Suite setting for this.

With the customer data platform enabled, Kentico replaces **Contact management** with **Customer data management** (*Profiles*, *Segments*), so the Activity types application is no longer available:

![The admin home with the customer data platform enabled: Customer data management shows Profiles and Segments, and there is no Contact management]({{ "/assets/images/activities/customer-data-platform-dashboard.png" | relative_url }})

**Off under the customer data platform**

- **Search activities.** The three types are not installed, and nothing is logged for searches, searches without results or result clicks, even if the types already existed. The application log records one *Information* entry naming the skipped types.

**Keeps working**

- Identity-free search analytics, Search insights and reports
- Suggestions, item popularity and top clicked items
- Rules, synonyms, stopwords, index settings and typo tolerance
- The query tester and the widgets

