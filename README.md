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

No arguments = current week from Monday. Collectors are registered in `CliEntry/Program.cs` (Kimai so far).

## Sources

| Source | Access | Needs | Status |
|---|---|---|---|
| ATG | Read XML directly: `<record from to>notes</record>`, one file per category, file name = category id | Folder path, a sample file (timestamp format) | todo |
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
- `ChannelMessage.Read.All`

Needed back: application (client) ID and tenant ID.

## Todo

- [x] Remove/rename `Consuntivazione.Core`: "Core" says nothing, projects need names that say what they hold
- [ ] Send the Entra app request to the admin
- [ ] ATG collector (needs folder path + sample)
- [ ] `gh auth login`, then GitHub collector
- [x] Kimai collector, read only (`Collectors/Kimai`, config in `secrets/kimai.json`, API description in `secrets/swagger.json`)
- [ ] Weekly report: merge timeline, group by day and category
- [ ] Hours check: ATG vs Kimai per day
- [ ] Graph sign-in (MSAL), then Outlook, Teams, SharePoint, Excel collectors
- [ ] Dipendenti in Cloud: manual check first, decide later whether to automate
- [ ] Write notes back to Kimai (only after reviewing the draft)

## Open questions

- Keep this separate or fold it into the ATG solution later (ATG is C#, had a ProjectOpen integration)?
- ATG: keep reading XML, or expose an API if something ever needs to write?
- Which Excel file(s), and how the weekly layout looks.
- Target framework is `net11.0` (newest SDK installed); change if ATG needs to share code.
