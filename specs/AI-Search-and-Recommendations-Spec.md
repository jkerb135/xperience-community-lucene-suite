# AI Search & Recommendations Platform — Technical Specification

**Status:** Draft v0.1  
**Date:** 2026-12-08  
**Stack:** .NET 8+, Lucene.Net 4.8, Microsoft.Extensions.AI, Microsoft Agent Framework, Model Context Protocol (MCP)

---

## 1. Summary

Build an in-house search and recommendation platform that delivers the core capabilities of Algolia (AI search) and Recombee (personalized recommendations) on top of Lucene.Net. AI capabilities (embeddings, query understanding, reranking, agents) are accessed through provider-agnostic abstractions so the model vendor (Anthropic Claude, OpenAI, Azure OpenAI, local models) is a configuration choice, not a code dependency.

### 1.1 Goals

- G1. Lexical search on par with Algolia: typo tolerance, synonyms, facets, custom ranking, autocomplete, highlighting, merchandising rules.
- G2. Semantic and hybrid search (BM25 + vector, fused with RRF).
- G3. Recommendations on par with Recombee's core scenarios: item-to-item, user-to-item, trending, "frequently bought together", with business-rule filters and boosters.
- G4. Provider-agnostic AI layer: swap LLM / embedding providers via configuration without code changes.
- G5. Expose search and recommendations as MCP tools so any agent (Claude, ChatGPT, Copilot, in-house agents) can use them.
- G6. Full event and analytics pipeline (queries, clicks, conversions) to measure quality and train ranking models.

### 1.2 Non-goals (v1)

- Multi-region active-active replication.
- A general-purpose hosted search service for third parties.
- Image / visual search.
- Real-time (sub-second) model retraining. Near-real-time signal updates are in scope; model training is batch.

---

## 2. Feature Parity Matrix

| Capability | Algolia / Recombee equivalent | Implementation | Phase |
|---|---|---|---|
| Full-text relevance | Algolia textual relevance | Lucene BM25, per-field boosts | 1 |
| Typo tolerance | Algolia typo tolerance | Exact clause (boost 3) + `FuzzyQuery` (maxEdits 1–2 by term length) | 1 |
| Synonyms / stemming | Algolia synonyms | Custom `Analyzer` with `SynonymFilter`; synonyms managed in admin UI | 1 |
| Facets & filters | Algolia facets | `Lucene.Net.Facet` (SortedSetDocValues), `Occur.FILTER` clauses | 1 |
| Custom ranking | Algolia custom ranking | `FunctionQuery` / `CustomScoreQuery` over numeric DocValues | 1 |
| Autocomplete / query suggestions | Algolia Query Suggestions | `AnalyzingInfixSuggester` built from query logs + catalog | 1 |
| Highlighting | Algolia highlighting | `Lucene.Net.Highlighter` | 1 |
| Geo search | Algolia geo | `Lucene.Net.Spatial` | 2 |
| Merchandising rules | Algolia Rules | Rules engine: pin / hide / boost / redirect per query pattern | 2 |
| Semantic search | Algolia NeuralSearch | Embeddings + vector index | 2 |
| Hybrid ranking | Algolia NeuralSearch | Reciprocal Rank Fusion (BM25 + vector) | 2 |
| Item-to-item recs | Recombee items-to-item | Co-occurrence + embedding kNN + `MoreLikeThis` | 3 |
| User-to-item recs | Recombee items-to-user | Matrix factorization (ML.NET) + user taste vector | 4 |
| Trending / popular | Recombee popularity scenarios | Windowed event aggregation → DocValues | 3 |
| Filters & boosters | Recombee ReQL | Lucene filter + boost query DSL | 3 |
| Diversity | Recombee diversity | MMR reranking | 4 |
| Personalized search | Algolia Personalization | Taste-vector boost in final scoring | 4 |
| Analytics / A/B tests | Algolia Analytics & A/B | Event store + experiment assignment service | 2–4 |
| Learning to rank | Algolia Dynamic Re-Ranking | LightGBM LambdaRank on click logs | 5 |
| Conversational search | Algolia / Recombee AI assistants | Agent Framework agent using search tools | 3 |

