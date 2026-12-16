Claimline: build specification

1. Goal

A demo web app for taxi credit hire claims. It takes one claim from first call to payment pack in a five-minute walkthrough. The product is fictional and uses made-up data only.

2. Stack
.NET 10, C#, Blazor Web App with interactive server rendering
Radzen Blazor components only for UI (no other component or CSS library)
EF Core with PostgreSQL (Npgsql), code-first migrations
xUnit for tests
Docker; hosted on Render
3. Solution layout
Project	Contents
src/Claimline.Web	Pages, layout, Radzen setup, sign-in
src/Claimline.Core	Entities, rules, charge calculator, interfaces. No EF or UI references
src/Claimline.Data	DbContext, migrations, services, seed
tests/Claimline.Tests	Unit tests for Core

Create the web project with `dotnet new blazor --interactivity Server --all-interactive -o src/Claimline.Web`, plus solution, class library and xUnit projects using the layout above. Add Radzen.Blazor. Remove the template sample pages (Counter, Weather) and Bootstrap assets; only Radzen material3 assets and a minimal app.css remain. Use IDbContextFactory, never a circuit-scoped DbContext.

`IClaimExtractor` and its default deterministic stub live in Core. Services live in Data. Business rules and the charge calculator live in Core and return plain-English refusal reasons.

4. Data model
Entity	Key fields
Claim	Id, Reference (unique, format CL-0001), status, liability (Pending, Accepted, Rejected), DriverId, accident date (DateOnly) and location, third-party insurer, repair status (NotReported, Booked, InRepair, Complete), expected repair date (DateOnly?)
Driver	Id, Name, phone, licensing authority (shared enum: Northbrook, Eastgate, Westmere), badge number
Vehicle	Id, Registration (unique), class (Saloon, MPV, Wheelchair accessible), licensing authority (same enum), plate expiry (DateOnly), daily rate, MOT status (Valid, Expired), tax status (Valid, Expired)
Hire	Id, ClaimId, VehicleId, start date (DateOnly), end date (DateOnly?), daily rate at allocation
ClaimEvent	Id, ClaimId, timestamp (DateTimeOffset), user, description
ClaimTask	Id, ClaimId, title, due date (DateOnly), completed date (DateOnly?)

A claim has exactly one driver and at most one hire. ClaimEvent.User is the fixed text "Demo user" (sign-in is a single shared password, so there is no user identity). Seeded MOT and tax status are marked as not a live lookup.

Use decimal for money (precision 18,2) and DateOnly for dates. Put a TimeProvider behind "today" so tests can fix the date: inject .NET's built-in TimeProvider (TimeProvider.System) as a singleton; tests supply their own fake without an extra package.

5. Business rules

These are demo assumptions, not legal or industry rules.

R1 Status moves New → Liability review → On hire → Hire ended → Invoiced. No step can be skipped or reversed. The triggers are:
  - New → Liability review: "Start liability review".
  - Liability review → On hire: only when liability is Accepted and the claim has an allocated open hire.
  - On hire → Hire ended: only when the hire has an end date. Ending a hire performs this transition.
  - Hire ended → Invoiced: only by marking the payment pack issued.
  No other transitions are allowed.
R2 A claim in Liability review can instead move to Rejected, which is final. This is allowed whether or not liability was recorded.
R3 A hire can be allocated only when the claim is in Liability review and liability is Accepted. The claim cannot be moved to On hire unless liability is Accepted.
R4 The replacement vehicle must be licensed by the same authority as the driver.
R5 A vehicle whose plate expiry date is before the hire start date cannot be allocated. A plate expiring on the start date is still valid.
R6 A vehicle cannot have two overlapping hires, counting both start and end dates. An open hire overlaps any hire that starts on or after its start date and any ending hire that has not ended before its start date. Adjacent hires (one ends the day before the next starts) do not overlap. A claim cannot have more than one hire.
R7 Hire days count both the start and end date. An open hire counts up to today (max(0, today − start + 1)).
R8 Charge = hire days × daily rate saved at allocation. For an open hire this is the accrued charge up to today.
R9 Every status change, allocation, hire end, task creation, task completion and payment pack issuance writes a ClaimEvent.
R10 A hire over 14 days shows a warning; over 28 days shows an alert. Days 15–28 show a warning; day 29 and beyond show an alert (the alert replaces the warning). For an open hire, days are counted up to today per R7.

Rules live in Claimline.Core. A refused action returns a plain-English reason that the UI displays.

