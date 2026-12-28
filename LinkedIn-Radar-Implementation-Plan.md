# LinkedIn Radar implementation plan

Build a single-user web app that finds useful LinkedIn discussions, people and writing opportunities while the browser is closed. The daily review should take less than ten minutes. Opening LinkedIn is optional until the user wants to read the original, comment, connect or publish.

## 1. Architecture and scope

Use .NET 10, ASP.NET Core Razor Pages, EF Core and PostgreSQL. Deploy one always-on app container and one database with Docker Compose. Use server-rendered HTML, responsive CSS and small JavaScript enhancements for inline actions. This keeps login, forms, background jobs and deployment in one project. A separate SPA, message broker and vector database can wait until there is a measured need.

- **Radar.Web** hosts pages, authentication, configuration and a BackgroundService. Organize pages by feature. Keep page handlers thin.
- **Radar.Core** owns discovery contracts, ranking rules, feedback, digest composition and source permissions. Pass TimeProvider into time-dependent logic.
- **Radar.Infrastructure** implements EF mappings, migrations, typed HTTP clients, model calls and job storage.
- **Radar.Tests** covers rules, provider contracts, PostgreSQL integration and browser flows. Use synthetic fixtures in CI.

The owner controls interests and schedules through the UI. Credentials and API keys come from the deployment environment. All LinkedIn interactions remain manual. No LinkedIn password, session cookies, unattended browser, auto-likes, invitations or publishing.

## 2. First milestone — prove access before building around a provider

Time-box the initial investigation to 1–2 developer days. Build a small .NET console probe that outputs a comparison table. Run it against a web search API for indexed public results and, where available, an authorized data provider with explicit permissions for the intended use. Treat vendor claims as hypotheses. The scenarios below define the initial comparison. The first live digest follows the topic priorities under First visit.

| Discovery path | Probe | Evidence required |
|---|---|---|
| Posts by topic | Search for RabbitMQ delivery failures, ASP.NET Core latency and Angular migrations | Direct post URL, author, timestamp if available, usable text or snippet |
| Authors | Resolve authors of matching posts | Profile URL and supporting post |
| Commenters | Inspect discussions on ten known posts with comments | Comment text, author profile URL and parent post URL. Comment permalink if supplied |
| Direct people search | Search for .NET engineering managers, staff engineers and technical recruiters independently of posts | Profile URL, title or other evidence of fit, query that surfaced them |
| Watchlist | Check five selected authors twice | Correct attribution, new items on second run, stable identifiers |

For each provider record authorization, allowed storage duration, rights to display and process text with AI, pagination, freshness, rate limits, price per useful result and missing fields. Measure the share of known examples recovered. Verify links manually on a sample. Never infer a profile URL from someone's name.

**Decision rule.** Choose the least expensive permitted combination that returns useful evidence. Start with a target of 7 relevant results among the top 10 reviewed for each supported path. Record coverage separately from relevance. A provider returning one perfect result from ten known examples has poor coverage. If a path lacks access, show it as unavailable and continue with supported paths. Comment discovery stays an outstanding requirement until proven live. Do not describe a search snippet as a complete post.