---

## 3. Architecture

```
                         ┌──────────────────────── API Layer (ASP.NET Core) ───────────────────────┐
 Clients ──► REST /search /recommend /suggest /events        MCP server (search, recommend, similar)
                         └───────────────┬──────────────────────────────────────┬─────────────────┘
                                         │                                      │
                ┌────────────────────────▼──────────────┐          ┌────────────▼────────────┐
                │ Query Pipeline                        │          │ Agent Layer             │
                │ parse → rules → retrieve → fuse →     │◄─────────│ (Microsoft Agent        │
                │ personalize → rerank → diversify      │  tools   │  Framework, IChatClient)│
                └───┬──────────────┬───────────────┬────┘          └─────────────────────────┘
                    │              │               │
         ┌──────────▼───┐  ┌───────▼──────┐  ┌─────▼──────────────┐
         │ Lexical Index│  │ Vector Index │  │ Recommendation     │
         │ (Lucene.Net) │  │ (IVectorIndex│  │ Engine (candidates,│
         │              │  │  pluggable)  │  │  models, profiles) │
         └──────▲───────┘  └──────▲───────┘  └─────▲──────────────┘
                │                 │                │
         ┌──────┴─────────────────┴──────┐   ┌─────┴──────────────────────┐
         │ Indexing Pipeline              │   │ Event Pipeline              │
         │ source → enrich → embed → write│   │ ingest → store → aggregate  │
         └──────▲─────────────────────────┘   │ → train (batch)             │
                │                             └─────▲──────────────────────┘
          Content sources (CMS, PIM, DB)            Client events

 AI Provider Layer (Microsoft.Extensions.AI): IChatClient, IEmbeddingGenerator
   → Anthropic | OpenAI | Azure OpenAI | Ollama | ONNX Runtime (local)
```

### 3.1 Design principles

1. **No LLM in the hot path by default.** Lexical, vector, fusion and recommendation scoring complete without any LLM call. LLM steps (query understanding, reranking) are optional, cached, and guarded by timeouts with graceful fallback.
2. **Program to interfaces.** All AI access goes through `IChatClient` and `IEmbeddingGenerator<string, Embedding<float>>`. All vector storage goes through an internal `IVectorIndex`.
3. **The embedding model is part of the index.** Changing it is a migration (full re-embed + index swap). Chat providers are freely swappable.
4. **Measure everything.** Every response carries a `queryId`; every click/conversion references it.

---

## 4. Components

### 4.1 Indexing Pipeline

**Responsibilities:** pull or receive content, normalize to the index schema, enrich, embed, write to Lucene and the vector index.

- **Sources:** pluggable `IContentSource` (CMS webhooks, PIM export, DB change feed). For Xperience by Kentico, build on `Kentico.Xperience.Lucene` indexing strategies.
- **Modes:** incremental (upsert/delete by `id`) and full rebuild into a new directory followed by an atomic swap via `SearcherManager`.
- **Enrichment (optional, offline):** LLM-generated tags, attribute extraction, synonym candidates. Output is reviewed or confidence-gated before use.
- **Embedding:** batch calls to `IEmbeddingGenerator`; text = title + key attributes + truncated description. Store vector, `embeddingModel` and `embeddingDim` in index metadata.
- **Commit policy:** NRT reader refresh every ≤ 1 s; hard commit every N seconds or M docs.

### 4.2 Lexical Search (Lucene.Net)

