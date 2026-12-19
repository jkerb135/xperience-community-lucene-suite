---
title: Search activities
parent: Marketers
nav_order: 60
---

# Search activities for Kentico contacts

The Suite can log what tracked contacts search for and click as Kentico **custom activities**. Marketers see them in a contact's activity log and can use them in contact-group conditions and personalization.

Suite analytics stay identity-free. Activities are a separate, opt-in channel that exists only through Kentico's own contact tracking.

## Enabling

Installing the Suite, or upgrading it from a version without search activities, adds three custom activity types, all **disabled**:

| Activity type | Code name | Logged when |
|---|---|---|
| Search performed | `lucenesuite_search` | A search is submitted with a non-empty query |
| Search without results | `lucenesuite_search_noresults` | In addition to *Search performed*, when that search returned 0 hits |
| Search result clicked | `lucenesuite_resultclick` | A tracked result link is clicked |

![The Activity types list filtered to "lucenesuite": Search performed, Search without results and Search result clicked, each Disabled and custom]({{ "/assets/images/activities/activity-types-disabled.png" | relative_url }})

To start logging, open **Contact management → Activity types**, open a type, check **Enabled** and save. This takes effect at once on every server of the site, with no restart. Clear the box to stop.

![The form of the Search performed activity type: its name, its description and Enabled checked]({{ "/assets/images/activities/activity-type-enabled.png" | relative_url }})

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

