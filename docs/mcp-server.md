---
title: MCP server
parent: Developers
nav_order: 99
---

# MCP server

Let an AI assistant that speaks the [Model Context Protocol](https://modelcontextprotocol.io) read an index's search reports, insights, synonyms, stopwords and rules, and check the synonyms and rules it proposes. The `XperienceCommunity.Lucene.Suite.Mcp` package serves the [AI functions](ai-functions) as MCP tools over Streamable HTTP, on an endpoint your site maps behind an authorization policy.

No tool writes anything. The assistant can propose a synonym or a rule and check it, and a person saves it in the admin.

## Install

Add the package to the live-site project, the one that calls `AddLuceneSuite`:

```powershell
dotnet add package XperienceCommunity.Lucene.Suite.Mcp --prerelease
```

It uses the official MCP C# SDK (`ModelContextProtocol.AspNetCore`).

## Register and map

The tools check no permissions, so `MapLuceneSuiteMcp` takes the name of an ASP.NET Core authorization policy that every request must meet. It has no overload without one. Grant the policy only to the people who hold the **Site search** permissions in the admin ([AI functions › Who may call them](ai-functions#who-may-call-them)).

An MCP client sends its credentials in a request header, not a sign-in cookie, so the policy needs an authentication scheme that reads a header: your site's JWT bearer scheme, or a key scheme like the example store's `KeyHandler` in [`SuiteMcpRegistration.cs`](https://github.com/jkerb135/xperience-community-lucene-suite/blob/main/examples/LuceneSuite/Development/SuiteMcpRegistration.cs), which compares an `Authorization: Bearer` value with a configured key in constant time. In `Program.cs`, with that scheme registered as `SearchAssistantKey`:

```csharp
using XperienceCommunity.Lucene.Suite.Mcp;

builder.Services.AddAuthorization(options => options.AddPolicy("SearchAssistant", policy =>
    policy.AddAuthenticationSchemes("SearchAssistantKey").RequireAuthenticatedUser()));
builder.Services.AddLuceneSuiteMcp();

var app = builder.Build();
// …
app.UseAuthentication();
app.UseAuthorization();

app.MapLuceneSuiteMcp("/lucene-suite/mcp", "SearchAssistant");
```

A request that does not meet the policy gets the scheme's challenge (`401` for a key or JWT bearer scheme) and reaches no tool. The endpoint answers `POST` only.

The site fails at startup, not on the first call, when:

| Problem | Exception |
|---|---|
| The policy name is null, empty or white space | `ArgumentException` |
| No policy has that name | `InvalidOperationException` |
| `AddLuceneSuiteMcp` was not called | `InvalidOperationException` |
| The MCP HTTP transport is not stateless (`HttpServerTransportOptions.SessionMode` other than `Stateless`, the SDK's default) | `InvalidOperationException` |

The endpoint must be stateless because the SDK keeps sessions for the whole application: a session started at the Suite's endpoint could be continued by its ID at another MCP endpoint that does not require the policy.

### With other MCP servers in the site

`AddLuceneSuiteMcp` calls the SDK's `AddMcpServer().WithHttpTransport()`, so it shares the server registration with any MCP server the site already has. The Suite's tools are not registered with that server: only the Suite's endpoint lists them, and it lists nothing else the site registered (tools, prompts, resources or request handlers). The site's own `HttpServerTransportOptions.ConfigureSessionOptions` callback still runs for every endpoint.

## Connect a client

Point the client at the endpoint's full URL and give it the header your policy reads. For example, Claude Code's `.mcp.json`, with the key in the environment variable `LUCENE_SUITE_MCP_KEY`:

```json
{
  "mcpServers": {
    "lucene-suite": {
      "type": "http",
      "url": "https://www.example.com/lucene-suite/mcp",
      "headers": { "Authorization": "Bearer ${LUCENE_SUITE_MCP_KEY}" }
    }
  }
}
```

The client lists the server as **Lucene Suite** with 11 tools. Ask it "Which searches on SiteSearch found nothing last week?": it calls `list_indexes`, then `top_searches` with `sort` `no_results`.

## The tools

One tool per AI function, with the function's name, description and parameters: `list_indexes`, `search_overview`, `top_searches`, `top_items`, `search_insights`, `list_synonyms`, `list_stopwords`, `list_rules`, `explain_query`, `validate_synonym` and `validate_rule` ([AI functions › The functions](ai-functions#the-functions)). Every tool is annotated read-only.

A tool returns its function's result as JSON text. Input that is not valid returns the function's error result, `{ "error": "…" }`, as the tool's content ([AI functions › Errors](ai-functions#errors)).

## Rate limiting

The endpoint has no rate limit of its own, and each tool call reads the reports or runs searches. `MapLuceneSuiteMcp` returns the endpoint's convention builder (`IEndpointConventionBuilder`), so add ASP.NET Core's rate limiter in three steps: register a fixed-window policy with `AddRateLimiter`, add the middleware with `UseRateLimiter`, and attach the policy with `RequireRateLimiting`:

```csharp
using Microsoft.AspNetCore.RateLimiting;

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddFixedWindowLimiter("SearchAssistant", limiter =>
    {
        limiter.PermitLimit = 60;
        limiter.Window = TimeSpan.FromMinutes(1);
    });
});

// After UseRouting when the app calls it, so the limiter sees the endpoint's policy:
app.UseRateLimiter();
app.MapLuceneSuiteMcp("/lucene-suite/mcp", "SearchAssistant").RequireRateLimiting("SearchAssistant");
```

Over 60 requests a minute, counted for every caller together, get `429` until the window ends. Add `.RequireCors(...)` the same way when a browser-based client calls the endpoint from another origin.

## Privacy

Every tool result goes to the model the MCP client uses, which is the client's provider, not the site's. Query texts are masked as for the AI functions: emails as `{email}`, phone-number-like digit runs and runs of six or more digits as `{number}` ([AI functions › Privacy](ai-functions#privacy)). A name a visitor typed is still in the query text. The tools return aggregates and the site's settings; none returns a contact, a member or an email address. `top_items` lists only items a visitor who is not signed in may see, so titles of members-only and role-restricted pages never reach the client's provider.

## On the example store

The example store maps the endpoint at `/lucene-suite/mcp` when it runs in Development with the environment variable `Heartwood__Mcp__Key` set. Requests must send `Authorization: Bearer` followed by that value. Without the variable, or outside Development, the endpoint is not mapped (`404`). The site never logs the key.

### Related pages

- [AI functions](ai-functions): the same functions for a chat client in your own code.