- **Analyzer chain (per locale):** `StandardTokenizer` → `LowerCaseFilter` → `ASCIIFoldingFilter` → `SynonymFilter` → language stemmer. (`SynonymGraphFilter` is not available in the 4.8 port; multi-word synonyms need care at query time.)
- **Query construction:**
  - Exact multi-field query with field boosts (e.g., title ^4, brand ^3, category ^2, body ^1).
  - Fuzzy clause: maxEdits 0 for terms ≤ 3 chars, 1 for 4–7, 2 for ≥ 8.
  - Prefix clause on last term for as-you-type.
  - Filters as `Occur.FILTER` (no scoring impact).
- **Custom ranking:** final lexical score = `bm25 × (1 + w_pop·log1p(popularity) + w_rec·recencyDecay + w_biz·businessBoost)`; weights configurable per index.
- **Facets:** SortedSetDocValues facets; hierarchical categories via path facets.
- **Suggestions:** `AnalyzingInfixSuggester` rebuilt nightly from top queries (with result count > 0) and catalog titles.

### 4.3 Vector Search

Internal interface:

```csharp
public interface IVectorIndex
{
    Task UpsertAsync(string id, ReadOnlyMemory<float> vector, CancellationToken ct = default);
    Task DeleteAsync(string id, CancellationToken ct = default);
    Task<IReadOnlyList<VectorHit>> SearchAsync(
        ReadOnlyMemory<float> query, int k, Func<string, bool>? allow = null, CancellationToken ct = default);
    VectorIndexInfo Info { get; } // model, dims, metric, count
}
```

Implementations (selected by config):

| Implementation | When | Notes |
|---|---|---|
| `BruteForceVectorIndex` | ≤ ~100k docs | Vectors in Lucene `BinaryDocValues`; SIMD cosine via `TensorPrimitives` |
| `HnswVectorIndex` | 100k – ~5M docs | In-process HNSW graph, persisted alongside the Lucene index |
| `ExternalVectorIndex` | > 5M docs or multi-node | pgvector / Qdrant / Azure AI Search adapter |

- Vectors are L2-normalized at write time; metric = cosine (dot product).
- Filtered kNN: over-fetch (k × 4) then apply filter; fall back to brute force over the filtered set when it is small (< 5k).

### 4.4 Hybrid Retrieval & Ranking Pipeline

Ordered stages, each independently toggleable per request/index:

1. **Parse** — normalize query; optional LLM query understanding (see 4.7) for queries ≥ 4 tokens or with natural-language cues.
2. **Rules** — apply merchandising rules (pin, hide, boost, filter, redirect).
3. **Retrieve** — lexical top-N (default 100) and vector top-N (default 100) in parallel.
4. **Fuse** — RRF: `score(d) = Σ 1 / (k + rank_i(d))`, k = 60. Optional weighted RRF.
5. **Personalize** — multiply by `(1 + w_u · cos(userTasteVector, itemVector))` when a user profile exists.
6. **Rerank (optional)** — LLM or cross-encoder on top 20–50; 300 ms budget; on timeout return un-reranked results.
7. **Diversify (optional)** — MMR with λ configurable (default 0.7).
8. **Paginate & hydrate** — apply pins, fetch stored fields, highlight.

### 4.5 Recommendation Engine

**Scenarios** (configured, named, like Recombee scenarios):

| Scenario | Input | Candidate sources |
|---|---|---|
| `similar-items` | itemId | embedding kNN, `MoreLikeThis`, co-occurrence |
| `also-viewed` / `also-bought` | itemId | item co-occurrence (view, purchase) |
| `for-you` | userId | MF scores, taste-vector kNN, recent-category affinity, trending |
| `trending` | optional category | windowed event velocity |
| `recently-viewed` | userId | event history |

**Pipeline:** candidate generation (union, ~500) → business filter (Lucene query: in stock, locale, segment, exclusions) → scoring (weighted blend per scenario) → seen/purchased exclusion → MMR diversity → top-k.

**Filters & boosters DSL:** JSON expressions compiled to Lucene queries, e.g.

