# LinkedIn Radar

The first web preview shows a day's worth of synthetic discussions, people, and one writing idea. It uses no API calls or database.

## Run the preview

Use the .NET 10 SDK and an ASP.NET Core development certificate. The app expects `AUTH__LOGIN` and `AUTH__PASSWORD` in its process environment. Use a long, random password. The existing Apify key is only needed when running the provider probe.

```sh
dotnet dev-certs https
dotnet run --project src/Radar.Web -- --urls https://localhost:7043
```

Open `https://localhost:7043` and sign in. If your browser does not trust the development certificate, use `dotnet dev-certs https --trust` where supported. A restart invalidates the login cookie.

## Discovery provider

HarvestAPI via Apify is the selected provider for the first live digest. Start with the three Boolean topic queries tested in the [provider probe](tools/Radar.ProviderProbe/README.md#coverage-and-engagement-follow-up). Use the one-week search window for retrieval and prefer posts from the past 48 hours when composing Today.

Finish the web skeleton with PostgreSQL, the initial migration, and Docker Compose. Then add persistent review actions. Once storage and display permissions are confirmed, connect an on-demand post import with a spending cap and verify that re-running it preserves saved and dismissed items. Add scheduled imports after the manual run works. Review comment relevance and delayed watchlist behavior, and measure direct people search separately before adding those paths to the digest.
