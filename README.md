# HireMe! — Backend API

<p align="left">
  <img src="Assets/logo.png" alt="HireMe! app icon" width="160">
</p>

**HireMe!** is a self-hosted CV application automation platform. This repository contains the **.NET 10 Web API** backend that powers candidate **Spaces**, **CV Tracker**, a **two-tier AI CV generation pipeline** (Heavy + Workhorse models, plus fast Workhorse-only mode), **AI job listing extraction** (from URLs, screenshots, and documents), **agentic OpenCode Go tool calling**, **Playwright A4 PDF rendering**, and **IMAP-based Space Mailboxes** orchestrated with **Hangfire** and **PostgreSQL**.

---

## Core Concepts & Features

- **Spaces (Candidate Profiles):** Each Space represents a person/profile with structured career data (headline, multiple phone numbers, summary, experience, education, skills, projects, languages, certifications, and reusable AI CV style guidance).
- **Role-Based Access Control:**
  - **Global Ops (`Op`):** Full Owner-level access across all Spaces plus exclusive access to the Administration APIs (User Management, App Configuration, All Spaces, Hangfire Dashboard).
  - **Space Owner & Mods:** Owners can grant/revoke Mods and delete the Space; Mods can manage Profile Data, CV Tracker, and Mailbox, but only Owners (or Ops) can manage Mods.
- **Two-Tier AI CV Pipeline + Workhorse Direct Mode:**
  - **Heavy → Workhorse (Two-Tier):** The Heavy model ("Architect") analyzes the candidate's master profile and target job posting to produce a structured JSON blueprint (tailored bullets, visual palette, layout, density, skill groups). The Workhorse model ("Builder") renders a self-contained A4 HTML+CSS document from that blueprint.
  - **Workhorse Only (`useWorkhorseOnly: true`):** Skips the Heavy blueprint stage and generates tailored A4 HTML+CSS directly in one stage.
  - **PDF Export:** Headless Chromium via **Microsoft.Playwright** renders the generated HTML into a downloadable A4 PDF.
- **Pluggable AI Providers (Heavy & Workhorse Slots):**
  - **OpenAI-Compatible** (`/chat/completions`, `/models`) — OpenAI, OpenRouter, Ollama, LiteLLM, vLLM, etc.
  - **OpenCode Go** (`https://opencode.ai/inference/go/v1`) — Supports both **OpenAI** and **Anthropic** wire formats, `x-opencode-session` session routing, reasoning effort, and **multi-turn agentic tool calling** with space-scoped virtual tools.
  - **Antigravity `agy` CLI** — Headless local CLI integration (`agy models`, `agy --print --output-format json`) with temp-workspace multimodal image attachment support.
- **AI Profile Import & Direct AI Chat Editor:**
  - Upload **PDF, TXT, Markdown, HTML, CSV, JSON, or ZIP** archives (parsed via **PdfPig** in `ProfileFileExtractorService`) to auto-populate a Space's profile using either Heavy or Workhorse.
  - Interactive Direct AI Chat editor to inspect or modify live Space profile fields (globally toggleable via `EnableDirectAiProfileChat` in App Configuration).
- **CV Tracker Listing Scaffold / Import:**
  - `POST /Spaces/{spaceId}/CvTracker/AiExtractListing` extracts employer name, role, location, salary, recruiter contact, job description, and tailoring notes from **job URLs** (HTML + `application/ld+json` `JobPosting` metadata + headless Playwright SPA fallback with SSRF protection), **screenshots** (`PNG`/`JPG`/`WEBP`/`GIF`), **PDF/TXT/ZIP files**, or pasted text.
- **Space Mailbox (IMAP Polling via Hangfire):**
  - Each Space gets a unique forwarding alias (`<local>+<token>@<domain>`).
  - Hangfire polls a shared IMAP inbox via **MailKit** (`imap-mailbox-sync`), routes messages by `+alias` token (or `Space.ContactEmail` fallback — `User.Email` is intentionally ignored), deduplicates by `Message-Id`, and auto-links replies to matching CV applications.
