# LinkedIn Radar provider probe

The .NET 10 console probe implements the first part of [milestone 0](../../LinkedIn-Radar-Implementation-Plan.md#2-first-milestone--prove-access-before-building-around-a-provider). It measures whether indexed search returns direct post and profile links for the plan's six scenarios. Fixture results are synthetic. Live output is for local review, and the probe writes results to the terminal without saving them or sending them to a model.

## Run it

From the repository root, run the fixture without credentials or network access.

```sh
dotnet run --project tools/Radar.ProviderProbe -- --fixture
```

For a live run, inject a Brave Search API key into the process as `SEARCH__APIKEY`. Use a local terminal without persistent output capture unless the provider agreement permits storing results. The probe calls Brave only. Open returned links manually when reviewing them.

```sh
dotnet run --project tools/Radar.ProviderProbe -- --live
dotnet run --project tools/Radar.ProviderProbe -- --live /path/to/known-urls.json
```

The optional JSON file provides a coverage baseline. Select known links independently before the run. Use `rabbitmq`, `aspnet-latency`, `angular-migration`, `engineering-managers`, `staff-engineers`, or `technical-recruiters` as keys. Each value is a nonempty array of direct links of the corresponding kind. The probe uses these links locally to count coverage. This example uses synthetic URLs.

```json
{
  "rabbitmq": ["https://www.linkedin.com/feed/update/urn:li:activity:1001/"],
  "engineering-managers": ["https://www.linkedin.com/in/radar-sample-manager/"]
}
```

### HarvestAPI on Apify

Create a token under **Settings → API & Integrations** in Apify Console. Keep it in the project's gitignored `.env` as `APIFY_API_KEY` and inject that variable into the process when running the probe. `APIFY_TOKEN` is also accepted. The probe passes it to Apify as a bearer token. [Apify token setup](https://docs.apify.com/agents/quickstart#prerequisites).

```sh
dotnet run --project tools/Radar.ProviderProbe -- --apify-fixture
dotnet run --project tools/Radar.ProviderProbe -- --apify
```

The live mode starts one [HarvestAPI Post Search Actor](https://apify.com/harvestapi/linkedin-post-search) run for each of the three engineering topics. It asks for up to ten posts since the preceding 48-hour cutoff, sorted by date. Each run uses limited Actor permissions and sets a $0.10 charge limit. Comments and reactions are disabled. Apify keeps the Actor's output in a dataset, and the probe prints aggregate counts from the returned metadata. Review individual results in Apify Console. A timeout can leave a run active, so check the Runs tab before retrying. [Apify run options](https://docs.apify.com/api/v2/actor-run-sync-get-dataset-items-post).

An optional `known-urls.json` argument works with `--apify`. Use examples from the same 48-hour window to measure recall.

## Compare results

- The probe requests up to two pages of ten web results per scenario. It requests the second page only if Brave reports more results. **Known URLs found** measures unique known links recovered across the inspected pages. Empty result sets and request failures have separate statuses.
- Check the top ten direct links per scenario for relevance, accessibility, attribution and freshness. Count the useful results among those reviewed and record how many candidates were available. The indexed page date can be a publication or modification date. Verify publication dates on the source when they matter. Apply the plan's target of seven useful results when ten candidates are available.
- Estimate cost per useful recommendation by dividing the total request cost by the number of manually verified useful results. Record “no useful results” for a zero denominator. Keep aggregate measurements and any evidence your provider agreement permits.

## Provider readiness

| Capability | Brave Web Search | LinkedIn Community Management API |
| --- | --- | --- |
| Topic posts | Returned 3–8 direct links per topic. The follow-up using the one-month freshness filter returned zero direct posts. | No general topic search documented. |
| Direct people search | Returned 9–15 direct links per role query. Role evidence and profile accessibility need manual review. | No general profile discovery documented. |
| Authors | Title or snippet can contain a name. Verified post-to-profile attribution is unavailable in this probe. | An author URN can be present on posts within granted scope. Access and profile resolution for the intended sources are unverified. |
| Commenters | Unavailable as structured comments with verified authors and parent posts. | A comments endpoint exists. Access to comments on the ten intended sample posts is unverified. |
| Watchlist | Unavailable as a reliably attributed, incremental author feed. | Author finder exists within member or organization permissions. A five-author, two-run comparison is pending approved access. |
| Authorization and display | Search API key required. Confirm the account's terms cover the intended display. | No approved account or scope verified for this project. |
| Retention and AI | Standard terms permit transient operational storage. Confirm account-specific rights for durable fields, display and each proposed model use before enabling them. | Confirm retention by field and the approved AI use case. LinkedIn's developer policy restricts generating content from third-party Marketing API posts. |
| Pagination, rate limit and cost | Zero-based page offset. Published Search plan lists 50 queries per second and $5 per 1,000 requests. At list price, 12 requests cost $0.06 before credits. | Pagination and limits depend on the endpoint and access tier. Cost per useful result is unmeasured. |

[Brave API reference](https://api-dashboard.search.brave.com/api-reference/web/search/get), [Brave pricing](https://brave.com/search/api/), [Brave terms](https://api-dashboard.search.brave.com/terms-of-service), [LinkedIn Posts API](https://learn.microsoft.com/en-us/linkedin/marketing/community-management/shares/posts-api), [LinkedIn Comments API](https://learn.microsoft.com/en-us/linkedin/marketing/community-management/shares/comments-api), [LinkedIn automation rules](https://www.linkedin.com/help/linkedin/answer/a1341387), [LinkedIn developer AI policy](https://learn.microsoft.com/en-us/linkedin/marketing/developer-ai-policy).

## Live results on 2026-12-28

| Scenario | Web results in two pages | Direct links with snippets | Known URLs recovered | Keyword check on displayed candidates |
| --- | ---: | ---: | ---: | ---: |
| RabbitMQ delivery failures | 20 | 3 | 0/2 | 3/3 |
| ASP.NET Core latency | 20 | 5 | 0/2 | 4/5 |
| Angular migration | 19 | 8 | 0/2 | 7/8 |
| .NET engineering managers | 20 | 9 | 0/2 | 6/9 |
| .NET staff engineers | 17 | 9 | 0/1 | 3/9 |
| .NET technical recruiters | 20 | 15 | 0/2 | 5/10 |

The baseline used a small set of links selected from an independent search index before running Brave. The keyword check looked for the intended topic and task, or role and .NET evidence, in titles and snippets. A manual review of relevance and link accessibility is still pending. Baseline examples include a [RabbitMQ delivery post](https://www.linkedin.com/posts/jay-s9_distributedsystems-softwareengineering-python-activity-7503040731276820481-aS8D), [an ASP.NET Core latency post](https://www.linkedin.com/posts/abhishek-suman-0021411b7_where-does-an-api-request-actually-spend-activity-7504177573103403009-GvVl), and [an Angular migration post](https://do.linkedin.com/posts/deborahkurata_migrate-to-angular-standalone-components-activity-7070067431506862081-aDE8).

Brave supplied a page date for 15 of the 16 topic post results. None of those dates fell within the prior 30 days. Three follow-up requests using `freshness=pm` returned six web results and zero direct posts. The initial and follow-up requests totaled about $0.075 at the public list price before credits. The report retains aggregate measurements. [Brave Web Search reference](https://api-dashboard.search.brave.com/api-reference/web/search/get), [Brave pricing](https://brave.com/search/api/).

These runs support keeping Brave as an exploratory search source. For a daily digest, we need a provider that reliably returns recent posts and permits the storage Radar needs. Verified post-to-profile attribution, commenter discovery and repeat watchlist collection still need a permitted data source.

## Tavily live results on 2026-12-28

Tavily Search supports domain and publication-date filters. Its published guidance permits retaining search output subject to the original source's rights. The keyless request returned HTTP 429. The live comparison used `TAVILY_API_KEY` and the authenticated Search API with cached results, up to 20 web results per request, and the same three topic queries and six known post URLs as the Brave probe. [Tavily setup guide](https://www.tavily.com/agent-setup/SKILL.md), [Search API reference](https://docs.tavily.com/documentation/api-reference/endpoint/search), [storage guidance](https://help.tavily.com/articles/1612400809-storing-caching-retaining-output).

| Topic | Direct posts without date filter | Known URLs recovered | Direct posts with one-month filter | Month results matching topic terms | Month results dated within 48 hours |
| --- | ---: | ---: | ---: | ---: | ---: |
| RabbitMQ delivery failures | 11 | 1/2 | 9 | 3/9 | 0 |
| ASP.NET Core latency | 4 | 0/2 | 7 | 6/7 | 0 |
| Angular migration | 8 | 0/2 | 3 | 2/3 | 0 |

The corrected run read both ISO and RFC-formatted dates. Tavily dated six unfiltered results, all older than 30 days, and all 19 results from the one-month filter. Three one-week searches returned three direct posts across the topics. None passed the topic keyword check. The nine benchmark and follow-up queries plus the six repeat queries to correct the date count used 15 credits. The keyword check measured visible terms in titles and excerpts. Source dates and link accessibility still need manual verification for a candidate that qualifies on freshness. [Tavily date field reference](https://docs.tavily.com/documentation/api-reference/endpoint/search).

Tavily surfaced more indexed topic posts than Brave in this comparison. Its dated results still fell outside the digest's preferred 48-hour window. People, author attribution, comments and watchlists were outside this Tavily run.

## HarvestAPI on Apify live results on 2026-12-28

All three authenticated Actor runs succeeded. RabbitMQ and ASP.NET Core each returned zero posts. Angular returned three direct posts, each with a provider-reported date within 48 hours and an author profile URL. All three matched Angular and migration, standalone, or upgrade terms in a local keyword check. Manual link and relevance review is still pending. Apify reported $0.00815 in combined usage.

The older comparison links preceded the 48-hour cutoff, so this run measures freshness and yield rather than recall against that sample. Comments and watchlists were outside this run.

### Coverage and engagement follow-up

The second topic test used Boolean queries, a one-week provider filter, newest-first sorting, and a ten-post limit per query. The checks below used the dates HarvestAPI returned and a local keyword check. The change in query wording and search window means this run cannot isolate which change improved coverage.

| Topic | Query | Direct posts | Dated within 48 hours | Dated within 48 hours and matched topic terms |
| --- | --- | ---: | ---: | ---: |
| RabbitMQ | `RabbitMQ AND (delivery OR retry OR redelivery OR "dead letter")` | 10 | 10 | 10 |
| ASP.NET Core | `("ASP.NET Core" OR ASPNETCORE) AND (latency OR performance OR profiling)` | 9 | 9 | 8 |
| Angular | `Angular AND (migration OR standalone OR upgrade)` | 10 | 10 | 10 |

- **Comments.** HarvestAPI returned four root comments from each of ten engineering threads selected from public listings that showed comments. All 40 had distinct IDs, text, a person profile URL, a comment permalink, and a parent ID matching an input thread. The live rows omitted the `type` field shown in the Actor's sample. [Comment Actor](https://apify.com/harvestapi/linkedin-post-comments), [sample thread](https://www.linkedin.com/posts/roberto-heckers-2313453b_angular-activity-7425462535283392512-FW3J).
- **Watchlist.** Two consecutive reads of five selected authors returned the same 12 posts from four authors. All 12 retained their Actor IDs, dates and attribution. Enea Jahollari's profile returned zero posts on both reads. A later poll needs to verify detection of genuinely new posts. [Profile posts Actor](https://apify.com/harvestapi/linkedin-profile-posts), [profile used in the trial](https://de.linkedin.com/in/enea-jahollari).
- **Cost.** Apify reported approximately $0.19 in usage for the three searches, one comment run and two profile-post runs.

These checks support using HarvestAPI as the candidate for a fixture-backed first digest. Confirm storage and display rights before persisting live results, and validate the watchlist after new posts have had time to appear. The follow-up measured field completeness and keyword relevance. It leaves manual link review, direct people search and useful-comment review outstanding. [Post search Actor](https://apify.com/harvestapi/linkedin-post-search), [LinkedIn automation rules](https://www.linkedin.com/help/linkedin/answer/a1341387).
