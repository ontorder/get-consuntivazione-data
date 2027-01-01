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
| Git / GitHub (Planetsite org) | Commits: local clones under `E:\GIT`. Issues, PRs, discussions: GitHub API | `secrets/git.json`; `secrets/github.json` and `gh` (signed in) for the GitHub part | commits, issues, PRs, discussions, project boards work |
| Kimai (intranet.planetsite.it) | REST API: read timesheets, later `PATCH` description | `secrets/kimai.json` (`apikey`, `url`) | reading works; writing todo |
| Outlook | Microsoft Graph: sent mail, `calendarView` | Entra app (below) | see todo |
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
- [x] Git commit collector over local clones (`Collectors/Git`, `secrets/git.json`): all branches, every clone under the root, each commit once by hash, category `owner/name@branch`; stashes are not commits
- [x] `gh auth login` (signed in, scopes `repo`, `read:org`)
- [x] GitHub collector through `gh` (`Collectors/GitHub`, owners in `secrets/github.json`): issues, PRs and discussions that involve me; opened, comments, replies, reviews, closed, merged; titles only
- [x] GitHub project boards (`github-boards`, needs `gh auth refresh -s read:project`): every board of the owners in `secrets/github.json`, so a new year's board needs no setting; cards added, moved to another column, drafts edited or turned into issues. GitHub keeps only the time of a card's last move. Changes to a linked issue come from `github`, not from here
- [x] Board state: my cards that sit today in a "being worked on" column (names in `secrets/github.json`, `boardColumnsInProgress`, since every board names its columns its own way) come out as records at the start of the range, category `<board> / now`, title `... in <column> since <date>`. They describe today even when the range is an older week. A new board with new column names needs them added to the setting
- [x] Kimai collector, read only (`Collectors/Kimai`, config in `secrets/kimai.json`, API description in `secrets/swagger.json`)
- [ ] Weekly report: merge timeline, group by day and category
- [x] Hours table: `--hours` prints per-day ATG work vs Kimai, shows a difference only above 3 min (smaller ones are rounding noise); the Overtime column is ATG work minus the standard day from `secrets/workday.json` (8 h, empty under 10 min), i.e. what to enter in Dipendenti in Cloud
- [x] Reports folder and file naming: git-ignored `reports/2026-M12W4.md`, one file per week; first one written by hand from the tool output
- [ ] Planner collector (needs delegated `Tasks.Read`)
- [ ] Local code: read projects from `E:\GIT\` when a commit needs more context than its diff
- [x] Graph sign-in (MSAL, browser first time, cache in `secrets/entra-token-cache.bin`); config in `secrets/entra.json` (`clientId`, `tenantId`)
- [ ] Add the *delegated* Graph permissions to the Entra app (only `User.Read` is delegated today; the rest were added as application permissions)
- [x] Outlook calendar collector (works; the calendar holds mostly broadcast schedules, so probably out of the default run)
- [x] Outlook mail collector: sent and received, all folders and subfolders except Deleted Items, Junk, Drafts; subject, other party and folder path only
- [ ] Teams, SharePoint, Excel collectors
- [x] Dipendenti in Cloud reader (`Collectors/DipendentiInCloud`, source `dic`): reads saved copies of the `attendance/justifications` response from `secrets/dic/`; the hours table gains `Entered` and `Entered - Overtime`
- [x] Dipendenti in Cloud fetch (`DipendentiInCloudBrowser`, Playwright driving the installed Edge): the tool's own window with a profile in `secrets/dic-browser-profile`, sign-in typed once; saves what the calendar page loads into `secrets/dic/`; runs when the newest copy is older than 30 min; covers the month the page shows (the current one)
- [ ] Dipendenti in Cloud: fetch a chosen month (today only the current month's view is saved)
- [ ] Dipendenti in Cloud: take the standard day, working days and holidays from the `attendance/timetables` response instead of `secrets/workday.json`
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
3. AI writes the report: hour mismatches first, then an "overtime to enter in Dipendenti in Cloud" list (days and amounts from the Overtime column), then what the activities were per day.
4. AI summarises mails, chats and commits per day/project as draft Kimai descriptions. When a commit message is not enough it reads the diff, and if needed the repository itself (needs `gh` login).
5. I review; later the tool writes the approved descriptions to Kimai.

More explicit comments at the source (ATG, commit messages) make step 4 better.
## Domain notes

- **Week naming.** Weeks are written `M##W#`, not ISO `W51`. A week belongs to the month in which it finishes, and it finishes on its last working day: Friday, or earlier when Friday is an Italian public holiday. `W#` counts the weeks finishing in that month, so 28 Dec 2026 - 3 Jan 2027 is `2026-M12W5` (Friday is 1 January). Implemented in `Weeks/`; local patron-saint days are not considered. `--week last` or `--week M12W4` selects a week.
- **Weekly team post.** I already post a weekly report in Teams, team Sviluppo, channel General: how projects changed and what coworkers should know. Input and style reference for the generated report (needs the Teams channel permissions).
- **Dipendenti in Cloud model.** It holds no clock-in/out. A standard schedule is configured and a day with nothing entered counts as a standard day; I enter only the changes: overtime (almost every day, except some Mondays), leave, permits. So its day total is standard schedule plus changes, and the tool can also work the other way: list the overtime to enter from Kimai minus the standard day. I enter it every week, with the report: forgetting a month's overtime once or twice put hundreds of euros of pay at risk, so the report must make the list impossible to miss. Overtime is entered as it is when over about 10 minutes. Mon/Wed/Fri end at 16:55 (gym); Tue/Thu run late. An entry is a request (`request_insert`, pending) until the administrative secretary confirms it at month end or asks about it. The page loads its data with requests to `backend_apiV2`: `attendance/justifications?date_from&date_to&employees_ids` (every entry: type, minutes, state; pending ones use `pending_time_start`/`duration_pending`), `attendance/timetables` (standard shifts 09-13 and 14-18, working days, holidays), `closing-days` (company holidays, including a local patron day).
- **Dipendenti in Cloud clock times are nominal.** The configured schedule (09-13, 14-18) is not my real one (08-12, 13-17); only its length, 8 hours, is right. Overtime entries therefore start at 18:00 whatever the real time was. Use durations from Dipendenti in Cloud, never its times of day; ATG has the real ones.
- **ATG is the reference.** I click in ATG at the start and end of every task, and add intervals by hand after interruptions, so it is the reference for durations and for when I arrive and leave. Overtime entered in Dipendenti in Cloud is the ATG figure to the minute. ProjectOpen used to give a second precise figure to compare the month against; now only ATG does, so typing errors into Dipendenti in Cloud go unnoticed unless the tool checks (first catch: 29 Dec 2026 entered as 0:38 instead of 2:38).
- **Dipendenti in Cloud tolerance.** I do not record 10-15 minutes of extra time there (that would be formal overtime), so it is normally a little below Kimai/ATG. That check must only flag a day when Dipendenti in Cloud is higher, or lower by more than about 15 minutes.
- **Friday runs.** The report is usually run Friday after lunch, before leaving at 16:55 (Mon/Wed/Fri). The day is still in progress then; a running ATG interval is listed as not counted.
- **Kimai projects arrive late.** The company often creates Kimai projects and activities after the work has started, so time is booked to a stand-in first and may need moving later.
- **Git branches and clones.** Old release branches (e.g. `ac104`, `ac115`) still receive fixes, and `zodiac-garavot` has several local clones that can be a few commits apart. The commit collector looks at all branches of every clone and counts each commit hash once. Each commit carries its branch: the main branch when it is on it, otherwise the branches that contain it (e.g. `ac104-fix`). Release-branch (`ac###`) fixes matter for Kimai descriptions but do not belong in the weekly post for coworkers.
- **Weekends.** Saturday and Sunday work is unpaid and not tracked in ATG or Kimai. Weekend commits are not an hours mismatch and normally stay out of the weekly post; at most they explain what changed by Monday.
- **Decision logs.** `Planetsite/PlanetWiki` (local clone `E:\GIT\PlanetWiki`) has `*DecisionLog.md` and `*DecisionLog-YYYY.md` files, edited once or twice a month. Commits touching them in the week belong in the report.