- **Authentication & Security:**
  - Argon2 password hashing (`Isopoh.Cryptography.Argon2`), RSA-signed JWT tokens (`BouncyCastle.Cryptography`), AES-256-GCM secret helpers, optional Cloudflare Turnstile verification, branded HireMe! HTML password recovery emails with inline CID `Assets/logo.png`, account ban/disable enforcement (blocking login, active tokens, and password resets), and Op-gated HttpOnly cookie authentication for the embedded `/hangfire` dashboard.

---

## Tech Stack

| Layer | Technology |
| --- | --- |
| Runtime | .NET 10 (`net10.0`), ASP.NET Core Web API |
| Database & ORM | PostgreSQL + Entity Framework Core 10 (`Npgsql`) |
| Background Jobs | Hangfire + `Hangfire.PostgreSql` |
| DI & Startup | `DIAutowire` (`[Service]`, `[Autowire]`, `[Autorun]`) |
| PDF Rendering & SPA Scraping | `Microsoft.Playwright` (Headless Chromium) |
| PDF Text Extraction | `PdfPig` |
| Email (Outbound / Inbound) | `FluentEmail.Smtp` + `MailKit` (IMAP) |
| Security & Crypto | `Isopoh.Cryptography.Argon2`, `BouncyCastle.Cryptography` |
| API Documentation | `Swashbuckle.AspNetCore` (OpenAPI / Swagger UI) |

---

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/)
- PostgreSQL 15+ (can share one database or use separate databases for `DefaultConnection` and `HangfireConnection`)
- PowerShell (`pwsh`) or Playwright CLI to install headless Chromium (required for PDF rendering and JS-rendered job URL scraping)
- *(Optional)* `agy` CLI installed locally if using the **Antigravity `agy`** AI provider

---

## Configuration (`appsettings*.json`)

Secrets and infrastructure credentials live in `appsettings.Development.json` / `appsettings.Production.json` (or environment variables using `__` separators). Runtime feature flags (`EnableUserRegistration`, `EnableUserLogin`, `EnableTurnstile`, `EnablePasswordReset`, `EnableDirectAiProfileChat`), upload size limits (`MaxProfileImportFileSizeMb`, `0` = unlimited), and AI model slot settings are stored in the database and managed via the **App Configuration** UI.

```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Host=localhost;Port=5432;Database=hireme;Username=postgres;Password=YOUR_PASSWORD",
    "HangfireConnection": "Host=localhost;Port=5432;Database=hireme;Username=postgres;Password=YOUR_PASSWORD"
  },
  "EnableSwagger": true,
  "EnableHttpsRedirection": false,
  "AllowedOrigins": [
    "http://localhost:5173"
  ],
  "Frontend": {
    "ApiUrl": "",
    "DefaultLanguage": ""
  },
  "PrivateKeyPath": "private_key.pem",
  "PublicKeyPath": "public_key.pem",
  "DefaultTokenValidityInSeconds": 86400,
  "ExtendedTokenValidityInSeconds": 1209600,
  "Authority": "Hire Me API",
  "PasswordSalt": "REPLACE_WITH_RANDOM_SALT",
  "DefaultAdminUserPassword": "ChangeMe123!",
  "MaxAvatarFileSizeInKilobytes": 12288,
  "Bootstrap": {
    "EnableTurnstile": true,
    "EnableInviteOnly": true,
    "InviteOnlyCode": ""
  },
  "Turnstile": {
    "Url": "https://challenges.cloudflare.com/turnstile/v0/siteverify",
    "SiteKey": "YOUR_CLOUDFLARE_TURNSTILE_SITE_KEY",
    "SecretKey": "YOUR_CLOUDFLARE_TURNSTILE_SECRET"
  },
  "Email": {
    "Enable": true,
    "Address": "hireme@yourdomain.com",
    "SmtpServer": "smtp.yourdomain.com",
    "SmtpPort": 587,
    "Password": "YOUR_MAILBOX_PASSWORD",
    "ImapEnable": true,
    "ImapServer": "imap.yourdomain.com",
    "ImapPort": 993,
    "ImapUseSsl": true,
    "ImapUsername": "hireme@yourdomain.com",
    "ImapPollIntervalMinutes": 2,
    "ImapMaxFetchCount": 50,
    "ImapCheckCertificateRevocation": false
  },
  "PasswordReset": {
    "MaxAttempts": 5,
    "AttemptWindowInMinutes": 15
  },
  "Ai": {
    "HeavyApiKey": "YOUR_HEAVY_SLOT_API_KEY",
    "WorkhorseApiKey": "YOUR_WORKHORSE_SLOT_API_KEY"
  }
}
```

