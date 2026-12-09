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

| Activity type | Code name | Logged when |
|---|---|---|
| Search performed | `lucenesuite_search` | A search is submitted with a non-empty query |
| Search without results | `lucenesuite_search_noresults` | In addition to *Search performed*, when that search returned 0 hits |
| Search result clicked | `lucenesuite_resultclick` | A tracked result link is clicked |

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

Whether anything reaches a contact's activity log depends on three things: Kentico's customer data platform, the activity type's **Enabled** flag, and the channel's cookie level. The cookie level is set in **Channel management → (website channel) → Channel settings → Cookies → Default cookie level**; a visitor can raise it only through a tracking consent the site offers. Whether the customer data platform is on is decided in the site's code (see [Customer data platform](#customer-data-platform-preview)).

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

## Click text

A *Search result clicked* activity shows the search query and the clicked result's title only when the site's search page sends them with the click; the Suite's search widgets always do. Without them, the activity title shows the item's GUID instead of its title, and the activity has no value. Both texts come from the visitor's browser, are cut to 100 characters, and are used only in the activity, never in search analytics.

A site with its own search page, instead of the Suite's search widgets, needs a code change before click activities show the query and title.

A developer adds the query and the result title to the click the site's own search page sends.
[Send click text from a custom search page](analytics-client-contract#click-text-contract-v2)
{: .developer }

## Privacy note: Kentico's own page visits

Kentico's built-in **Page visit** and **Landing page** activities record the full URL of the results page, so a results page URL such as `/search?q=…` is stored **with the raw query**, unscrubbed. That happens outside the Suite, and the Suite's own search activities are not affected by it: they record the results page without its query.

If visitors might type personal data into the search box, those two activities should not be logged for search result pages. There is no admin setting for this; disabling the *Page visit* activity type would stop it on every page.

A developer changes the site's layout so Kentico logs no *Page visit* or *Landing page* for requests that carry a search query; the Suite's search activities keep working.
[Set up search page privacy](configuration#search-page-privacy)
{: .developer }

When it works, a contact's **Activities** tab shows *Searched for "…"* entries but no *Page visit* or *Landing page* entry for a results page URL with `?q=`.

## Contact groups

Use Kentico's standard activity conditions, for example *Contact has performed activity* with type *Search performed*.

Under the customer data platform, the Suite's activity types do not exist, so they are not available for activity conditions.

## Customer data platform (preview)

Kentico's [customer data platform](https://docs.kentico.com/documentation/developers-and-admins/digital-marketing-setup/customer-data-platform) is a preview feature. It cannot be turned off once a site enables it, and it does not support custom activities. The Suite follows Kentico's own switch, which is turned on in the site's code ([Getting started › Prerequisites](getting-started#prerequisites)): when the site enables the customer data platform, the Suite turns off its search activities. There is no Suite setting for this.

With the customer data platform enabled, Kentico replaces **Contact management** with **Customer data management** (*Profiles*, *Segments*), so the Activity types application is no longer available:

![The admin home with the customer data platform enabled: Customer data management shows Profiles and Segments, and there is no Contact management]({{ "/assets/images/activities/customer-data-platform-dashboard.png" | relative_url }})

**Off under the customer data platform**

- **Search activities.** The three types are not installed, and nothing is logged for searches, searches without results or result clicks, even if the types already existed.

**Keeps working**

- Identity-free search analytics, Search insights and reports
- Suggestions, item popularity and top clicked items
- Rules, synonyms, stopwords, index settings and typo tolerance
- The query tester and the widgets

### Related pages

- [Search reports](search-reports)
- [Configuration › Search page privacy](configuration#search-page-privacy)
- [Analytics client contract › Click text](analytics-client-contract#click-text-contract-v2)
