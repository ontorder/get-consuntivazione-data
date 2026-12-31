# get-consuntivazione-data

Collects what I did in a week from several services into one timeline, to:

1. draft the notes for Kimai (time entries themselves stay manual for now);
2. check that hours in Dipendenti in Cloud match Kimai (and ATG).

## Layout

One project, `src/Planet.Consuntivazione.Cli`, root namespace `Planet.Consuntivazione`, one folder per concern:

- `Activities/` — `ActivityRecord`, the shape every source emits.
- `Collectors/` — `ICollector`; each source's collector goes here.
- `CliEntry/` — `Program.cs`: runs all collectors over a date range, prints one JSON record per line.

```
dotnet run --project src/Planet.Consuntivazione.Cli -- --from 2026-12-21 --to 2026-12-27
```

No arguments = current week from Monday. Collectors are registered in `CliEntry/Program.cs` (ATG, Kimai and Outlook calendar so far). `--only atg,kimai` runs just the named ones.

## Sources

| Source | Access | Needs | Status |
|---|---|---|---|
| ATG | Read XML directly: `oh.xml` defines terms and hierarchies; folder per hierarchy id with `0.xml`, `1.xml`...; `<record inizio fine>comment</record>`, local time, empty `fine` = running | `secrets/atg.json` (`path`) | reading works |
| GitHub (Planetsite org) | GraphQL `contributionsCollection` + search: commits, issues, PRs, discussions | `gh auth login` or a token | todo |
| Kimai (intranet.planetsite.it) | REST API: read timesheets, later `PATCH` description | `secrets/kimai.json` (`apikey`, `url`) | reading works; writing todo |
| Outlook | Microsoft Graph: sent mail, `calendarView` | Entra app (below) | blocked on admin |
| Teams | Graph: chats (`Chat.Read`), channels (`ChannelMessage.Read.All`) | Entra app | blocked on admin |
| SharePoint (sites/Streaming) | Graph search for files I modified + version history. No alerts / Power Automate | Entra app | blocked on admin |
| Excel 365 | Graph workbook API: read the weekly sheet of one or two known files. Fallback: local text file | Entra app, file URLs | blocked on admin |
| Dipendenti in Cloud | No end-user API. Read the attendance page: first by hand / Chrome extension, later WebView2 with a persistent profile + HTML parsing | — | later |

## Entra app request (for the M365 admin)

Single tenant, public client (no secret), redirect `http://localhost`.
Delegated Microsoft Graph permissions, with admin consent:

- `User.Read`, `offline_access`
- `Mail.Read`
- `Calendars.Read`
- `Files.Read.All`, `Sites.Read.All`
- `Chat.Read`
- `Team.ReadBasic.All`, `Channel.ReadBasic.All` (list my teams and their channels)
- `ChannelMessage.Read.All`
- `Tasks.Read` (Planner tasks)

The tenant blocks user consent, so the admin must "Grant admin consent" for the whole list.
The app must have no application permissions and needs no client secret.

Needed back: application (client) ID and tenant ID.

## Todo

- [x] Remove/rename `Consuntivazione.Core`: "Core" says nothing, projects need names that say what they hold
- [ ] Send the Entra app request to the admin
- [x] ATG collector, read only (`Collectors/Atg`, data folder in `secrets/atg.json`)
- [ ] `gh auth login`, then GitHub collector
- [x] Kimai collector, read only (`Collectors/Kimai`, config in `secrets/kimai.json`, API description in `secrets/swagger.json`)
- [ ] Weekly report: merge timeline, group by day and category
- [x] Hours table: `--hours` prints per-day ATG work vs Kimai, flags differences over 15 min
- [ ] Reports folder and file naming (proposal: git-ignored `reports/2026-W51.md`, ISO week)
- [ ] Planner collector (needs delegated `Tasks.Read`)
- [ ] Local code: read projects from `E:\GIT\` when a commit needs more context than its diff
- [x] Graph sign-in (MSAL, browser first time, cache in `secrets/entra-token-cache.bin`); config in `secrets/entra.json` (`clientId`, `tenantId`)
- [ ] Add the *delegated* Graph permissions to the Entra app (only `User.Read` is delegated today; the rest were added as application permissions)
- [ ] Outlook calendar collector: written, returns 403 until delegated `Calendars.Read` is granted
- [ ] Outlook sent mail, Teams, SharePoint, Excel collectors
- [ ] Dipendenti in Cloud: manual check first, decide later whether to automate
- [ ] Write notes back to Kimai (only after reviewing the draft)

## Open questions

- Keep this separate or fold it into the ATG solution later (ATG is C#, had a ProjectOpen integration)?
- ATG: keep reading XML, or expose an API if something ever needs to write?
- Which Excel file(s), and how the weekly layout looks.
- Target framework is `net11.0` (newest SDK installed); change if ATG needs to share code.

## Weekly workflow (target)

The tool fetches and computes; the AI reads and writes prose.

1. AI runs the tool for the week.
2. Tool output: the merged timeline, plus exact hours per day and source (ATG work, Kimai, later Dipendenti in Cloud) and the differences beyond a tolerance.
3. AI writes the report: hour mismatches first, then what the activities were per day.
4. AI summarises mails, chats and commits per day/project as draft Kimai descriptions. When a commit message is not enough it reads the diff, and if needed the repository itself (needs `gh` login).
5. I review; later the tool writes the approved descriptions to Kimai.

More explicit comments at the source (ATG, commit messages) make step 4 better.
## Domain notes

- **ATG to Kimai mapping.** Not defined yet: the company has not decided how projects map. Until then the report shows ATG hierarchies next to Kimai entries, matched by eye.

- **ATG work vs non-work.** ATG records the whole day. An interval counts as work when its hierarchy starts with `planet` and is not one of `pre-pranzo`, `pranzo`, `post-pranzo`. Hierarchies starting with anything else (e.g. `me`) are personal.
- **Kimai rounding.** The Kimai UI snaps to 15 minutes in some way not yet understood, so small differences against ATG are expected. Stored values are not all multiples of 15 (e.g. 08:00-08:09, 7h43), so the snapping seems to affect start times rather than durations.
- **ATG storage will change.** A rewrite is planned (append-only event stream plus materialized views instead of per-hierarchy folders). Only `Collectors/Atg` knows the current file layout.
