# Claimline

Demo web app for taxi credit hire claims. It takes one claim from first call to payment pack in a five-minute walkthrough. All data is fictional.

The full specification is in [spec.md](spec.md).

## Stack note

This demo was deliberately built on the same stack as the interview team — .NET 10, a Blazor Web App with interactive server rendering, Radzen Blazor, EF Core and PostgreSQL — so the architecture and trade-offs can be discussed in the environment the role uses. The stack is made up of public frameworks and libraries only. Claimline is a standalone demonstration, not the organisation's product: the product, rules, names, vehicles and data are fictional and were created for this demo.

## Stack

- .NET 10, C#, Blazor Web App with interactive server rendering
- Radzen Blazor components (material3 theme, light and dark appearance)
- EF Core with PostgreSQL (Npgsql), code-first migrations
- xUnit tests for `Claimline.Core`
- Docker and Render configuration

## Solution layout

| Project | Contents |
| --- | --- |
| `src/Claimline.Web` | Pages, layout, Radzen setup, sign-in |
| `src/Claimline.Core` | Entities, business rules, calculator, extractor, interfaces (no EF or UI references) |
| `src/Claimline.Data` | DbContext, migrations, services, seed |
| `tests/Claimline.Tests` | Unit tests for Core rules and the demo extractor |

## Architecture

Claimline is a **layered monolith** with dependencies pointing inward: `Claimline.Web` → `Claimline.Data` → `Claimline.Core`. Core references neither EF Core nor ASP.NET Core, so the business rules can be tested without a database or web host.

### Web layer — `src/Claimline.Web`

- **Blazor Web App with Interactive Server rendering.** Components run on the server and talk to the browser over a SignalR circuit; there is no separate JavaScript SPA or page API. [App.razor](src/Claimline.Web/Components/App.razor) sets `@rendermode="InteractiveServer"` on `Routes` and `HeadOutlet`.
- **Razor pages call services through dependency injection.** Shared components and layout live in `Components/Shared` and `Components/Layout`; [Routes.razor](src/Claimline.Web/Components/Routes.razor) uses `AuthorizeRouteView`, and [\_Imports.razor](src/Claimline.Web/Components/_Imports.razor) applies `[Authorize]` to pages.
- **Server-side data grid.** [Claims.razor](src/Claimline.Web/Components/Pages/Claims.razor) maps the Radzen grid's `LoadData` callback to a request DTO; filtering, sorting and paging execute in PostgreSQL rather than in the browser.
- **Composition root and HTTP endpoints.** [Program.cs](src/Claimline.Web/Program.cs) registers services, configures cookie authentication, the sign-in gate, antiforgery, HTTPS/HSTS and `/health`, `/login` and the authorised report CSV export endpoints. The login page is a small server-rendered HTML form so the auth cookie can be set on a normal form post.

### Application and data layer — `src/Claimline.Data`

- **Read/write separation (CQRS-lite).** [ClaimService.cs](src/Claimline.Data/ClaimService.cs) handles writes (one method per use case: validate against Core, mutate, append a `ClaimEvent`, save once). [ClaimQueryService.cs](src/Claimline.Data/ClaimQueryService.cs) handles reads with `AsNoTracking()` and projected DTOs; [ReportQueryService.cs](src/Claimline.Data/ReportQueryService.cs) serves the five reports.
- **`IDbContextFactory`, not a scoped `DbContext`.** Every operation creates a short-lived `ClaimlineDbContext`. Blazor Server circuits are long-lived and handle concurrent events, so a circuit-scoped context would not be thread-safe.
- **Result pattern.** Services return `OperationResult` / `OperationResult<T>` with a plain-English error for expected refusals; the UI displays that message verbatim. Exceptions are reserved for unexpected failures.
- **Startup initialisation.** [DbInitializer.cs](src/Claimline.Data/DbInitializer.cs) applies migrations and seeds only when the claims table is empty, retrying with back-off for a cold database.

### Domain layer — `src/Claimline.Core`

