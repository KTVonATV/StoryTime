# Architecture Decision Record — StoryTime / AI Life Archive

## Decision

Use ASP.NET Core (.NET 10), PostgreSQL, Redis, and Blazor Server for a self-hosted Life Graph platform.

## Context

The engineering charter asks for an independently designed lifelong knowledge system inspired by Lorevox/Storyworth/Remento/Immich prior art, without copying protected implementation details. Suggested stack: ASP.NET Core, PostgreSQL, Redis, Blazor PWA, pluggable AI/speech, Immich-first media.

## Consequences

- Strong typing and domain modeling for the Life Graph
- Provider abstractions allow Deterministic/Ollama/OpenAI and Immich/local media swaps
- Blazor Server delivers a rich interview UX without a separate SPA toolchain
- Docker Compose packages API + Web + Postgres + Redis for self-hosted first deployment
- Comprehensive automated tests cover domain, application, API, and E2E charter journeys

## Accounts, admin, and auth

- **Identity roles:** `Admin` is bootstrapped on API startup. If no admin exists, one is created from `Admin:Email` / `Admin:Password` / `Admin:DisplayName` (required outside Testing). Existing admin passwords are never overwritten on restart. Later admins are promoted via `POST /api/admin/users/{id}/roles` (`AdminOnly` policy). JWTs include role claims (`ClaimTypes.Role`).
- **System settings:** `SystemSetting` stores non-secret toggles (`Registration.Open`, `Auth.Require2fa`, `Auth.Google.Enabled`, `Sharing.AiSuggestEnabled`, `Ai.DefaultProvider`, `Site.Domain`, `Site.Name`, `Site.Tagline`) via `GET/PUT /api/admin/settings`. Secrets stay in env/config. Public branding is exposed on `GET /api/auth/features` so the landing page can render unauthenticated. When `Site.Name` is empty, the product name is the configured domain (for example `storiesbycampfire.com` instead of StoryTime). Env: `SITE_DOMAIN` / `SITE_NAME` / `SITE_TAGLINE` (`Site:*`). JWT issuer/audience stay `StoryTime`.
- **User settings:** `UserSettings` (1:1 with user) plus display name via `GET/PUT /api/me/settings`; UI at `/settings`.
- **Auth providers:** local password and optional Google OAuth (`Authentication:Google:ClientId/ClientSecret`). Testing/Development exposes `POST /api/auth/external/google/stub`. First Google login creates Identity user + personal archive.
- **Account deletion:** `POST /api/me/account/deletion` (password, or typed email for Google-only accounts) stamps `ApplicationUser.DeletionRequestedAt`. `AccountDeletionGateMiddleware` then refuses everything but `/api/me/account`, and family lists and feeds hide the person. `DELETE` on the same route restores the account within 30 days. `AccountPurgeWorker` runs hourly and removes due accounts: every `IArchiveScoped` row of their archives, shares, memberships, stored media files, and the Identity user. Families with other active members pass to one of them. The last admin cannot delete their account. Copies in database or volume backups are outside the app and expire with those backups.
- **2FA:** TOTP via Identity authenticator keys. When `Auth:Require2fa` (or system setting) is true, login/Google return limited JWTs (`auth_limited`) until enroll/verify. `TwoFactorGateMiddleware` restricts limited tokens to settings/2FA endpoints. Recovery codes generated at enrollment.
- **Email:** SMTP via MailKit (`Email:SmtpHost` / `Email:SmtpPort` / `Email:UseSsl` / `Email:Username` / `Email:Password` / `Email:FromAddress` / `Email:FromName`). Confirmation and family-invite messages include links against `Email:PublicWebUrl` (the browser origin, never `http://web:8080`). Empty `SmtpHost` logs the message and does not send. Development/Testing still return the confirmation token so automated tests can confirm without a mailbox. Staging/Production do not return the token.

## Personal and family archives

- **`Archive.Kind`:** `Personal` | `Family`. Exactly one personal archive per account (created on register/login; second personal create is rejected). Family archives are separate tenants created via `POST /api/families`.
- **`FamilyMembership`:** Owner / Contributor / Viewer; Invited / Active. Invite by email; pending invites auto-accept on login when email matches, or via `POST /api/families/invites/accept`.
- **Access:** `ArchiveAccessService` allows personal owner access and active family membership (role-ranked). Archive list = owned ∪ family memberships.
- **`StoryShare`:** Stories live in the personal archive first. Shares project Memory / Conversation / Narrative / ExtractedFact into a family feed (`POST /api/archives/{personalId}/shares`, `GET /api/families/{id}/feed`) with title/excerpt snapshots — Life Graphs are not merged.
- **AI share suggestions:** After interview process, `StoryShareService.SuggestSharesAsync` intersects mentioned/`Person.LinkedUserId` users with the author’s active family co-memberships and returns `ShareSuggestionDto` on the curiosity result. UI prompts on Interview and share actions on Memories.
- **UI:** `/admin` (admins), `/settings` (profile, security, archives, export link), `/families`, `/families/{id}`; Stories = Memories + Families; Life Graph and Library are hubs (entity/media leaves reachable from hubs, not the rail); Admin in rail foot when `IsAdmin`.

## Demo seed accounts (Development)

When `Seed:Demo=true` (the default for local Docker), startup seeds the accounts below. These passwords are for your own machine only: outside Development the demo accounts use `Seed:DemoPassword`, or a random password when it is empty, and Production refuses the admin password shown here.

| Email | Password | Role |
|-------|----------|------|
| `admin@storytime.local` | `Admin!Passw0rd` | Admin |
| `jordan@storytime.local` | `StoryTime!Demo1` | Subject with Life Graph + Lee Family owner |
| `elena@storytime.local` | `StoryTime!Demo1` | Family contributor (linked person) |
| `viewer@storytime.local` | `StoryTime!Demo1` | Family viewer |

Jordan's personal archive includes people, places, events, memories, beliefs, goals, a memoir narrative, and a StoryShare into **Lee Family**.
