# StoryTime — AI Life Archive

Self-hosted personal history platform built around a **Life Graph**.

> An AI that spends decades getting to know you.

## Stack

| Layer | Choice |
|-------|--------|
| API | ASP.NET Core (.NET 10) |
| UI | Blazor Server PWA-style app |
| Data | PostgreSQL + Redis |
| AI | Provider abstraction (Deterministic / Ollama / OpenAI-compatible) |
| Speech | Whisper-compatible STT + pluggable TTS |
| Media | Immich (primary) + local demo provider |

## Features

- Life Graph domains: people, relationships, events, places, organizations, beliefs (versioned), goals, memories, conversations, media
- Curiosity Engine: extract → resolve → contradictions → coverage → gaps → interview planning
- Photo-driven interviews
- Timeline + semantic search
- Narrative outputs: autobiography, memoir, family history, children's stories, documentary script, travel journal
- Provenance/evidence on generated and extracted statements
- Export of a whole account: every record as JSON, plus stored photos and imported recordings
- Privacy-first: no ads, no training on personal memories, JWT auth, rate limits, security headers

## Quick start (Docker Desktop)

```bash
docker compose up --build
```

- Web UI: http://localhost:8080
- API: http://localhost:5080
- OpenAPI: http://localhost:5080/openapi/v1.json
- Health: http://localhost:5080/health

Default Postgres password is set via `POSTGRES_PASSWORD` (see `docker-compose.yml`). The defaults in `docker-compose.override.yml` are public and only for your own machine. For anything else, start from `docker-compose.prod.yml` with your own `POSTGRES_PASSWORD`, `JWT_SIGNING_KEY` and `ADMIN_PASSWORD`.

Before redeploying a site that already holds photos, read [docs/DEPLOY.md](docs/DEPLOY.md).

### White-label / your domain

Set `SITE_DOMAIN` (and optionally `SITE_NAME`) in `.env`. If the name is empty, the UI is called the domain instead of StoryTime:

```bash
SITE_DOMAIN=storiesbycampfire.com
# SITE_NAME=Stories by Campfire   # optional friendlier label
```

Admins can also change **Site domain**, **Site name**, and **Tagline** under `/admin` without a restart. CORS origins for `https://` and `http://` of that host (plus `www`) are added from `SITE_DOMAIN` at API startup.

### Email

Account confirmation and family invites are sent over SMTP. Set these in `.env`:

```bash
EMAIL_SMTP_HOST=smtp.example.com
EMAIL_SMTP_PORT=587
EMAIL_USE_SSL=true
EMAIL_USERNAME=
EMAIL_PASSWORD=
EMAIL_FROM_ADDRESS=noreply@storiesbycampfire.com
EMAIL_FROM_NAME=Stories by Campfire
EMAIL_PUBLIC_WEB_URL=http://localhost:8080   # must be the public web origin, not http://web:8080
```

Leave `EMAIL_SMTP_HOST` empty to send nothing (local default); in Development the message, including its links, is written to the log instead. To inspect mail locally, run [Mailpit](https://mailpit.axllent.org) (`localhost:1025`, UI `:8025`). From a Compose API container use `EMAIL_SMTP_HOST=host.docker.internal`. Links in emails use `EMAIL_PUBLIC_WEB_URL`.

## Local development

```bash
docker compose up postgres redis -d
dotnet run --project src/StoryTime.Api
dotnet run --project src/StoryTime.Web
```

Configure `src/StoryTime.Api/appsettings.Development.json` and set Web `ApiBaseUrl`.

### Charging for AI on a hosted site

By default nothing is limited, which is what you want when you host with your own AI. To give each account a 7-day AI trial and then require a subscription, turn on **Require a subscription for AI** under `/admin`, or set `AI_REQUIRE_SUBSCRIPTION=true` before the first start. Accounts stay free: only Aria interviews and the other AI features turn off. There is no online payment yet, so an admin marks each paying account as an AI subscriber in the user list.

### Optional AI / Immich

```json
"Ai": { "Provider": "Ollama", "BaseUrl": "http://localhost:11434", "ChatModel": "llama3.2" }
"Immich": { "Enabled": true, "BaseUrl": "http://localhost:2283", "ApiKey": "..." }
```

## Tests

```bash
dotnet test StoryTime.slnx
```

Includes domain unit tests, application/integration tests, API tests, Web PWA installability tests, and end-to-end Life Archive journey tests. Playwright UI/PWA browser tests (`tests/StoryTime.Playwright.Tests`) need the running Docker stack and are not part of the automated checks.

## Architecture

```
Audio/Transcript → Extracted Facts → Life Graph → Narratives
                         ↓
                  Curiosity Engine
            (coverage, gaps, interview plan)
```

See `AI_Life_Archive_Engineering_Charter.md` for product principles.

## Contributing and security

Pull requests are welcome. Every change follows [DEVELOPMENT_WORKFLOW.md](DEVELOPMENT_WORKFLOW.md) and must pass the automated checks. By submitting a contribution, you confirm that you have the right to submit it, and you give the project owner (KTVonATV) permission to use, change, license and sell it as part of this project, including in the paid hosted service. Please report security problems privately, as described in [SECURITY.md](SECURITY.md).

Issue numbers in code comments (such as `#181`) refer to the project's earlier private tracker.

## License

Stories by Campfire / StoryTime is source-available under the [PolyForm Noncommercial License 1.0.0](LICENSE). In short:

- You may use, change, share and self-host it for any noncommercial purpose, with your own AI provider.
- You may not sell it or charge for a service built on it. If you host it for other people, it must be free.
- The project owner runs the paid hosted service at [storiesbycampfire.com](https://storiesbycampfire.com). Charging there helps cover the cost of the AI assistant.

This summary is not the license; the [LICENSE](LICENSE) file is what applies.

Versions up to and including commit `885310e` were released under the GNU Affero General Public License v3.0, and those versions stay available under it.