```json
{ "filter": { "and": [ { "eq": { "inStock": true } }, { "in": { "category": ["shoes", "boots"] } } ] },
  "boost":  [ { "when": { "eq": { "brand": "Acme" } }, "factor": 1.2 } ] }
```

**Models (batch):**

- Item co-occurrence: nightly; PMI/Jaccard-normalized; top-50 neighbors per item stored in a key-value store.
- Matrix factorization: ML.NET `MatrixFactorizationTrainer` (implicit feedback, one-class); nightly.
- User taste vector: recency-weighted mean of interacted item embeddings; updated on event ingest (near-real-time).
- Trending: hourly velocity score = events in last 24 h vs. trailing 7-day baseline.

**Cold start:** new items → content similarity + new-arrival boost; new users → trending + session-based taste vector.

### 4.6 Event Pipeline & Analytics

**Event schema:**

```json
{
  "eventId": "uuid",
  "type": "view | click | addToCart | purchase | rating | bookmark | searchClick | searchConversion",
  "userId": "string | null",
  "sessionId": "string",
  "itemId": "string | null",
  "queryId": "string | null",
  "position": 3,
  "value": 49.99,
  "timestamp": "ISO-8601",
  "context": { "page": "...", "experiment": "exp-12:variant-b", "locale": "en-US" }
}
```

- Ingest via REST (batched), validated, written to an append-only store (e.g., SQL table partitioned by day, or Kafka/Event Hubs → Parquet).
- Aggregations: popularity, CTR per query, zero-result queries, conversion per query, co-occurrence.
- **Experiments:** deterministic assignment by hash(userId|sessionId, experimentId); variants select pipeline config (weights, toggles, model versions).
- **Dashboards:** top queries, zero-result rate, CTR@k, conversion rate, recommendation CTR per scenario, latency percentiles.

### 4.7 Provider-Agnostic AI Layer

All model access uses Microsoft.Extensions.AI:

- `IChatClient` — query understanding, reranking, enrichment, agents.
- `IEmbeddingGenerator<string, Embedding<float>>` — document and query embeddings.

**Registration (config-driven):**

```csharp
builder.Services.AddChatClient(sp => AiFactory.CreateChatClient(sp.GetRequiredService<IOptions<AiOptions>>().Value))
    .UseFunctionInvocation()
    .UseDistributedCache()
    .UseOpenTelemetry()
    .UseLogging();

builder.Services.AddEmbeddingGenerator(sp => AiFactory.CreateEmbeddingGenerator(sp.GetRequiredService<IOptions<AiOptions>>().Value));
```

**Supported providers (v1):**

| Provider | Chat | Embeddings | Package |
|---|---|---|---|
| Anthropic (Claude) | ✅ | ❌ (no embeddings API) | `Anthropic` (official, v10+) |
| OpenAI | ✅ | ✅ | `Microsoft.Extensions.AI.OpenAI` |
| Azure OpenAI | ✅ | ✅ | `Azure.AI.OpenAI` |
| Ollama | ✅ | ✅ | `OllamaSharp` |
| Local ONNX | — | ✅ | `Microsoft.ML.OnnxRuntime` + tokenizer |

**AI-powered features:**

| Feature | Contract | Fallback |
|---|---|---|
| Query understanding | `GetResponseAsync<ParsedQuery>()` → `{ keywords, filters[], sort?, intent }` | Raw query, no extracted filters |
| Reranking | `GetResponseAsync<RerankResult>()` → ordered ids + scores | Pre-rerank order |
| Enrichment | Offline batch → tags / attributes | Skip |
| Synonym mining | Offline from zero-result + reformulation pairs → candidates for review | Manual synonyms only |

**Rules for portability:**

- Use only portable features: function tools, MCP tools, structured output. Avoid provider-hosted tools (web search, code interpreter), which vary by provider.
- Prompts are versioned files (`prompts/{feature}/{version}.md`), not inline strings.
- Structured-output schemas are small and flat.
- Every provider switch must pass the evaluation suite (§7) before rollout.
- Middleware supports fallback chains (primary → secondary on error/rate limit) and per-provider token budgets.