6. Features and acceptance criteria
Must
F1 Claims list. RadzenDataGrid with server-side paging, sorting, filtering and search. A row click (also keyboard-activatable) opens the claim. Search covers reference, driver name, third-party insurer and accident location. Filters cover status and liability.
F2 New claim. RadzenSteps wizard: call note, driver, accident, review. IClaimExtractor fills a draft from the pasted note; the user checks it before saving. The default implementation is an offline, deterministic stub labelled "Demo extraction". Required fields: driver name, phone, licensing authority (from the enum list) and badge number; accident date (not in the future), location and third-party insurer. Invalid fields block the next step and show inline errors. Saving creates a claim in New with liability Pending, a "Chase liability" task due in 3 days, and a "Claim created" event.
F3 Claim detail. Tabs for summary, hire, tasks and history. Summary shows status, liability (can be set to Accepted or Rejected while in Liability review), repair tracking (repair status and expected repair date, editable — F10), and status actions. Hire tab: allocate a vehicle (start date chosen by the user, default today), end a hire (end date chosen, default today, must be on or after the start date and not in the future), and the current days/charge with the R10 warning/alert. Allocate creates the hire and writes an event; it does not change status. Refused actions show the rule's reason. History uses RadzenTimeline.
F4 Task diary. Add and complete tasks on a claim. A new claim gets a "Chase liability" task due in 3 days.
F5 Dashboard. Definitions:
  - Open claims: status is not Invoiced and not Rejected.
  - Vehicles on hire: distinct vehicles with a hire where start ≤ today and (end is null or end ≥ today).
  - Accrued charges: sum of the current R8 charge of every hire on an open claim (open hires counted to today).
  - Overdue tasks: tasks not completed whose due date is before today.
  - Hire period alerts: open hires with an R10 warning or alert as of today.