- **Pure rules, no framework coupling.** [Rules.cs](src/Claimline.Core/Rules.cs) contains the claim workflow state machine (`ClaimWorkflow`), allocation and overlap checks (`AllocationRules`), and hire days, charge and warning levels (`HireCalculator` / `ClaimRules`). [Extraction.cs](src/Claimline.Core/Extraction.cs) holds draft validation and the deterministic `DemoClaimExtractor` behind `IClaimExtractor`. [Reports.cs](src/Claimline.Core/Reports.cs) holds the report calculations.
- **Injected time.** `TimeProvider` is registered once and injected wherever "today" matters, so rules and reports are tested on fixed dates.
- **Persistence model.** Entities are simple EF Core data carriers; [ClaimlineDbContext.cs](src/Claimline.Data/ClaimlineDbContext.cs) configures enum-as-string conversions, `decimal(18,2)` money, unique indexes (claim reference, vehicle registration, one hire per claim) and delete behaviour. Seeded dates are relative to today.

### Cross-cutting

- **Security:** shared demo password with fail-closed behaviour, constant-time comparison, HttpOnly SameSite=Lax cookie with sliding expiry, antiforgery on sign-in, defence-in-depth page authorisation, local-only return URLs, HTTPS redirection and HSTS outside development.
- **Configuration:** connection string and password come from environment variables or user-secrets; no secrets are committed.
- **Formatting:** en-GB culture throughout (dd/MM/yyyy dates and pounds).

### Where to look first

| Concern | File |
| --- | --- |
| DI, auth, middleware, endpoints | `src/Claimline.Web/Program.cs` |
| Render mode, routing, layout | `src/Claimline.Web/Components/App.razor`, `Routes.razor`, `Layout/MainLayout.razor` |
| Razor page calling services | `src/Claimline.Web/Components/Pages/Claims.razor`, `ClaimDetail.razor` |
| Read/write services, context factory | `src/Claimline.Data/ClaimService.cs`, `ClaimQueryService.cs` |
| Pure business rules | `src/Claimline.Core/Rules.cs` |
| Rule tests | `tests/Claimline.Tests/RulesTests.cs` |

## Local setup

### 1. Database

The app requires a PostgreSQL connection string in `ConnectionStrings:Default` (or the `ConnectionStrings__Default` environment variable). For local development, start the Docker PostgreSQL database:

```bash
cp .env.example .env          # edit POSTGRES_PASSWORD (never commit .env)
docker compose up -d db
```

Then store the matching connection string in user-secrets (nothing is committed):

```bash
dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;Port=15433;Database=Claimline;Username=claimline;Password=choose-a-local-password" --project src/Claimline.Web
```

Migrations and the demo seed run automatically at startup. The seed runs only when the `Claims` table is empty. Startup retries the database connection with back-off so a slow-starting database does not crash the app.

### 2. Demo password

Sign-in uses one shared password from `Demo__Password`. Locally, store it in user-secrets (nothing is committed):

```bash
dotnet user-secrets set "Demo:Password" "choose-a-local-demo-password" --project src/Claimline.Web
```

Or set the `Demo__Password` environment variable. If it is missing or empty, all sign-ins are refused (fail closed).

### 3. Run

```bash
dotnet tool restore
dotnet build
dotnet test
dotnet run --project src/Claimline.Web
```

Open the URL shown in the console, sign in with the demo password, and the seeded claims load.

Migrations:

```bash
dotnet ef migrations add <Name> --project src/Claimline.Data --startup-project src/Claimline.Web
```

## Five-minute walkthrough

1. **Sign in** with the demo password.
2. **Dashboard** shows open claims, vehicles on hire, accrued charges, two overdue tasks and the hire period alerts (CL-0013 over 28 days, CL-0014 over 14 days).
3. **Claims** — search for "Gina", filter by status/liability, sort columns and page through the server-side grid. Click a row (or its Open button) to open a claim.
4. **CL-0007** (Liability review, liability accepted, no hire): on **Hire**, allocate a vehicle; try a vehicle from another authority first to see the rule's refusal reason. Move to **On hire** from Summary, end the hire on **Hire** (confirm dialog), then open the **Payment pack** and mark it issued to move the claim to **Invoiced**.
5. **New claim** — paste a call note, for example:

   ```
   Driver: Jamie Sample
   Phone: 07000 000123
   Authority: Westmere
   Badge: WM-9001
   Accident date: 14/12/2026
   Location: Example Road, Westmere
   Insurer: Fictional Insurance Ltd
   ```

   Use **Extract with Demo extraction** (offline, deterministic stub), check each step, and save. The claim starts as New with a "Chase liability" task due in 3 days.
6. **Tasks** tab: add a task, complete one (with confirmation). Every change writes a history event shown on the **History** timeline.
7. **Fleet** shows availability, utilisation, plate expiry warnings and seeded MOT/tax status labelled "not a live look-up". **Fleet calendar** shows hires in month, week and list views.
8. Use the appearance toggle in the header for light/dark mode, and **Sign out** to end the session.