### 4.8 Agent Layer

Built on Microsoft Agent Framework (`Microsoft.Agents.AI`), using `ChatClientAgent` over the configured `IChatClient`.

**Agents (v1):**

- **Shopping assistant** — conversational product discovery; tools: `search`, `recommend`, `similar`, `getItem`, `getFacets`. Must ground every product mention in tool results.
- **Merchandising assistant (internal)** — explains rankings, proposes rules/synonyms from analytics; tools: `analyticsQuery`, `explainRanking`, `proposeRule` (writes drafts only, human approval required).

**Guardrails:** tool allow-lists per agent, max tool calls per turn (default 6), response must cite item ids returned by tools, PII redaction before model calls, full trace via OpenTelemetry.

### 4.9 MCP Server

Expose the platform to any MCP-capable agent via `ModelContextProtocol.AspNetCore` (HTTP transport).

| Tool | Parameters | Returns |
|---|---|---|
| `search` | `query`, `filters?`, `top?`, `locale?` | hits (id, title, url, price, snippet, score) |
| `recommend` | `scenario`, `userId?`, `itemId?`, `top?`, `filter?` | hits |
| `similar` | `itemId`, `top?` | hits |
| `get_item` | `itemId` | item document |
| `get_facets` | `query?`, `filters?` | facet counts |

Auth: OAuth 2.1 / API key per client; per-client rate limits; tools are read-only.

### 4.10 Admin & Rules

- Admin UI (or CMS module) for: synonyms, merchandising rules, ranking weights, recommendation scenarios, experiments.
- **Rule model:** `{ id, condition: { queryPattern | queryExact | contextFilter }, actions: [ pin(itemId, pos) | hide(itemId) | boost(filter, factor) | filter(...) | redirect(url) ], schedule?, enabled }`.
- All config versioned; changes take effect without reindexing (except analyzer/synonym changes that affect indexing, which trigger a rebuild).

---

## 5. Data Model

### 5.1 Index document schema

| Field | Lucene type | Stored | Indexed | DocValues | Notes |
|---|---|---|---|---|---|
| `id` | StringField | ✅ | ✅ | — | Unique key |
| `title` | TextField | ✅ | ✅ | — | boost 4 |
| `brand` | TextField + StringField | ✅ | ✅ | SortedSet | Search + facet |
| `category` | TextField + FacetField | ✅ | ✅ | SortedSet | Hierarchical path |
| `description` | TextField | ✅ (truncated) | ✅ | — | |
| `attributes.*` | StringField | ✅ | ✅ | SortedSet | Dynamic facets |
| `price` | DoubleField | ✅ | ✅ | Numeric | Range filter, sort |
| `inStock` | StringField | — | ✅ | — | Filter |
| `popularity` | — | — | — | Numeric | Updated from events |
| `publishedAt` | Int64Field | ✅ | ✅ | Numeric | Recency |
| `businessBoost` | — | — | — | Numeric | Merchandising |
| `embedding` | — | — | — | Binary | float[] (brute-force mode) |
| `locale` | StringField | — | ✅ | — | Filter |

### 5.2 Stores

| Data | Store |
|---|---|
| Lexical + facets + DocValues | Lucene.Net directory (local SSD) |
| Vectors | Per `IVectorIndex` implementation |
| Events | Append-only event store |
| Co-occurrence neighbors, MF factors, user profiles | Key-value store (Redis or SQL) |
| Config, rules, synonyms, experiments | SQL (versioned) |

---

## 6. Public API

