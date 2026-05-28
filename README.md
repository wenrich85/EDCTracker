# EDC Tracker

A small internal tool for tracking lender EDC (Electronic Document Compliance) integrations through a fixed workflow: each lender moves through a sequence of steps in UAT and then gets promoted to Production. Built as an ASP.NET Core Razor Pages app backed by SQLite via EF Core.

## Run locally

```
dotnet run --project MortgageLaw.EdcTracker
```

Then open the URL printed in the console.

## Tests

```
dotnet test
```

## Where the data lives

The SQLite database file is at `MortgageLaw.EdcTracker/data/edc-tracker.db`. (On Windows's case-insensitive filesystem the directory shows up as `MortgageLaw.EdcTracker/Data/` — same place.)

## Design doc

See [`docs/2026-05-28-edc-tracker-v1-design.md`](docs/2026-05-28-edc-tracker-v1-design.md).