### Configuration Notes

- **AI API Keys:** Stored strictly in `Ai:HeavyApiKey` and `Ai:WorkhorseApiKey` in `appsettings*.json` / environment variables — never stored in the database or entered in the web UI.
- **Email & IMAP:** Both SMTP and IMAP credentials live strictly under `Email:*` in `appsettings*.json`. `ImapCheckCertificateRevocation` defaults to `false` to prevent macOS/Linux incomplete CRL/OCSP handshake errors while still enforcing full TLS certificate chain and hostname validation.
- **RSA Keypair:** If `private_key.pem` and `public_key.pem` do not exist on first launch, `CryptoStorageComponent` generates them automatically.
- **Default Admin Account:** Seeded on first run as an Op using `DefaultAdminUserPassword`.
- **Frontend runtime configuration (`Frontend:*`):** `Frontend:ApiUrl` (fallback: legacy `ApiUrl`, default `""`) and `Frontend:DefaultLanguage` (fallback: legacy `DefaultLanguage`, default `""`) are served to the SPA through `GET /config.js` (see below). An empty `ApiUrl` means same-origin API calls. Environment variables: `Frontend__ApiUrl`, `Frontend__DefaultLanguage`.
- **Turnstile site key (`Turnstile:SiteKey`):** Public Cloudflare Turnstile site key exposed to the frontend via the anonymous `GET /Auth/GetPublicSettings` endpoint as `turnstileSiteKey` (empty string when unset). Keep `Turnstile:SecretKey` server-side only. Environment variable: `Turnstile__SiteKey`.
- **Bootstrap-only settings (`Bootstrap:*`):** `Bootstrap:EnableTurnstile` (bool, default `true`), `Bootstrap:EnableInviteOnly` (bool, default `true`) and `Bootstrap:InviteOnlyCode` (string, default random GUID) are seeded into the `Settings` table **only when the corresponding row does not exist yet** (e.g. on first start of a fresh database). Once rows exist, the database is the source of truth and later config/env changes are ignored; manage those values in the **App Configuration** UI. Environment variables: `Bootstrap__EnableTurnstile`, `Bootstrap__EnableInviteOnly`, `Bootstrap__InviteOnlyCode`.
- **HTTPS redirection (`EnableHttpsRedirection`):** Disabled by default (`false`) so TLS can be terminated by a reverse proxy (e.g. Caddy) without redirect loops. Set to `true` only when Kestrel itself serves HTTPS or when the proxy forwards `X-Forwarded-Proto` and you want HTTP requests redirected.
- **Forwarded headers:** `X-Forwarded-For`, `X-Forwarded-Proto` and `X-Forwarded-Host` are honored from reverse proxies. The default loopback-only `KnownProxies` / `KnownIPNetworks` allow-lists are cleared so the proxy container network is trusted.
- **Email toggle (`Email:Enable`):** When `false`, no SMTP sender is registered and email-dependent features log a warning and skip sending, so the backend can start without an SMTP server (e.g. during initial Docker setup). Set to `true` and configure the `Email:*` SMTP/IMAP values to enable email.

---

## Getting Started

1. **Restore & build:**
   ```bash
   dotnet build
   ```