![The list of activities of a test contact: Searched for "coffee", Search without results: "zzqxv" and Search result clicked: "Coffee Plunger" (position 1), between Kentico's page visits]({{ "/assets/images/activities/contact-activities.png" | relative_url }})

## What is logged

| Type | Title | Value | Comment | URL |
|---|---|---|---|---|
| Search performed | `Searched for "coffee grinder"` | `coffee grinder` | index name | results page, without its query string |
| Search without results | `Search without results: "decaf pods"` | `decaf pods` | index name | as above |
| Search result clicked | `Search result clicked: "Hario V60" (position 11)` | the search query | – | results page, without its query string; the clicked page is linked when it is a web page |

- **Query text is scrubbed** exactly as for analytics. E-mail addresses and long numbers become `{email}` / `{number}`, for example `mail {email}`.
- **Only submitted searches count.** Paging, facet changes (continuations of the same search) and empty "browse" searches log nothing. A submitted step sent again by Back or a reload logs nothing more ([Search endpoint › Repeated and reused steps](search-endpoint#repeated-and-reused-steps)).
- **Conversions** log no activity.
- **Texts** are cut to 250 characters, with control characters removed.

## Click text

A *Search result clicked* activity shows the search query and the clicked result's title only when the site's search page sends them with the click; the Suite's search widgets always do. Without them, the activity title shows the item's GUID instead of its title, and the activity has no value. Both texts come from the visitor's browser, are cut to 100 characters, and are used only in the activity, never in search analytics.

A site with its own search page, instead of the Suite's search widgets, needs a code change before click activities show the query and title.

A developer adds the query and the result title to the click the site's own search page sends.
[Send click text from a custom search page](analytics-client-contract#click-text-contract-v2)
{: .developer }

## Privacy note: Kentico's own page visits

Kentico's built-in **Page visit** and **Landing page** activities record full page URLs, and the URL of a results page, such as `/search?q=…`, holds the search **as the visitor typed it**. Such a URL can appear in two places: as the URL of a visit to the results page, and as the referrer of the page the visitor opened next. The Suite's own activities hold the scrubbed search text, and the results page without its query.

Like every activity, these are recorded only for visitors whose contact is tracked, and they are deleted when the contact is deleted. Xperience has no ready-made way to remove a person's data on request, so a developer builds that for the site.

A developer sets up the removal of personal data, and can also stop Kentico from recording visits to the results page itself. That stores fewer copies of what visitors typed; the referrer of the next page stays. There is no admin setting for this: disabling the *Page visit* activity type would stop it on every page.
[See where search text is stored and how it is removed](configuration#search-page-privacy)
{: .developer }

## Contact groups

Use Kentico's standard activity conditions, for example *Contact has performed specific activities in the last X days* with the activity *Search performed*.

Under the customer data platform, the Suite's activity types do not exist, so they are not available for activity conditions.

## Customer journeys

A Kentico [customer journey](https://docs.kentico.com/documentation/business-users/digital-marketing/customer-journeys) can show how tracked contacts move from searching to a goal, for example *Search performed → Search result clicked → form submitted*.

**Before you start**

- [Enable](#enabling) the activity types you want to use as stages. They are installed disabled, and a disabled type logs nothing, so its stage stays empty.
- Under the [customer data platform](#customer-data-platform-preview) the types do not exist, so they cannot be used in a journey.
- A journey only counts activities logged after the type was enabled. Give it some days of traffic before you read it.

**Build the journey**

1. Open **Customer journeys** and select **New journey**.
2. Select **New stage** and name it, for example, *Searched*. Under **Conditions**, use **Contact has performed custom activity** and select **Search performed**. **Apply** the stage.
3. Add a stage *Clicked a result* with the same condition and **Search result clicked**.
4. Add the goal stage with the condition for your conversion, for example a form submission or a purchase activity your site logs.
5. **Save**. Kentico calculates the journey, which can take a few minutes. To include newer activity, select **Recalculate** in the **Journey** view. The journey updates on its own only when an administrator has enabled the *Scheduled customer journey recalculation* task and the journey has **Scheduled recalculation** turned on.

To follow searches that failed, use **Search without results** as the first stage instead. There is no activity for a search that *found* results: a contact who searched successfully has a *Search performed* activity and nothing else.

### Why the numbers differ from the Search funnel

The [Search funnel](search-reports#search-funnel) card in Search reports and a customer journey look alike but count different things. Do not compare their numbers.

| | Search funnel card | Customer journey |
|---|---|---|
| Counts | Searches | Contacts, each counted once per stage however often they searched |
| Who is included | Every search, without identifying anyone | Only contacts Kentico tracks, with consent; anonymous and essential-cookie visitors are missing |
| Clicked | A click on a result of that same search | Any *Search result clicked* activity after the contact's search, from any search |
| Converted | A conversion attributed to the search within the attribution window (default 1 hour), with or without a click | Any activity you pick for the goal stage, at any later time, whether or not search led to it |
| Found results | A stage of its own (*With results*) | Not available: there is no activity for it |
| Time range | Searches on the UTC days in the range | Contacts whose *first* stage falls in the range; later stages may fall after it |

In a journey, *Converted* is Kentico's name for contacts who advanced to a stage, not a search conversion.

## Customer data platform (preview)

Kentico's [customer data platform](https://docs.kentico.com/documentation/developers-and-admins/digital-marketing-setup/customer-data-platform) is a preview feature. It cannot be turned off once a site enables it, and it does not support custom activities. The Suite follows Kentico's own switch, which is turned on in the site's code ([Getting started › Prerequisites](getting-started#prerequisites)): when the site enables the customer data platform, the Suite turns off its search activities. There is no Suite setting for this.

With the customer data platform enabled, Kentico replaces **Contact management** with **Customer data management** (*Profiles*, *Segments*), so the Activity types application is no longer available:

![The Customer data management group of the admin home, with the applications Profiles and Segments]({{ "/assets/images/activities/customer-data-platform-dashboard.png" | relative_url }})

**Off under the customer data platform**

- **Search activities.** The three types are not installed, and nothing is logged for searches, searches without results or result clicks, even if the types already existed.
- **Contact group rules.** Kentico replaces contact groups with segments, so no contact groups are read and *Contact group* conditions never match ([Rules and synonyms › Contact groups](rules-and-synonyms#contact-groups)). In the admin, the query tester and the rule conditions editor list no contact groups and say "Contact groups aren't available while Kentico's customer data platform is on." Contact groups already stored in a rule are kept and shown by code name.

**Keeps working**

- Identity-free search analytics, Search insights and reports
- Suggestions, item popularity and top clicked items
- Rules, synonyms, stopwords, index settings and typo tolerance
- The query tester and the widgets

### Related pages

- [Search reports](search-reports)
- [Configuration › Search page privacy](configuration#search-page-privacy)
- [Analytics client contract › Click text](analytics-client-contract#click-text-contract-v2)
