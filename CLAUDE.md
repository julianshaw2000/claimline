# Claimline

Demo app for taxi credit hire claims. The full specification is in @spec.md.

## Commands

- Database: `docker compose up -d db`
- Build: `dotnet build`
- Test: `dotnet test`
- Run: `dotnet run --project src/Claimline.Web`
- Migration: `dotnet ef migrations add <Name> --project src/Claimline.Data --startup-project src/Claimline.Web`

## How to work

- Build the entire app, complete testing for each section before moving to the next.
- Before reporting, run build and tests and say what passed.
- Write the tests for a business rule before its implementation.
- Ask before adding a package not named in the spec.
- If the spec is unclear or wrong, say so. Do not guess silently.

## Conventions

- Nullable reference types on; warnings are errors.
- Business rules live in `Claimline.Core`, not in Razor files.
- Pages call services; services use `IDbContextFactory`.
- UI uses Radzen components and follows spec.md section 7.
- Never commit secrets. Use made-up data only.