F6 Payment pack. Printable page with claim, driver, vehicle, key dates, days, rate, total and event timeline (uses the claim's single hire). Marking it issued is confirmed, is allowed only when status is Hire ended, and moves the claim to Invoiced. Print styles hide the sidebar, header and buttons.
F7 Sign-in. One shared password from Demo__Password, a sign-in page and an auth cookie (8-hour sliding expiry, HttpOnly). Sign-out link in the header. /health stays open and returns 200; the sign-in page and static assets are anonymous. If Demo__Password is missing or empty, all sign-ins are refused (fail closed). Password comparison is constant-time.
Should
F8 Fleet. Availability (a vehicle is available when no hire covers today), plate expiry warnings within 30 days (expiry from today to today + 30 inclusive), utilisation (distinct vehicles on hire today ÷ fleet size).
F9 Vehicle checks. Seeded MOT and tax status, labelled "Seeded data — not a live look-up".
Stretch
F10 Repair tracking. Repair status and expected date on claim detail (editable on the summary tab).
F11 Fleet calendar. RadzenScheduler view of hires (month, week and list views, read-only).
Out of scope

Document upload, insurer integrations, payments, email, user roles, live DVLA calls.

7. UI and UX standards
Radzen material3 theme, one accent colour, RadzenAppearanceToggle for light and dark.
Collapsible sidebar, breadcrumb, page title, one primary button per view or dialog.
Labels above fields, inline validation.
Status badges show text as well as colour.
Loading indicators, buttons disabled while saving, toast on success or failure, confirm dialog before irreversible actions: reject claim, end hire, mark payment pack issued, complete task.
Every list has an empty state that says what to do next.
Keyboard use, visible focus, readable contrast; aim for WCAG 2.2 AA.
UK formats: en-GB culture, dd/MM/yyyy, pounds.
Usable at laptop and tablet widths.
8. Seed data

About 30 claims (30) across every status, 12 vehicles across 3 licensing authorities, at least one expired plate, at least one plate expiring within 30 days, two overdue tasks, one open hire over 14 days and one open hire over 28 days, plus at least one other open hire under 14 days. Dates are relative to today when seeding runs. All names, numbers and registrations are invented. Seeding runs only when the Claims table is empty. Ensure seeded data supports the walkthrough: a New claim, a Liability review claim with liability Accepted and no hire (ready to allocate), an On hire claim ready to end, and a Hire ended claim ready for the payment pack.

9. Tests

Cover R1 to R8 and R10 in Claimline.Tests (Core only), including boundaries: same-day hire is 1 day, adjacent hires do not overlap, plate expiring on the start date is still valid, and day 14 versus 15 and 28 versus 29. Also test the deterministic extractor. Write the tests before the implementation. R9 is Data-layer behaviour and is verified through the running app walkthrough.

10. Hosting
Add a multi-stage Dockerfile using the .NET 10 SDK and ASP.NET images, a compose.yaml for local PostgreSQL (password supplied through environment/.env, never committed), a render.yaml matching the YAML below, and a README. Apply migrations at startup with retry/back-off so a slow-starting database does not crash-loop the app. No secrets in the repository: local dev uses user-secrets or environment variables, Render uses `sync: false` values.

Approved deviation: the original specification used SQL Server with a Render private-service database. SQL Server could not start in Render's container (`sqlservr: Operation not permitted`), so the database is PostgreSQL via Npgsql, hosted externally on Neon Free. Local development uses the PostgreSQL Docker image.

yaml
services:
  - type: web
    name: claimline-web
    runtime: docker
    plan: starter
    region: frankfurt
    healthCheckPath: /health
    envVars:
      - key: ASPNETCORE_HTTP_PORTS
        value: "10000"
      - key: ASPNETCORE_FORWARDEDHEADERS_ENABLED
        value: "true"
      - key: ConnectionStrings__Default
        sync: false
      - key: Demo__Password
        sync: false

The connection string is the Neon PostgreSQL connection string in Npgsql keyword format (`Host=...;Port=5432;Database=...;Username=...;Password=...;SSL Mode=Require`), set in the Render dashboard; credentials never go in the repository.

11. Milestones

Do them in order. Each ends with a passing build and tests, and a commit. Build the Should (F8, F9) and Stretch (F10, F11) features after M7, in that order, each with tests/build passing before moving on.

#	Build	Done when	Hours
M1	Solution, shell, theme, entities, migration, seed	App runs locally with data	2
M2	Dockerfile, sign-in (F7), Render config	Public link loads data	1.5
M3	Rules, calculator, tests	Tests pass	2
M4	Claims list and detail (F1, F3)	A claim goes to hire and ends	2
M5	New claim wizard (F2)	A pasted note becomes a saved claim	1.5
M6	Dashboard and tasks (F4, F5)	Overdue items show	1.5
M7	Payment pack (F6)	Prints cleanly	1
M8	UI check, README; F8 onwards if time	Five-minute walkthrough works	1.5

12. Reports (demo extension)

A read-only Reports hub at `/reports` adds five reports. Every report uses TimeProvider's "today" as its as-of date, shows that date on screen, has loading, error and empty states, prints cleanly (sidebar, header and buttons hidden), offers a CSV export, and uses en-GB dates and pounds. Report calculations live in Claimline.Core and are unit tested; queries live in Claimline.Data and use IDbContextFactory. Drill-through links open the underlying claim or the claims list pre-filtered.

Definitions:
- Claim age = whole days from accident date to today, never below 0 (an accident today has age 0). Ageing bands: 0-7, 8-14, 15-30, 31+ days.
- Hire exception = an open hire (no end date) on an open claim where the R10 level is Warning or Alert, or the claim's expected repair date is before today. Severity is Alert when R10 is Alert, otherwise Warning. Days over expected repair = today - expected repair date when that date is before today, otherwise 0.
- Open-hire daily run-rate = sum of the daily rate saved at allocation for every open hire on an open claim. Closed claims charges = sum of R8 charges for hires on Invoiced or Rejected claims.
- Period utilisation over 30 days = total vehicle-days on hire in the window today-29 to today inclusive divided by fleet size x 30, as a percentage to one decimal place. A hire covers each day from its start to its end (or today if open); days outside the window are not counted.
- Plate status: Expired when expiry is before today; otherwise Expiring within 30 / 60 / 90 days for expiry on or before today+30 / today+60 / today+90 (using the tightest matching bucket), otherwise OK.
- Insurer metrics: claims grouped by trimmed third-party insurer (case-insensitive). Liability acceptance rate = Accepted / (Accepted + Rejected), 0% when none decided. Average hire days = mean R7 days across all hires on that insurer's claims (open hires to today), one decimal place, 0 when no hires. Exception rate = open claims with a hire exception / open claims, one decimal place, 0% when none open. Awaiting payment pack = claims with status Hire ended.

Reports:
- F12 Hire exceptions and ageing (`/reports/hire-exceptions`): every open hire on an open claim with claim reference, driver, authority, vehicle, hire start, days, daily rate, accrued charge, R10 level, exception severity, expected repair date, days over expected repair, repair status and overdue task count. Sorted by severity then days on hire descending. Summary counts: open hires, warnings, alerts, repair overdue. Row opens the claim.
- F13 Accrued charges and exposure (`/reports/exposure`): open claims count, total accrued charges for open claims, open-hire daily run-rate, open hires count, closed claims charges, and breakdowns by open claim status, driver licensing authority and insurer. Breakdown rows show open claims, open hires, accrued charges and daily run-rate.
- F14 Claims pipeline and ageing (`/reports/pipeline`): total, open and closed claim counts; counts and percentages by status and by liability for all claims; open-claim ageing band counts and percentages. Status and liability rows link to the claims list filtered by that value.
- F15 Fleet utilisation and compliance (`/reports/fleet`): fleet size, vehicles on hire today, utilisation today, vehicle-days and 30-day period utilisation, plus a per-vehicle table with class, authority, plate expiry, plate status, daily rate, availability today (current claim link when on hire), days on hire in the 30-day window, and MOT/tax labelled as seeded data, not a live look-up.
- F16 Insurer scorecard (`/reports/insurers`): per insurer: claims, open, closed, liability accepted, rejected, pending, acceptance rate, average hire days, accrued charges, closed claims charges, exceptions, exception rate and awaiting payment pack. Insurer link opens the claims list searched for that insurer.

CSV exports are served at `/reports/<report>/export` (signed in only) and drill-through from pipeline/insurer rows opens `/claims` with status/liability/search query parameters applied.