| Method | Endpoint | Description |
|---|---|---|
| `POST` | `/v1/indexes/{index}/search` | Search with query, filters, facets, page, personalization, pipeline overrides |
| `GET` | `/v1/indexes/{index}/suggest?q=` | Autocomplete |
| `POST` | `/v1/recommend/{scenario}` | Recommendations (userId / itemId / filter / top) |
| `POST` | `/v1/events` | Batch event ingest |
| `POST` | `/v1/indexes/{index}/documents` | Upsert documents |
| `DELETE` | `/v1/indexes/{index}/documents/{id}` | Delete document |
| `POST` | `/v1/indexes/{index}/rebuild` | Full rebuild + swap |
| `POST` | `/v1/agents/{agent}/chat` | Agent conversation (streaming SSE) |
| — | `/mcp` | MCP server endpoint |

**Search request (example):**

```json
{
  "query": "waterproof hiking boots",
  "filters": { "and": [ { "range": { "price": { "lte": 150 } } } ] },
  "facets": ["brand", "category", "attributes.width"],
  "page": 0, "pageSize": 20,
  "userId": "u_123", "sessionId": "s_456",
  "options": { "semantic": true, "rerank": false, "diversify": false, "explain": false }
}
```

**Search response (example):**

```json
{
  "queryId": "q_9f2c...",
  "total": 342,
  "hits": [ { "id": "sku-1", "title": "...", "score": 0.031, "highlight": { "title": "..." } } ],
  "facets": { "brand": [ { "value": "Acme", "count": 41 } ] },
  "appliedRules": ["rule-boots-winter"],
  "parsedQuery": { "keywords": "...", "filters": [] },
  "timingsMs": { "lexical": 6, "vector": 4, "fuse": 1, "total": 14 }
}
```

---

## 7. Quality & Evaluation

- **Offline eval set:** ≥ 200 queries per locale with graded relevance judgments (0–3); include head, torso, tail, typo, and natural-language queries.
- **Metrics:** NDCG@10, MRR, Recall@100 (retrieval), zero-result rate.
- **Recommendation metrics:** offline HitRate@k / NDCG@k on time-split holdout; online CTR, add-to-cart rate, revenue per session.
- **Gates:** any change to analyzers, weights, embedding model, LLM provider/prompt, or models must not regress NDCG@10 by more than 1% on the eval set.
- **Online:** A/B test via experiment service; minimum run 14 days or pre-computed sample size.

---

## 8. Non-Functional Requirements

| Area | Requirement |
|---|---|
| Latency (search, no LLM) | p50 ≤ 30 ms, p95 ≤ 80 ms server-side |
| Latency (search with LLM rerank) | p95 ≤ 600 ms; rerank timeout 300 ms with fallback |
| Latency (recommend) | p95 ≤ 50 ms |
| Autocomplete | p95 ≤ 20 ms |
| Freshness | Document change searchable ≤ 5 s; popularity signals ≤ 15 min |
| Scale (v1) | 1M documents, 200 QPS per node; horizontal read scaling via index replication |
| Availability | 99.9%; read replicas behind load balancer |
| Persistence | Lucene requires persistent local disk (not compatible with ephemeral/SaaS-only file systems) |
| Security | API keys / OAuth per client; tenant/locale isolation by index; no PII in prompts (redaction middleware) |
| Privacy | Event data retention configurable (default 13 months); user deletion purges events + profile |
| Observability | OpenTelemetry traces/metrics/logs, incl. per-provider token usage and cost |

### 8.1 Scaling approach

- **Writer node** owns indexing; **reader nodes** receive index snapshots via `Lucene.Net.Replicator` (or blob-storage snapshot sync).
- Shard by tenant/locale first; by document hash only if a single index exceeds node capacity.

---

## 9. Delivery Plan