- **ATG to Kimai mapping.** No formal company mapping yet. In practice each Kimai entry is one ATG hierarchy's daily total, seconds dropped, at a nominal start time. Standard: `planet / posta` -> Riunioni / Interna; `planet / idc pont` -> Manutenzione SaaS Garavot OVP / Interna. Mostly standard: `planet / garavot10` -> Garavot Backend, but `garavot10` is a catch-all that often contains work belonging to other projects, because splitting it while working is hard. The report should use commits, mails and chats that fall inside `garavot10` intervals to suggest how that time splits.

- **ATG work vs non-work.** ATG records the whole day. An interval counts as work when its hierarchy starts with `planet` and is not one of `pre-pranzo`, `pranzo`, `post-pranzo`. Hierarchies starting with anything else (e.g. `me`) are personal. `pre-pranzo`, `pranzo` and `post-pranzo` are time at or about the workplace that is not work; their comments (lunch notes) are fine in the tool output but do not belong in a report.
- **Riunioni in Kimai.** `planet / posta` (handling mail) goes to Riunioni today. A real meeting is different: either it is booked on the activity it was about, or, for something like the internal developers' weekly meeting, as its own Riunioni entry described as such. No rule in the tool yet; the report should ask when it sees a meeting.
- **Support tickets.** Mail from Supporto Tecnico Planet (ticket notifications for the streaming and support groups) goes to everyone in the group. Receiving one says nothing about my work, and I rarely handle tickets. The ticket system (Znuny) does not always send replies back by mail, so the full thread is only there. Reading Znuny is undecided.
- **Kimai rounding.** The Kimai UI snaps to 15 minutes in some way not yet understood, so small differences against ATG are expected. Stored values are not all multiples of 15 (e.g. 08:00-08:09, 7h43), so the snapping seems to affect start times rather than durations.
- **ATG storage will change.** A rewrite is planned (append-only event stream plus materialized views instead of per-hierarchy folders). Only `Collectors/Atg` knows the current file layout.
