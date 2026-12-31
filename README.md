# LinkedIn Radar

LinkedIn Radar shows a rolling review of discussions and people. A preview with sample posts, people and a writing idea is available before the first live import. PostgreSQL stores post and profile reviews in the Compose setup.

## Set the owner password

Choose a long random password and keep it in your password manager. Run this once with the .NET 10 SDK. The prompt hides your input and prints a salted ASP.NET Core Identity hash.

```sh
dotnet run --project src/Radar.Web -- --hash-password
```

Set `AUTH__LOGIN` and `AUTH__PASSWORD_HASH` in Coolify or in the ignored local `.env` file, one assignment per line. Paste the entire hash, including trailing `=` characters. Remove the old `AUTH__PASSWORD` setting. To rotate the password, generate a new hash and redeploy. Use a fresh password for production if the old one was stored in plaintext.

## Deploy on Coolify

1. Create a Git-based **Docker Compose** application with `/compose.coolify.yaml` and Coolify-managed routing. Assign an HTTPS domain to **web** on internal port **8080**. Traefik handles TLS. No host ports or local certificates are needed.
2. Set the two owner variables above. Coolify generates `SERVICE_PASSWORD_POSTGRES` for the private database. Keep it stable with the database volume. Optionally set `APIFY_API_KEY`, `AI__APIKEY` and `AI__MODEL` for the worker.
3. Deploy and open the HTTPS domain in a private window. Expect Tinyauth first, then Radar’s login. Verify the generated HTTPS router includes `tinyauth-auth@docker`. The [Coolify middleware label](https://coolify.io/docs/core/networking/proxy/traefik/custom-middlewares) references an existing middleware with that name.

Radar trusts forwarded HTTPS and client IP headers only from `coolify-proxy`, resolved at startup. If the proxy has a different name or Docker DNS cannot resolve it, set `RADAR_PROXY_ADDRESS` to its name or IP on the application's Docker network. Restart web if the proxy IP changes. The `migrate` service exits successfully after setup and can be excluded from Coolify's health status.

## Run the local preview

Set the owner credentials above and use an ASP.NET Core development certificate. A process environment variable takes precedence over the matching `.env` value. The local preview runs without an Apify key.

```sh
dotnet dev-certs https
dotnet run --project src/Radar.Web -- --urls https://localhost:7043
```

Open `https://localhost:7043` and sign in. If your browser does not trust the development certificate, use `dotnet dev-certs https --trust` where supported. A restart invalidates the login cookie.

## Run with PostgreSQL

Keep `AUTH__LOGIN` and `AUTH__PASSWORD_HASH` in `.env`. Add `RADAR_DB_PASSWORD` and `RADAR_HTTPS_PASSWORD` with separate random values. In Compose’s `.env` syntax, single-quote values that contain characters such as `$` or `#`.

Create a local HTTPS certificate in the ignored `.radar` directory. Use the same password you set for `RADAR_HTTPS_PASSWORD`.

```sh
mkdir -p .radar
dotnet dev-certs https -ep .radar/radar.pfx -p '<your RADAR_HTTPS_PASSWORD>'
RADAR_UID="$(id -u)" RADAR_GID="$(id -g)" docker compose up --build -d
```

The migration service waits for PostgreSQL, applies EF Core migrations, and loads the sample posts before the web app starts. The app and migration service connect through a private Unix socket. Open `https://localhost:7043`, save or dismiss a post, and use **Posts** to find it or undo your decision. Use `RADAR_HTTPS_PORT` in `.env` if you need a different local port. `docker compose down` stops the stack and preserves the PostgreSQL volume.

For a .NET run against an existing PostgreSQL instance, set `CONNECTIONSTRINGS__RADAR` in the process environment, run `dotnet run --project src/Radar.Web -- --migrate` once, then start the web app. Reapplying migrations and loading sample posts preserves review state.

## Discovery provider

HarvestAPI via Apify is the selected provider for the first live digest. Prioritize .NET, backend engineering, microservices, software architecture, ASP.NET Core, SQL Server (MSSQL), and PostgreSQL. Angular and other frontend topics are secondary and have no reserved slots in Today.

The default searches cover RabbitMQ delivery, ASP.NET Core performance, .NET backend work, architecture, SQL Server, and PostgreSQL. Today shows up to five pending discussions from the past week, one per author. It prioritizes backend topics, then posts from the last day, watchlisted authors, discussions with replies, and finally newer posts. Each Apify import defaults to a $0.10 cap and requests up to five posts per query. [HarvestAPI input schema](https://apify.com/harvestapi/linkedin-post-search/input-schema), [Apify run options](https://docs.apify.com/api/v2/actors-runs-post)

### Import posts

Set `APIFY_API_KEY` in `.env` for the import worker. Use **Refresh discussions** on `/runs` or run the CLI import.

```sh
docker compose up -d --build
docker compose run --rm --build harvest-import
```

Today shows the time of the last discussion import next to the date. Follow the timestamp or refresh warning to Runs for details. Failed refreshes leave earlier results available. Once all current discussions and people are reviewed, Today shows “You’re all caught up.”

Save, dismiss and profile decisions update the list in place with an **Undo** notification. With JavaScript disabled the same forms work through a page reload.

The first successful post import turns off sample data, even if the search was empty. Imported records and review decisions stay in PostgreSQL. Use **Posts** to browse saved and dismissed posts in pages of 25, including older posts. If a request fails or times out, check Apify Runs before retrying.

### Discover people

People to review shows up to three distinct people from current discussions. Open **People** to filter authors and commenters. Radar merges entries by LinkedIn profile URL and shows the evidence for each discovery path.

On Today or People, choose **Follow in Radar** or open **···** for **Mute** and **Mark contacted**. Each action removes that profile from Today’s people suggestions and makes room for another candidate. Use **Undo** immediately or open **People** and select **Following**, **Muted** or **Contacted** to change a decision later, even after the discussion leaves the weekly view.

- **Follow in Radar** uses the same 25-profile watchlist as Settings. It gives existing posts by that author priority in Today.
- **Mute** hides a person from suggestions. Their posts remain eligible for review.
- **Mark contacted** records that you reached out. It preserves any existing follow.

These actions stay in Radar. A profile becomes eligible for Today again when you clear all active decisions and there is recent evidence. You can combine a status with the Authors or Commenters filter.

Author profiles come with the post import. To look for commenters, run this after importing posts.

```sh
docker compose run --rm --build harvest-import --import-comments
```

This checks up to five top-level comments each on ten current discussions, with the current Apify cap applied to this run. Radar checks discussions with more known replies first, matches comments against the selected topics, and stores the profile, matched topic, and source link. Comment text is processed in memory. People shows evidence from discussions published in the past week. [HarvestAPI comment actor input](https://apify.com/harvestapi/linkedin-post-comments/input-schema), [Apify run options](https://docs.apify.com/api/v2/actors-runs-post)

### OpenAI summaries

Set `AI__MODEL=gpt-6-luna` and `AI__APIKEY` in `.env` for the import worker and CLI. Pick a different Responses API model with Structured Outputs support by changing `AI__MODEL`. Both variables are required for summaries. With either missing, Radar imports links. [GPT-6 Luna model](https://developers.openai.com/api/docs/models/gpt-6-luna), [Responses API Structured Outputs](https://developers.openai.com/api/docs/guides/structured-outputs)

The importer holds the body in memory and writes the generated summary and post link. Each import can request one batch of up to five uncached summaries. Repeat imports reuse summaries for the same post text and model. Dismissed posts use no new summary slots. When OpenAI is disabled, unchanged posts keep their cached summaries. Today shows the original link when a summary is unavailable. The importer requests `store: false`. OpenAI's API data controls still apply to the text it processes. [OpenAI API data controls](https://developers.openai.com/api/docs/guides/your-data)

With an existing database, set `CONNECTIONSTRINGS__RADAR` and `APIFY_API_KEY` in the process environment. For summaries, set `AI__MODEL` and `AI__APIKEY` there as well. Apply migrations first, then run `dotnet run --project src/Radar.Web -- --import-harvest`.

## Settings

Open `/settings` after signing in to edit topics, add search phrases, exclude phrases, set your time zone, and adjust the per-import Apify cap and the number of new OpenAI summaries. Settings are saved in PostgreSQL. The time zone applies immediately. Topic, phrase, and limit changes apply to future imports. A cap of zero pauses Apify, and a summary limit of zero reuses cached summaries without requesting new ones. Expand **Import limits and providers** for the caps and provider configuration status.

### Filter by profile location

In **Settings → Excluded profile locations**, enter two-letter country codes separated by commas or new lines. You can also enter `Africa` ([UN geographic region](https://unstats.un.org/unsd/methodology/m49/overview/)) or `Arab League` ([member countries](https://digitallibrary.un.org/record/4058601/files/1413333-EN.pdf#page=9)). Clear the field to turn the filter off.

Radar uses the last country reported on a personal LinkedIn profile. The listed country may differ from the person's residence or the location of a job. People with no known country stay visible. Settings changes immediately affect known profiles in **Today** and **People → Recent**. Posts, Following, Muted and Contacted remain accessible. Hidden discussions use no new summary slots and are skipped when searching for commenters.

With the filter on, the next [post](https://apify.com/harvestapi/linkedin-post-search/input-schema) and [comment](https://apify.com/harvestapi/linkedin-post-comments/input-schema) imports request detailed profiles. This can reduce the number of results under the same Apify cap. Radar stores only the country code as additional location data, keyed by profile URL. Existing profiles gain a location when they appear again in an import. There is no separate lookup or backfill.

### Automatic imports

In **Settings → Schedule**, enable **Automatically import posts and commenters**. This is off by default. The worker checks once a minute. It starts a post search when due and queues a commenter search if posts were imported. Each search has its own Apify cap. With the default settings, one cycle can use up to $0.20 on Apify, plus any OpenAI usage.

The default interval is four hours from the last completed post attempt, including failures and manual refreshes. The first search is due immediately if no posts have been requested. Open **Runs** to see the next run and recent results. Disable automatic imports to return to manual refreshes.

Watchlist profiles affect ranking. Direct profile search, separate watchlist collection, writing ideas and their daily or weekly schedules are still planned.

## Runs

Open `/runs` to refresh discussions, find commenters, and retry failed imports. The page shows recent import counts, the last successful run for each import, Apify-reported cost when available, and OpenAI token usage when reported. History starts with imports made after the Runs migration. [Apify run reporting](https://docs.apify.com/api/v2/actor-run-get)

The Compose `worker` service processes the same PostgreSQL queue used by the CLI. Radar accepts one queued or running import at a time. Each request uses the import limits saved when execution starts. Queued requests expire after 15 minutes. After an interrupted run, check Apify before retrying.

For a non-Compose deployment, apply migrations and run `dotnet run --project src/Radar.Web -- --run-worker` with the database connection and provider credentials in the worker's environment. To enable the dashboard controls while keeping tokens in the worker, set `Radar__ApifyConfigured=true` in the web app's environment.


## Tests

Run `dotnet test Radar.slnx`. Set `RADAR_TEST_DATABASE` to a PostgreSQL test connection string to include database tests. They create and remove their own schema. Provider tests use synthetic responses.