| Phase | Weeks | Scope | Exit criteria |
|---|---|---|---|
| 1 — Lexical core | 1–3 | Indexing pipeline, analyzers, typo tolerance, synonyms, facets, custom ranking, autocomplete, search API, query/click logging | Eval set baseline recorded; p95 ≤ 80 ms |
| 2 — Semantic | 3–5 | AI provider layer, embeddings, `IVectorIndex` (brute-force), RRF hybrid, rules engine, analytics dashboards | NDCG@10 ≥ baseline + 5% on NL/tail queries |
| 3 — Recs v1 + agents | 5–8 | Event pipeline, co-occurrence, similar-items, trending, filters/boosters DSL, MCP server, shopping assistant | Recs CTR measured; MCP tools usable from Claude and OpenAI agents |
| 4 — Personalization | 8–11 | MF model, taste vectors, `for-you`, personalized search boost, MMR, experiment service | A/B test shows positive conversion lift |
| 5 — Optimization | 11+ | LLM query understanding & rerank, HNSW index, learning-to-rank, merchandising assistant | Gated by eval + A/B |

---

## 10. Risks & Mitigations

| Risk | Impact | Mitigation |
|---|---|---|
| Lucene.Net has no native vector search (4.8 port) | Semantic search requires custom component | `IVectorIndex` abstraction with brute-force → HNSW → external path |
| Lucene.Net still labelled beta | Perceived support risk | Widely used in production; pin version; strong test coverage |
| Single-node index ownership | Scaling/availability limits | Writer/reader replication; external vector store at scale |
| Embedding model change forces re-embed | Downtime / cost | Blue-green index rebuild and swap |
| LLM latency/cost in query path | Slow or expensive search | LLM steps optional, cached, time-boxed, with fallbacks |
| Provider feature differences | Broken behavior on switch | Portable features only; eval gate per provider |
| Cold start for recommendations | Weak early recs | Content-based + trending until event volume suffices |
| Missing merchandiser tooling | Business adoption | Admin UI in scope from Phase 2 |

---

## 11. Open Questions

1. Host application: standalone service, or embedded in the CMS (e.g., Xperience by Kentico) host?
2. Catalog size and growth projection (decides vector index implementation)?
3. Default embedding provider: local ONNX vs. hosted API?
4. Event store technology: SQL vs. streaming (Kafka / Event Hubs)?
5. Multi-tenant requirements?
6. Which LLM provider is primary, and which is the fallback?
7. Data residency constraints on sending catalog/query data to external model providers?

---

## Appendix A — Package List

| Purpose | Package |
|---|---|
| Search core | `Lucene.Net`, `Lucene.Net.Analysis.Common`, `Lucene.Net.Facet`, `Lucene.Net.Suggest`, `Lucene.Net.Queries`, `Lucene.Net.Highlighter`, `Lucene.Net.Spatial`, `Lucene.Net.Replicator` |
| AI abstractions | `Microsoft.Extensions.AI` |
| Claude | `Anthropic` |
| OpenAI / Azure | `Microsoft.Extensions.AI.OpenAI`, `Azure.AI.OpenAI` |
| Local models | `OllamaSharp`, `Microsoft.ML.OnnxRuntime`, `Microsoft.ML.Tokenizers` |
| Agents | `Microsoft.Agents.AI` (+ provider packages) |
| MCP | `ModelContextProtocol`, `ModelContextProtocol.AspNetCore` |
| ML | `Microsoft.ML`, `Microsoft.ML.Recommender`, `Microsoft.ML.LightGbm` |
| SIMD math | `System.Numerics.Tensors` |
| Observability | `OpenTelemetry.Extensions.Hosting` |

## Appendix B — Glossary

- **BM25** — Lucene's default lexical relevance function.
- **RRF** — Reciprocal Rank Fusion; merges ranked lists without score normalization.
- **kNN / HNSW** — k-nearest-neighbor search; Hierarchical Navigable Small World graph index for approximate kNN.
- **MMR** — Maximal Marginal Relevance; balances relevance and diversity.
- **MF** — Matrix factorization for collaborative filtering.
- **MCP** — Model Context Protocol; standard for exposing tools to AI agents.
