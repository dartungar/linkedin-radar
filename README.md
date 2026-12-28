# LinkedIn Radar

LinkedIn Radar shows a daily review of discussions, people, and one writing idea. Sample mode is the default. PostgreSQL stores post reviews in the Compose setup.

## Run the local preview

Use the .NET 10 SDK and an ASP.NET Core development certificate. For local runs, put `AUTH__LOGIN` and `AUTH__PASSWORD` in the repository’s `.env`, one assignment per line. Use a long, random password. You can quote values that contain spaces or `#`. A process environment variable takes precedence over the matching `.env` value. The local preview runs without an Apify key.

```sh
dotnet dev-certs https
dotnet run --project src/Radar.Web -- --urls https://localhost:7043
```

Open `https://localhost:7043` and sign in. If your browser does not trust the development certificate, use `dotnet dev-certs https --trust` where supported. A restart invalidates the login cookie.

## Run with PostgreSQL

Keep `AUTH__LOGIN` and `AUTH__PASSWORD` in `.env`. Add `RADAR_DB_PASSWORD` and `RADAR_HTTPS_PASSWORD` with separate random values. In Compose’s `.env` syntax, single-quote values that contain characters such as `$` or `#`.

Create a local HTTPS certificate in the ignored `.radar` directory. Use the same password you set for `RADAR_HTTPS_PASSWORD`.

```sh
mkdir -p .radar
dotnet dev-certs https -ep .radar/radar.pfx -p '<your RADAR_HTTPS_PASSWORD>'
RADAR_UID="$(id -u)" RADAR_GID="$(id -g)" docker compose up --build -d
```

The migration service waits for PostgreSQL, applies EF Core migrations, and loads the sample posts before the web app starts. The app and migration service connect through a private Unix socket. Open `https://localhost:7043`, save or dismiss a post, and use **Review history** to find it or return it to Today. Use `RADAR_HTTPS_PORT` in `.env` if you need a different local port. `docker compose down` stops the stack and preserves the PostgreSQL volume.

For a .NET run against an existing PostgreSQL instance, set `CONNECTIONSTRINGS__RADAR` in the process environment, run `dotnet run --project src/Radar.Web -- --migrate` once, then start the web app. Reapplying migrations and loading sample posts preserves review state.

## Discovery provider

HarvestAPI via Apify is the selected provider for the first live digest. Prioritize .NET, backend engineering, microservices, software architecture, ASP.NET Core, SQL Server (MSSQL), and PostgreSQL. Angular and other frontend topics are secondary and have no reserved slots in Today.

The default searches cover RabbitMQ delivery, ASP.NET Core performance, .NET backend work, architecture, SQL Server, and PostgreSQL. The importer requests the past week, stores eligible results by canonical post ID, and shows the newest pending backend posts first. Today marks posts older than 48 hours. Each Apify import defaults to a $0.10 cap and requests up to five posts per query. [HarvestAPI input schema](https://apify.com/harvestapi/linkedin-post-search/input-schema), [Apify run options](https://docs.apify.com/api/v2/actors-runs-post)

### Import posts

Set `APIFY_API_KEY` in `.env` for the import worker. Use **Refresh discussions** on `/runs` or run the CLI import.

```sh
docker compose up -d --build
docker compose run --rm --build harvest-import
```

Today shows sample data when there are no current imported posts. Imported records expire 48 hours after first import. Repeat imports preserve Save and Dismiss state for those records. Radar hides expired posts immediately and removes them periodically while the web app is running. If a request fails or times out, check Apify Runs before retrying.

### Discover people

People to review shows up to three distinct people from current discussions. Open **Browse people** to filter authors and commenters. Radar merges entries by LinkedIn profile URL and shows the evidence for each discovery path.

Author profiles come with the post import. To look for commenters, run this after importing posts.

```sh
docker compose run --rm --build harvest-import --import-comments
```

This checks up to five top-level comments each on ten current discussions, with the current Apify cap applied to this run. Radar checks discussions with more known replies first, matches comments against the selected topics, and stores the profile, matched topic, and source link. Comment text is processed in memory. The evidence expires with its parent post. [HarvestAPI comment actor input](https://apify.com/harvestapi/linkedin-post-comments/input-schema), [Apify run options](https://docs.apify.com/api/v2/actors-runs-post)

### OpenAI summaries

Set `AI__MODEL=gpt-6-luna` and `AI__APIKEY` in `.env` for the import worker and CLI. Pick a different Responses API model with Structured Outputs support by changing `AI__MODEL`. Both variables are required for summaries. With either missing, Radar imports links. [GPT-6 Luna model](https://developers.openai.com/api/docs/models/gpt-6-luna), [Responses API Structured Outputs](https://developers.openai.com/api/docs/guides/structured-outputs)

The importer holds the body in memory and writes the generated summary and post link. Each import can request one batch of up to five uncached summaries. Repeat imports reuse summaries for the same post text and model. Today shows the original link when a summary is unavailable. The importer requests `store: false`. OpenAI's API data controls still apply to the text it processes. [OpenAI API data controls](https://developers.openai.com/api/docs/guides/your-data)

With an existing database, set `CONNECTIONSTRINGS__RADAR` and `APIFY_API_KEY` in the process environment. For summaries, set `AI__MODEL` and `AI__APIKEY` there as well. Apply migrations first, then run `dotnet run --project src/Radar.Web -- --import-harvest`.

## Settings

Open `/settings` after signing in to edit topics, add search phrases, exclude phrases, set your time zone, and adjust the per-import Apify cap and the number of new OpenAI summaries. Settings are saved in PostgreSQL. The time zone applies immediately. Topic, phrase, and limit changes apply to future imports. A cap of zero pauses Apify, and a summary limit of zero reuses cached summaries without requesting new ones. Provider status shows whether credentials are configured for the importer.

Target roles, regions, watchlist profiles, experience notes, and schedule preferences are saved for their upcoming features. Imports currently run on demand.

## Runs

Open `/runs` to refresh discussions, find commenters, and retry failed imports. The page shows recent import counts, the last successful run for each import, Apify-reported cost when available, and OpenAI token usage when reported. History starts with imports made after the Runs migration. [Apify run reporting](https://docs.apify.com/api/v2/actor-run-get)

The Compose `worker` service processes the same PostgreSQL queue used by the CLI. Radar accepts one queued or running import at a time. Each request uses the import limits saved when execution starts. After an interrupted run, check Apify before retrying. Runs start on demand.

For a non-Compose deployment, apply migrations and run `dotnet run --project src/Radar.Web -- --run-worker` with the database connection and provider credentials in the worker's environment. To enable the dashboard controls while keeping tokens in the worker, set `Radar__ApifyConfigured=true` in the web app's environment.
