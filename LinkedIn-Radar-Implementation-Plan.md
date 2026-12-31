# LinkedIn Radar implementation plan

Build a single-user web app that finds useful LinkedIn discussions, people and writing opportunities while the browser is closed. The daily review should take less than ten minutes. Opening LinkedIn is optional until the user wants to read the original, comment, connect or publish.

**Next up — [Today refresh status](#82-remaining-priorities).** Show when the digest last refreshed and distinguish stale or failed imports from an empty review. Start the [14-day pilot](#9-verification-and-rollout) alongside this work.

**Implemented as of 2026-12-28**

- Owner login, sample preview, PostgreSQL migrations and Docker Compose services for the web app, worker and database.
- Manual and scheduled HarvestAPI post and commenter imports, optional cached OpenAI summaries, per-import limits, run history and retries.
- A rolling Today view with up to five ranked posts and three people. Saved and dismissed posts have paginated history and undo. People combines author and commenter evidence by profile URL.
- [People management](#81-people-management) with persistent follow, mute and contact decisions, undo and status filters. Reviewed profiles leave Today’s people suggestions.
- Settings for topics, exclusions, time zone, scheduling and limits. The watchlist boosts posts already found by topic search. Roles, regions and experience notes are stored for future use. Direct people search and writing ideas appear only in the preview.

## 1. Architecture and scope

Use .NET 10, ASP.NET Core Razor Pages, EF Core and PostgreSQL. Compose runs the web app and worker as separate services from the same image. A migration service runs before startup. Use server-rendered HTML, responsive CSS and small JavaScript enhancements for inline actions. A separate SPA, message broker and vector database can wait until there is a measured need.

- **Radar.Web** hosts pages, authentication, configuration and a BackgroundService. Organize pages by feature. Keep page handlers thin.
- **Radar.Core** owns discovery contracts, ranking rules, feedback and digest composition. Pass TimeProvider into time-dependent logic.
- **Radar.Infrastructure** implements EF mappings, migrations, typed HTTP clients, model calls and job storage.
- **Radar.Tests** covers rules, provider contracts and PostgreSQL integration. Add browser coverage during rollout. Use synthetic fixtures in CI.

The owner controls interests and schedules through the UI. Credentials and API keys come from the deployment environment. All LinkedIn interactions remain manual. No LinkedIn password, session cookies, unattended browser, auto-likes, invitations or publishing.

## 2. Provider selection and remaining checks

The [provider probe](tools/Radar.ProviderProbe/README.md) led to selecting HarvestAPI via Apify for topic posts, author profiles and comments. The live comment check returned 40 comments across ten threads with matching parent IDs, profile URLs and permalinks. Manual link and usefulness checks remain open. Two watchlist reads returned the same posts, so a later poll must demonstrate detection of new material. Direct profile search still needs a validated provider.

Use these scenarios when evaluating a new capability or provider.

| Discovery path | Probe | Evidence required |
|---|---|---|
| Posts by topic | Search for RabbitMQ delivery failures, ASP.NET Core latency and Angular migrations | Direct post URL, author, timestamp if available, usable text or snippet |
| Authors | Resolve authors of matching posts | Profile URL and supporting post |
| Commenters | Inspect discussions on ten known posts with comments | Comment text, author profile URL and parent post URL. Comment permalink if supplied |
| Direct people search | Search for .NET engineering managers, staff engineers and technical recruiters independently of posts | Profile URL, title or other evidence of fit, query that surfaced them |
| Watchlist | Check five selected authors twice | Correct attribution, new items on second run, stable identifiers |

For each provider record authorization, allowed storage duration, rights to display and process text with AI, pagination, freshness, rate limits, price per useful result and missing fields. Measure the share of known examples recovered. Verify links manually on a sample. Never infer a profile URL from someone's name.

**Decision rule.** Choose the least expensive permitted combination that returns useful evidence. Start with a target of 7 relevant results among the top 10 reviewed for each supported path. Record coverage separately from relevance. A provider returning one perfect result from ten known examples has poor coverage. If a path lacks access, show it as unavailable and continue with supported paths. Do not describe a search snippet as a complete post.

Review [LinkedIn's automation rules](https://www.linkedin.com/help/linkedin/answer/a1341387) and the [LinkedIn developer AI policy](https://learn.microsoft.com/en-us/linkedin/marketing/developer-ai-policy) for applicable API use. Public visibility alone does not establish rights to store or send content to a model.

## 3. Target web UI

Design for desktop and mobile. Make Today the default page. Avoid infinite scrolling and unnecessary detail pages.

| Route | What the owner can do |
|---|---|
| /login | Enter the configured login and password. See a generic error for failed attempts. |
| /today | Review up to 5 posts, 3 people and 1 idea. See last successful refresh, partial failures and a clear end to the review. |
| /posts | Search and filter by topic, date, source, saved state and author. Open the original, save, dismiss, mute author or mark useful. |
| /people | Filter by discovery path and review status. See evidence, open a profile, follow in Radar, mute, mark contacted or undo a decision. |
| /ideas | Review angles, evidence and personal experience. Edit an outline, copy a draft, archive or mark published. |
| /settings | Edit topics, excluded phrases, roles, regions, watchlist, experience notes, timezone, schedule and spending limits. Show provider capabilities without exposing keys. |
| /runs | Inspect run counts, failures, cost, last success and next run. Trigger a refresh or retry a failed step. |

**Post card.** Show author, age or unknown date, two-sentence summary, why it fits, one question worth discussing and the original link. Label limited evidence. Keep actions accessible by keyboard. Support Undo for dismissals.

**Person card.** Show name, verified profile link, role if known, discovery path and a specific reason to connect. For commenters, show what they contributed and link to the discussion. Collapse multiple discoveries into one card. Distinguish following someone inside Radar from following them on LinkedIn.

**First visit.** Offer editable defaults for .NET and C#, backend engineering, microservices, software architecture, ASP.NET Core, and SQL with an emphasis on SQL Server (MSSQL) and PostgreSQL. Treat RabbitMQ and legacy modernization as subjects within backend engineering and architecture. Keep Angular and other frontend topics secondary, with no reserved slots in Today. Include engineering managers, senior engineers and recruiters. Leave geography open. Run a preview and show which sources worked. Empty, stale, unavailable and failed states should be distinguishable.

## 4. Single-user authentication

Use ASP.NET Core cookie authentication without an Identity user database. No registration, password reset, roles or credential editor.

| Environment variable | Purpose |
|---|---|
| AUTH__LOGIN | Required owner login |
| AUTH__PASSWORD_HASH | Owner password hash generated with `--hash-password` |
| CONNECTIONSTRINGS__RADAR | PostgreSQL connection string for persistent storage and imports |
| APIFY_API_KEY | HarvestAPI imports in the worker and CLI |
| SEARCH__APIKEY | Brave Search provider probe only |
| AI__APIKEY and AI__MODEL | Required only for model-assisted features |

1. Read login and password hash from the process environment at startup. For local runs, use the ignored `.env` file for variables absent from the process environment. Fail closed if either credential is absent or blank. Never ship default credentials. Keep real values out of source control, Docker images, logs, diagnostics, the browser and application tables. Commit only empty placeholders.
2. Use ASP.NET Core PasswordHasher to generate the salted hash offline. Verify every attempt against that hash, including unknown logins. Apply per-client and global login throttling. Trust forwarded client addresses only from the configured proxy.
3. Require authentication by default. Allow anonymous access to the login page and necessary static assets only. Use antiforgery validation on all state-changing forms, including login, logout and manual refresh. Accept local return URLs only.
4. Issue a Secure, HttpOnly, SameSite=Lax cookie with an eight-hour absolute lifetime over HTTPS. Include a random startup identifier in the ticket and reject mismatches in ValidatePrincipal. This deliberately signs the owner out on every restart, including credential rotation. Run a single replica.
5. Rotate credentials by changing the environment and restarting the app. Use a secret manager or protected deployment environment to inject values. Environment variables remain readable to sufficiently privileged host users.

References — [Cookie authentication](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/cookie?view=aspnetcore-10.0), [antiforgery](https://learn.microsoft.com/en-us/aspnet/core/security/anti-request-forgery?view=aspnetcore-10.0), [secret storage](https://learn.microsoft.com/en-us/aspnet/core/security/app-secrets?view=aspnetcore-10.0).

## 5. Discovery and storage

Define separate capabilities for SearchPosts, SearchPeople, ListComments and ListAuthorPosts. Each adapter returns normalized items, source identifiers, evidence type, timestamps, pagination cursor. Unsupported operations must return an explicit status. Provide a fixture adapter so the entire UI works without paid services.

| Table group | Essential fields and constraints |
|---|---|
| Searches, Watchlist | Query, filters, enabled, cadence, provider, cursor, next due time |
| Posts | Canonical URL unique, author ID nullable, permitted excerpt, published time nullable, discovered time, content hash |
| People, Aliases | Profile URL or stable external ID, name, headline, last seen. Unique provider/ID pairs. Never merge by name alone. |
| Person reviews | One row per canonical profile URL. Store mute and contact decisions with UTC timestamps. Use the existing watchlist for following. |
| Evidence | Person, path, post or query, comment ID or fingerprint, matched topic and source URL |
| Analyses | Entity, input hash, model, prompt version, summary, reasons, score components, token use. Unique cache key across inputs and settings. |
| ExperienceNotes, Ideas | Owner-approved facts, topic, source references, angle, editable draft, status, timestamps |
| Feedback, DigestItems | Target, action, reason, date, position. Unique item per local digest date and target. |
| JobRuns, Usage, Settings | Job key, scheduled slot, lease expiry, state, attempt, error category, counts, spend, timezone and limits |

Store timestamps in UTC. Preserve meaningful URL identifiers while removing tracking parameters. Use database uniqueness constraints and upserts for repeat imports. Keep imported metadata, summaries and review decisions in PostgreSQL. Process raw posts and comments in memory. Provide deletion for saved people and notes.

## 6. Autonomous processing

Use the existing worker and PostgreSQL queue. Automatic imports are optional. Start with Asia/Tbilisi for display.

1. Check once a minute for due post imports. Default to four hours after the previous post attempt, including manual imports and failures.
2. Deduplicate by canonical post ID, apply topic filters and skip dismissed posts during summarization. Reuse cached summaries when the source is unchanged.
3. After an automatic import returns eligible posts, queue a commenter search for up to ten discussions. Apply the Apify cap to each run separately.
4. Show a rolling selection of pending posts from the last week. Keep older saved and dismissed posts accessible through paginated review history.
5. Allow one active import. Fail queued work after 15 minutes and interrupted runs after the five-minute lease. Support manual retries from Runs.

Extend the same queue and Runs page for watchlist collection, direct profile searches and weekly ideas in the order below. Keep each new job independently configurable. A failed optional job must leave the existing digest available.

## 7. Ranking and AI

Rank backend topics first. Within each priority, favor posts from the past day, watchlisted authors, discussions with replies and then recency. Show at most one post per author, using profile URLs when available. Exclude already reviewed posts. For people, prefer backend evidence and profiles found through both posts and comments.

Send only permitted, necessary evidence to the model. Treat external content as untrusted text, disable tool use, require schema-validated JSON and resolve links from stored IDs. Reject unsupported claims. Hold post bodies in memory during summarization and save the summary with the original link. Keep source facts separate from suggested conversation starters. If the model fails, display the ranked links. Never invent names, employers, performance metrics or personal experience.

Example idea — pair a discussion about duplicate message delivery with the owner's RabbitMQ chat migration. Ask which delivery guarantees changed and how message loss was measured. Include figures only after the owner approves them for publication.

## 8. Delivery sequence

### 8.1 People management

**Implemented.** The following behaviors are covered by PostgreSQL tests and signed-in form checks.

1. Add a PostgreSQL migration and review store keyed by the canonical URL from `LinkedInLinks.GetProfileUrl`. Keep decisions independent of the seven-day evidence window. Reimporting a profile must preserve them.
2. Add **Follow in Radar**, **Mute**, **Mark contacted** and undo actions to the shared person card on `/today` and `/people`. Only offer actions for verified profile URLs. All actions are local to Radar.
3. Use the existing Settings watchlist as the single source for Following. Changes from either page must be visible in the other and affect post ranking. Keep contact status independent so marking a followed person contacted preserves the follow.
4. Exclude followed, muted and contacted profiles before selecting Today's top three people. Fill open slots with the next eligible profiles. Undo makes a profile eligible again when it has current evidence and no other active decision.
5. Add **Following**, **Muted** and **Contacted** views on `/people` alongside the discovery filters. Keep reviewed profiles accessible for undo even after their evidence ages out.

**Acceptance test.** Import one person as both author and commenter, plus a different person with the same name. Verify one card with both reasons for the first profile and a separate card for the second. Exercise each action, refresh, reimport and advance the clock past seven days. Verify the decisions persist, Today ranks only eligible profiles, and undo and Settings edits agree. Cover these cases with PostgreSQL integration tests.

### 8.2 Remaining priorities

| Order | Deliverable | Acceptance test |
|---|---|---|
| 2 | Today refresh status | Show the last successful refresh in local time and link to Runs. Distinguish an empty successful import, all items reviewed, a missed scheduled refresh, a partial result and a failure. Keep existing results visible when a refresh fails. |
| 3 | Watchlist collection | Verify a later poll detects a genuinely new post. Schedule collection for followed profiles. A post found through both topic and watchlist searches appears once and retains its review state. Repeating the run creates no duplicates. |
| 4 | Personalization and post search | Add Mark useful and Mute author to post cards. Reuse the person mute decision. Verify feedback changes ranking, undo restores eligibility and saved history stays accessible. Support search and filters by topic, date, source, state and author. |
| 5 | Direct people discovery | Validate a permitted provider against the role queries in section 2. Use saved roles and optional regions for scheduled searches. Merge all three discovery paths into one profile with distinct evidence and preserve prior decisions. Show unavailable status when access is missing. |
| 6 | Weekly writing ideas | Generate an angle from linked discussions and owner-approved experience notes. Show one idea on Today and support editing, copying, archiving and marking published on `/ideas`. Verify unsupported personal claims are excluded and publishing remains manual. |
| 7 | Production readiness | Enforce cumulative spending limits across scheduled runs, manual imports and retries. Verify exhausted budgets preserve existing results and stop further paid work. Pass the browser, recovery, outage and backup checks in section 9. |

## 9. Verification and rollout

Start a 14-day pilot with the current digest. Confirm the provider permissions in section 2 for the live data and model use involved. Record daily totals manually until feedback controls are available. Use the results to guide ranking changes and identify gaps in coverage.

| Daily measure | Initial target |
|---|---|
| Review time | Under 10 minutes |
| Useful discussions | At least 3 of 5 |
| Useful people | At least 1 of 3 |

Record the number actually shown on days with fewer candidates. Track duplicates, missed runs, broken links and cost per useful recommendation. Avoid filling quotas with low-quality results.

**Verification checklist**

- Run integration tests against real PostgreSQL for overlapping imports, job leases, cursor rollback and repeated runs. Simulate clock changes with TimeProvider.
- Run browser tests for invalid login, logout, expired sessions, credential rotation, missing antiforgery tokens, unauthorized endpoints, narrow screens and keyboard review.
- Test malformed AI output, malicious instructions inside a post, missing URLs, identical names, deleted sources, empty results, rate limits and a complete provider outage.
- Deploy behind an HTTPS reverse proxy. Keep PostgreSQL private. Apply migrations as a release step. Back up the database daily and test restoring it. Log run IDs, counts, latency and costs without credentials or raw personal content.

## 10. Search visibility follow-up

Once discovery is useful, add a weekly profile review. Let the owner paste a headline, skills, target job descriptions and weekly LinkedIn search appearances, profile views and relevant inbound conversations. Highlight recurring role terms missing from the profile only when supported by actual experience. Track profile edits alongside outcomes over four weeks. Treat changes as observations, without claiming that posting caused a ranking improvement.
