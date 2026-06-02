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

## Email drafts (v0.2)

Generate, edit, and approve outbound lender emails from a step's action menu. Drafts are persisted; approval opens the user's default mail client via a `mailto:` URL.

- Templates live as `.hbs` files under `MortgageLaw.EdcTracker/EmailTemplates/`, indexed by `templates.json`.
- The composer page is `/Lenders/EmailDraft?id={draftId}&lenderId={lenderId}`.
- Recent drafts appear on the lender detail page beneath each run's steps table.

To tweak a template, edit the `.hbs` file (or `templates.json` for subject lines and recipient strategy) and rebuild — templates are embedded resources, so a rebuild ships them.

## Encompass token probe (v0.3)

Validate Encompass UAT/Production credentials without leaving the app.

- Open a lender's detail page → click "Add credentials" under the UAT env article → enter Instance ID + Client ID + Client Secret.
- Back on the credentials page, click "Test token" to run an OAuth2 client_credentials call against Encompass.
- On success, step 3 (`store_credentials`) auto-advances to Completed (when prerequisites are met).
- Recent probe outcomes show on the same page; full audit history lives on step 3's events.

Credentials are encrypted at rest via ASP.NET Core Data Protection. Stored DB rows hold encrypted bytes, never plaintext. The Encompass token endpoint and timeout are configurable in `appsettings.json` under the `Encompass` section.

## Per-step page (v0.4)

Every workflow step has its own page at `/Lenders/Step?id={lenderId}&stepId={stepId}`.

- Detail page's steps table is now a navigator: click any step name to drill in.
- The step page hosts all step actions (Complete, Block, Note, Reassign, Generate email) plus the full audit log and any emails generated for that step.
- Reassigning a step's owner is newly exposed in the UI (the service method has existed since v0.1).
- The audit log shows raw event payloads — humanized rendering is a follow-on.

## Sub-steps and attachments (v0.5)

Every workflow step can be broken into ad-hoc sub-steps with their own status state machine, and any step or sub-step can host file attachments (any type, ≤25 MB).

- **Sub-steps** show up on the step page under a "Sub-steps" article. Add a sub-step with a name + owner, then walk it through the same status states the parent uses (NotStarted → InProgress → Blocked / Completed / Skipped). Completing the parent step is blocked while any sub-step is still open.
- **Attachments** attach to either a parent step or a sub-step. Click "Upload" on the parent's "Step attachments" article (parent-level) or "Attach" on a sub-step row (sub-step-level). Files stream to `data/artifacts/{lenderId}/{stepId}/` on disk; metadata lives in the SQLite database.
- Audit events for both features land on the parent step's existing event log.

Storage path and size cap are configurable in `appsettings.json` under the `Attachments` section.

## Detail page sub-step rollup (v0.6)

The lender Detail page's steps table now shows sub-step completion progress at a glance.

- A new "Sub-steps" column renders an HTML5 `<progress>` bar plus `done / total` text whenever a step has at least one sub-step.
- "Done" counts steps in `Completed` or `Skipped` status — matching the v0.5 parent-completion guard.
- Steps with zero sub-steps show an empty cell.