## Reports

The **Reports** hub at `/reports` provides five read-only reports, each with an as-of date, print support, CSV export (`/reports/<report>/export`, signed in only) and drill-through links:

- **Hire exceptions and ageing** (`/reports/hire-exceptions`) — open hires with R10 warning/alert, repair dates past due, accrued charges and overdue tasks, sorted by severity.
- **Accrued charges and exposure** (`/reports/exposure`) — live R8 accrued charges for open claims, open-hire daily run-rate, closed claims charges, and breakdowns by status, licensing authority and insurer.
- **Claims pipeline and ageing** (`/reports/pipeline`) — claims by status and liability, plus open-claim ageing bands; status and liability rows open the claims list filtered.
- **Fleet utilisation and compliance** (`/reports/fleet`) — availability today, utilisation today and over the last 30 days, plate expiry status, and seeded MOT/tax checks.
- **Insurer scorecard** (`/reports/insurers`) — volume, open/closed, liability outcomes, acceptance rate, average hire days, charges, exceptions, exception rate and awaiting payment pack per insurer.

Report definitions live in `spec.md` section 12. Report rules are in `Claimline.Core` (`ReportRules`) with unit tests; queries are in `Claimline.Data` (`ReportQueryService`).

## Seeded data

- 30 claims across every status (New, Liability review, On hire, Hire ended, Invoiced, Rejected)
- 12 vehicles across 3 invented licensing authorities (Northbrook, Eastgate, Westmere)
- One expired plate (NB24 DDD) and one expiring within 30 days (EG32 FFF)
- Exactly two overdue tasks (CL-0005 and CL-0006)
- Open hires over 14 days (CL-0014) and over 28 days (CL-0013), plus shorter open hires
- A Liability review claim with liability accepted and no hire (CL-0007, ready to allocate), an On hire claim ready to end, and a Hire ended claim ready for the payment pack

All names, phone numbers, registrations and insurers are invented.

## Tests

`tests/Claimline.Tests` covers R1–R8 and R10, including the boundaries: same-day hire is 1 day, adjacent hires do not overlap, a plate expiring on the start date is still valid, and 14 vs 15 / 28 vs 29 days. It also covers the deterministic demo extractor, draft validation, and the report rules (ageing bands, plate expiry bands, hire exception severity, overlap days, utilisation, acceptance rate and average hire days).

```bash
dotnet test
```

## Hosting on Render

- `Dockerfile` is a multi-stage build using the .NET 10 SDK and ASP.NET images.
- `render.yaml` defines the single `claimline-web` Docker web service; the database lives externally on Neon (PostgreSQL free plan: 1 GB storage, 100 CU-hours/month, scales to zero after 5 minutes idle).
- Create a Neon project in a region close to `frankfurt` (for example `aws-eu-central-1`) and convert its URI to Npgsql keyword format, for example `Host=ep-xxx.eu-central-1.aws.neon.tech;Port=5432;Database=claimline;Username=claimline;Password=...;SSL Mode=Require`. Set that as `ConnectionStrings__Default` on the Render service. Npgsql does not accept the `postgresql://` URI directly.
- Environment variables `ConnectionStrings__Default` and `Demo__Password` are marked `sync: false` and must be set in the Render dashboard. Never commit them.
- `/health` is open (returns `ok`) for the Render health check. Migrations and seeding run at startup. Startup retries handle a Neon cold start.

## Notes on implementation choices

- **Radzen version:** `Radzen.Blazor` 8.0.3 is used because it is the last free version that ships the material3 theme assets (material3 became a paid theme in later versions). Radzen 8.0.3 does not list `material3` among its embedded theme names, so `/css/*` and `/fonts/*` requests are redirected to the packaged `_content/Radzen.Blazor/...` assets in `Program.cs`.
- **Sign-in page:** served as a small static HTML form from `/login` (styled with the Radzen material3 theme) so the cookie can be set on a normal HTTP form post; all other screens use Radzen components.
- **Business rules:** all rules live in `Claimline.Core` (`ClaimWorkflow`, `AllocationRules`, `HireCalculator`, `ClaimRules`, `ClaimDraftValidator`, `DemoClaimExtractor`) and return plain-English refusal reasons.
- **Today:** `TimeProvider` is injected throughout; tests pass fixed dates and do not need an extra package.