2. **Install Playwright Chromium (one-time setup for PDF rendering & JS job page scraping):**
   ```bash
   pwsh bin/Debug/net10.0/playwright.ps1 install chromium
   ```

3. **Run the API:**
   ```bash
   dotnet run
   ```
   - Default HTTP URL: `http://localhost:5176`
   - Swagger UI (when `EnableSwagger` is `true`): `http://localhost:5176/swagger`
   - Hangfire Dashboard (Op-authenticated): `http://localhost:5176/hangfire`

EF Core migrations apply automatically on startup via `AutoMigration` (`[Autorun]`). To create a new migration during development:
```bash
dotnet ef migrations add <MigrationName> --output-dir Data/Migrations
```

> **Startup order:** migrations and default seeding run during startup (`LaunchAutorun`), so PostgreSQL must be reachable when the backend process starts. `/healthz` is intended for liveness/readiness probes after startup (e.g. when the database becomes unavailable at runtime).

---

## Runtime Endpoints & SPA Hosting

The backend can serve the built frontend and the API from the same origin. When a built frontend `dist/` has been copied into `wwwroot/` (including `wwwroot/index.html`), Kestrel serves it anonymously:

| Endpoint | Behavior |
| --- | --- |
| `GET /config.js` | Anonymous, `Cache-Control: no-store`, `Content-Type: application/javascript; charset=utf-8`. Returns `window.__HIREME_CONFIG__ = {"apiUrl":"...","defaultLanguage":"..."};` built from `Frontend:ApiUrl`/`Frontend:DefaultLanguage` (falling back to `ApiUrl`/`DefaultLanguage`, defaulting to `""`). Always generated dynamically — a placeholder `wwwroot/config.js` shipped in the frontend dist is never served. |
| `GET /healthz` | Anonymous health probe. Returns `200` with `{"status":"healthy"}` when `IAppDbContext.Context.Database.CanConnectAsync` succeeds, otherwise `503` with `{"status":"unhealthy"}` (`Cache-Control: no-store`). |
| Static assets (`/assets/*`, `/favicon.png`, …) | Served anonymously from `wwwroot`. Missing files return `404` (never `index.html`). |
| SPA client routes (`/login`, `/dashboard/...`, …) | Anonymous `MapFallbackToFile("index.html")` fallback (only mapped when `wwwroot/index.html` exists). |
| API routes (`/Auth/*`, `/Spaces/*`, `/AdminUsers/*`, `/AdminConfig/*`, `/AdminHangfire/*`, `/App/*`, `/Avatar/*`, `/CvTracker/*`, `/Mailbox/*`, `/WeatherForecast/*`, `/api/*`) | Existing token/Op authorization behavior from `SecurityMiddleware` and endpoint attributes is unchanged. Unmatched paths under these prefixes return `404` (via `AllowAnonymous` catch-all endpoints) instead of falling through to `index.html`, even for unauthenticated callers. |
| `/swagger` | Public when `EnableSwagger` is `true`; unmatched `/swagger` paths return `404` (not the SPA) when disabled. |
| `/hangfire` | Op-gated dashboard (bearer token or the short-lived dashboard cookie issued by `/AdminHangfire/CreateSession`); unmatched `/hangfire` paths return `404` after the Op check. |

Because `wwwroot/index.html` is checked at startup, running the backend without a built frontend (no `wwwroot/`) still works: `/config.js`, `/healthz` and the API behave normally, while SPA paths return `404`. Shared API route prefixes live in `Helpers/ApiRoutePrefixes.cs` and are used by both the 404 catch-all endpoint mapping in `Program.cs` and the anonymous-path gate in `Middlewares/SecurityMiddleware.cs`.

---

## Docker & Reverse Proxy Deployment

The Docker image serves the SPA and API from a single Kestrel container behind a reverse proxy (Caddy/Traefik/nginx) that terminates TLS:

1. **Build the frontend** (`npm run build` in the frontend repo) and copy its `dist/` output into the backend `wwwroot/` before `dotnet publish` (or copy it to the published app's `wwwroot/`). Include the frontend's `config.js` stub; it is overridden at runtime by `GET /config.js`.
2. **Configure environment variables** rather than baking secrets into images (double underscore `__` maps to `:` in configuration), for example:
   ```bash
   ConnectionStrings__DefaultConnection="Host=postgres;Port=5432;Database=hireme;Username=hireme;Password=..."
   ConnectionStrings__HangfireConnection="Host=postgres;Port=5432;Database=hireme;Username=hireme;Password=..."
   Frontend__ApiUrl=""
   Frontend__DefaultLanguage="en"
   Turnstile__SiteKey="..."
   Turnstile__SecretKey="..."
   Bootstrap__EnableTurnstile=true
   Bootstrap__EnableInviteOnly=true
   Bootstrap__InviteOnlyCode="..."
   EnableHttpsRedirection=false
   ```
3. **Health check:** point the container health check at `GET /healthz` (the backend listens on the ASP.NET Core URLs configured via `ASPNETCORE_URLS`, default Kestrel port 8080 in the official .NET images). Ensure PostgreSQL is healthy before the container starts because startup migrations fail fast if the database is unreachable.
4. **Reverse proxy:** forward `X-Forwarded-For`, `X-Forwarded-Proto` and `X-Forwarded-Host` (Caddy's `reverse_proxy` does this by default). Leave `EnableHttpsRedirection=false` when Caddy terminates TLS and redirects HTTP→HTTPS itself; set it to `true` only if Kestrel/the proxy should handle HTTPS redirects and `X-Forwarded-Proto`/`ASPNETCORE_HTTPS_PORT` is configured.
5. **Single origin:** with `Frontend__ApiUrl=""`, the SPA calls `/Auth/*`, `/Spaces/*`, etc. on the same origin; CORS (`AllowedOrigins`) is only relevant for separate-origin development setups.

> **Local development secrets:** `appsettings.Development.json` in a developer working tree can contain real local credentials. It is not required inside images; prefer environment variables or mounted production configuration and exclude development settings from Docker build contexts.

---

## OpenCode Go Multi-Turn Virtual Tools

When an AI slot uses the **OpenCode Go** provider (OpenAI or Anthropic wire format), HireMe enables a bounded multi-turn agentic loop (sharing `x-opencode-session` across turns) with 10 space-scoped virtual tools defined in `Services/Ai/HireMeVirtualToolSet.cs`:

| Tool | Purpose |
| --- | --- |
| `list_attached_documents` | Lists uploaded PDF/TXT/ZIP entries with page counts and character lengths. |
| `read_attached_document` | Reads specific attached files with PDF page-range (`pageStart`/`pageEnd`) or character offset pagination. |
| `search_attached_documents` | Case-insensitive search across all attached documents returning contextual excerpts. |
| `fetch_job_url` | Scrapes public job/company URLs (JSON-LD + Playwright fallback, SSRF-protected). |
| `get_space_profile` | Reads the authorized Space's saved master profile & style guidance. |
| `list_space_applications` | Lists tracked CV applications in the current Space. |
| `get_application_details` | Reads full job description, notes, salary, and contact info for one application. |
| `list_space_emails` | Reads recent incoming recruiter/employer emails in the current Space Mailbox. |
| `validate_json_output` | Validates candidate JSON syntax before final emission. |
| `validate_cv_html` | Checks draft A4 CV HTML+CSS for `@page` rules, embedded styles, and structural quality. |

---

## API Overview

Runtime endpoints outside the controller routes: `GET /config.js` (frontend runtime config) and `GET /healthz` (database health probe) — both anonymous, see [Runtime Endpoints & SPA Hosting](#runtime-endpoints--spa-hosting).

| Controller | Route Prefix | Key Endpoints |
| --- | --- | --- |
| `AuthController` | `/Auth` | `GetPublicSettings`, `Login`, `Register`, `WhoAmI`, `RequestPasswordReset`, `ResetPassword`, `ChangePassword`, `UpdateProfile` |
| `AvatarController` | `/Avatar` | Upload, retrieve, and delete user avatars |
| `SpacesController` | `/Spaces` | `MySpaces`, `AllSpaces`, `Create`, `Get`, `UpdateData`, `Delete`, `AiAssistProfile`, `AiAssistProfileFromFiles`, `AiChatEditProfile`, `Access` (list/add/remove mods) |
| `CvTrackerController` | `/Spaces/{spaceId}/CvTracker` | Application CRUD, `PATCH Status`, `POST AiExtractListing` (URL/screenshots/files), `POST GenerateCv` (Heavy→Workhorse or Workhorse-only), `Cvs` list/detail/PDF download/delete |
| `MailboxController` | `/Spaces/{spaceId}/Mailbox` | List emails, read detail, mark read/unread, link to application, delete, trigger manual IMAP sync |
| `AdminUsersController` | `/AdminUsers` *(Op only)* | List users, create user, toggle Op, ban/unban, enable/disable, force password change, delete user |
| `AdminConfigController` | `/AdminConfig` *(Op only)* | Get/update auth & feature flags (`EnableDirectAiProfileChat`, `MaxProfileImportFileSizeMb`, etc.), get/update Heavy & Workhorse AI slots, `ListModels`, `TestAiSlot` |
| `AdminHangfireController` | `/AdminHangfire` *(Op only)* | Issues short-lived Op-verified HttpOnly session cookie for the `/hangfire` dashboard iframe |

---

## Project Structure

```text
HireMe/
├── Assets/                  # Embedded brand assets (logo.png for HTML emails)
├── Attributes/              # Custom auth/security attributes ([AllowAnonymous], [RequireOp], etc.)
├── Controllers/             # ASP.NET Core API controllers
├── Data/
│   ├── Context/             # AppDbContext, IAppDbContext, AutoMigration
│   ├── Dtos/                # Shared DTOs
│   ├── Entities/            # EF Core entities (User, Op, Space, SpaceMember, CvApplication, GeneratedCv, SpaceEmail, Setting, ...)
│   └── Migrations/          # EF Core PostgreSQL migrations
├── Helpers/                 # Shared helpers (ApiRoutePrefixes, PEM/Try helpers)
├── Middlewares/             # SecurityMiddleware (JWT auth, Op checks, Hangfire cookie gate)
├── Services/
│   ├── Ai/                  # AiProviderService, AiModels, AiTools, HireMeVirtualToolSet
│   ├── AvatarManager/       # User avatar storage & retrieval
│   ├── Cloudflare/          # Cloudflare Turnstile verification
│   ├── Configurator/        # DB-backed app settings & DefinedSettings enum
│   ├── Crypto/              # RSA JWT signing & AES-256-GCM encryption helpers
│   ├── CvGeneration/        # Two-tier & Workhorse-only CV pipeline, Playwright PDF renderer, JobPageScraperService, ProfileFileExtractorService
│   ├── CvTracker/           # CV application CRUD & filtering
│   ├── Email/               # FluentEmail SMTP sender & branded HTML templates
│   ├── Hasher/              # Argon2 password hashing
│   ├── Mailbox/             # MailKit IMAP polling (Hangfire recurring job) & Space email routing
│   ├── RequestData/         # Per-request authenticated user & Op context
│   ├── Spaces/              # Space CRUD, profile normalization, Owner/Mod access rules
│   ├── TokenManager/        # JWT token generation & validation
│   └── UserManager/         # User auth, ban/disable enforcement, password reset
├── Program.cs               # Service registration, middleware pipeline, Hangfire & Autorun startup
├── wwwroot/                 # Optional built SPA assets (served on same origin; empty in backend-only dev runs)
└── appsettings*.json        # Environment configuration
```

---

## License

HireMe Backend is licensed under the GNU Affero General Public License v3.0 only (`AGPL-3.0-only`). See [LICENSE](LICENSE) for the full license, [LICENSING.md](LICENSING.md) for the license-change policy and commit history, and [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) for third-party components.