Review [LinkedIn's automation rules](https://www.linkedin.com/help/linkedin/answer/a1341387) and the [LinkedIn developer AI policy](https://learn.microsoft.com/en-us/linkedin/marketing/developer-ai-policy) for applicable API use. Public visibility alone does not establish rights to store or send content to a model. Apply restrictions before persistence and again before model calls.

## 3. Web UI

Design for desktop and mobile. Make Today the default page. Avoid infinite scrolling and unnecessary detail pages.

| Route | What the owner can do |
|---|---|
| /login | Enter the configured login and password. See a generic error for failed attempts. |
| /today | Review up to 5 posts, 3 people and 1 idea. See last successful refresh, partial failures and a clear end to the review. |
| /posts | Search and filter by topic, date, source, saved state and author. Open the original, save, dismiss, mute author or mark useful. |
| /people | Filter by author, commenter or direct search. See evidence, open profile, follow in Radar, mute or mark contacted. |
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
| AUTH__PASSWORD | Required long, randomly generated owner password |
| CONNECTIONSTRINGS__RADAR | Required PostgreSQL connection string |
| SEARCH__APIKEY | Search provider credential when enabled |
| DATA__APIKEY | Optional second provider credential |
| AI__APIKEY and AI__MODEL | Required only for model-assisted features |

1. Read login and password from the process environment at startup. For local runs, use the ignored `.env` file for variables absent from the process environment. Fail closed if either credential is absent or blank. Never ship default credentials. Keep real values out of source control, Docker images, logs, diagnostics, the browser and application tables. Commit only empty placeholders.
2. On startup create a salted in-memory password hash with PasswordHasher. Verify every attempt against that hash, including unknown logins. Apply per-client and global login throttling. Trust forwarded client addresses only from the configured proxy.
3. Require authentication by default. Allow anonymous access to the login page and necessary static assets only. Use antiforgery validation on all state-changing forms, including login, logout and manual refresh. Accept local return URLs only.
4. Issue a Secure, HttpOnly, SameSite=Lax cookie with an eight-hour absolute lifetime over HTTPS. Include a random startup identifier in the ticket and reject mismatches in ValidatePrincipal. This deliberately signs the owner out on every restart, including credential rotation. Run a single replica.
5. Rotate credentials by changing the environment and restarting the app. Use a secret manager or protected deployment environment to inject values. Environment variables remain readable to sufficiently privileged host users.

References — [Cookie authentication](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/cookie?view=aspnetcore-10.0), [antiforgery](https://learn.microsoft.com/en-us/aspnet/core/security/anti-request-forgery?view=aspnetcore-10.0), [secret storage](https://learn.microsoft.com/en-us/aspnet/core/security/app-secrets?view=aspnetcore-10.0).

## 5. Discovery and storage

Define separate capabilities for SearchPosts, SearchPeople, ListComments and ListAuthorPosts. Each adapter returns normalized items, source identifiers, evidence type, timestamps, pagination cursor and applicable use restrictions. Unsupported operations must return an explicit status. Provide a fixture adapter so the entire UI works without paid services.

| Table group | Essential fields and constraints |
|---|---|
| Searches, Watchlist | Query, filters, enabled, cadence, provider, cursor, next due time |
| Posts | Canonical URL unique, author ID nullable, permitted excerpt, published time nullable, discovered time, content hash |
| People, Aliases | Profile URL or stable external ID, name, headline, last seen. Unique provider/ID pairs. Never merge by name alone. |
| Evidence | Person, path, post or query, comment ID or fingerprint, permitted excerpt, source URL, expiry |
| Analyses | Entity, input hash, model, prompt version, summary, reasons, score components, token use. Unique cache key across inputs and settings. |
| ExperienceNotes, Ideas | Owner-approved facts, topic, source references, angle, editable draft, status, timestamps |
| Feedback, DigestItems | Target, action, reason, date, position. Unique item per local digest date and target. |
| JobRuns, Usage, Settings | Job key, scheduled slot, lease expiry, state, attempt, error category, counts, spend, timezone and limits |

Store timestamps in UTC. Preserve meaningful URL identifiers while removing tracking parameters. Use database uniqueness constraints and upserts for repeat imports. Expire restricted source content and dependent summaries according to provider terms. Keep only permitted references. Provide deletion for saved people and notes.

## 6. Autonomous processing

Use a hosted worker polling PostgreSQL every minute. Suggested defaults are editable. Start with Asia/Tbilisi for display and scheduling.

1. **Every four hours** collect new topic and watchlist posts. Use provider cursors or an overlapping lookback window. Commit imported rows and cursor changes together.
2. **After collection** remove duplicates, muted authors and excluded topics. Rank cheaply before fetching comments on the ten most promising discussions. Record authors and commenters as separate evidence paths.
3. **Daily at 07:00** run direct profile searches. Include people who have never appeared in a monitored discussion.
4. **Daily at 08:00** build a digest from recent unseen results. Prefer the past 48 hours. Mark older fallback material. Keep the published review stable until an explicit rebuild. Show newly discovered material in the other tabs.
5. **Monday at 07:30** produce three writing ideas from recent themes and owner-approved experience notes. Surface one unused idea at a time. Show fewer if evidence is weak.
6. **Nightly** enforce retention, trim job history and reconcile usage. Optionally add an email link to Today once the dashboard is useful.

Use a unique job key per scheduled slot, atomic claim with an expiring lease and a heartbeat. On restart reclaim abandoned work and run one catch-up per overdue job. Manual refresh uses the same queue. Retry transient failures with jitter and Retry-After, cap attempts, and pause invalid credentials. A failing provider cannot block the rest of the digest. Enforce request and model spending caps before dispatch. Cache hits consume no new model budget.

## 7. Ranking and AI

Start with transparent weights. Score each component from 0 to 1, then apply these percentages.

| Candidate | Suggested weights |
|---|---|
| Post | 35% topic match, 25% practical engineering detail, 20% opportunity to contribute, 15% freshness, 5% preferred author |
| Person | 35% target role, 30% relevant evidence, 20% shared interests, 15% repeated useful contributions |

Give unknown fields a neutral value and show evidence confidence separately. Use topic priority in the topic-match score so primary topics take precedence in Today. Allow at most one post per author in Today. Exclude muted profiles and already reviewed items. Apply small bounded preference changes after explicit feedback. Provide a reset. Do not treat opening a link as endorsement.

Send only permitted, necessary evidence to the model. Treat external content as untrusted text, disable tool use, require schema-validated JSON and resolve links from stored IDs. Reject unsupported claims. Hold post bodies in memory during summarization and save the summary with the original link. Keep source facts separate from suggested conversation starters. If the model fails, display the ranked links. Never invent names, employers, performance metrics or personal experience.

Example idea — pair a discussion about duplicate message delivery with the owner's RabbitMQ chat migration. Ask which delivery guarantees changed and how message loss was measured. Include figures only after the owner approves them for publication.

## 8. Delivery sequence

Estimates assume one experienced .NET developer working full-time. Provider approvals and observation periods are separate.

| Milestone | Effort | Acceptance test |
|---|---|---|
| 0. Provider probe | 1–2 days | Produce a capability, cost and permission matrix. Identify gaps by discovery path. |
| 1. Secure web skeleton | 1–2 days | Compose starts, migrations apply, login works and anonymous access is denied. Review synthetic cards on mobile and desktop. |
| 2. First working digest | 2–3 days | One live permitted search runs with the browser closed. Today shows ranked posts with links. Save and dismiss persist across refreshes. |
| 3. People discovery | 2–4 days | Exercise all three paths with fixtures and each available path live. One person found twice has one card with both reasons. |
| 4. AI and personalization | 2–3 days | Summaries reference real evidence, ideas use approved notes, feedback changes ranking and budget exhaustion falls back cleanly. |
| 5. Deployment and reliability | 1–2 days | HTTPS, backup restore, restart recovery, stale-data warning, throttling and provider outage tests pass. |

**Total estimate — 9–16 developer days.** First useful digest in 4–7 days if access is available. Reassess after the provider probe.

## 9. Verification and rollout

- Run integration tests against real PostgreSQL for overlapping imports, job leases, cursor rollback and repeated runs. Simulate clock changes with TimeProvider.
- Run browser tests for invalid login, logout, expired sessions, credential rotation, missing antiforgery tokens, unauthorized endpoints, narrow screens and keyboard review.
- Test malformed AI output, malicious instructions inside a post, missing URLs, identical names, deleted sources, empty results, rate limits and a complete provider outage.
- Deploy behind an HTTPS reverse proxy. Keep PostgreSQL private. Apply migrations as a release step. Back up the database daily and test restoring it. Log run IDs, counts, latency and costs without credentials or raw personal content.
- Pilot for 14 days. Track review time, useful posts and people per digest, duplicates, missed runs, broken links and cost per useful recommendation. Initial targets are under ten minutes per review, at least three useful posts out of five and one useful person out of three on days with sufficient material. Avoid filling quotas with low-quality results.

## 10. Search visibility follow-up

Once discovery is useful, add a weekly profile review. Let the owner paste a headline, skills, target job descriptions and weekly LinkedIn search appearances, profile views and relevant inbound conversations. Highlight recurring role terms missing from the profile only when supported by actual experience. Track profile edits alongside outcomes over four weeks. Treat changes as observations, without claiming that posting caused a ranking improvement.
