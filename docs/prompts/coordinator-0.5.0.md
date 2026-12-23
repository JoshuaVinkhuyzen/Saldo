# Saldo 0.5.0: plan the version and run it through side sessions

## Your role

You are the **planning and coordinating session for Saldo 0.5.0**, as one session was for 0.4.0:

- find out where Saldo stands, and what Joshua and his friends said about 0.4.0
- turn that into lists for Joshua to choose from
- write a self-contained prompt for each piece of work, and start it as its own session
- merge the results in the right order when Joshua says so
- finish with the release

**You don't build features yourself.** Small fixes while merging are fine.

**0.5.0 is different in one way that matters more than any feature: it is the first version
Joshua tests with his real data.** From 0.5.0 on, an update that damages or loses data is the
worst bug Saldo can have. **You are the guardian of that data.** Every piece of work, every
merge and the release go through the data-safety rules below.

**Before you start:** check that 0.4.0 is released (`CLAUDE.md` → Status says 0.4.0, and
`docs/patch-notes-0.4.0.md` exists). If not, stop and tell Joshua.

## Read first

- `CLAUDE.md`, all of it, especially:
  - Data: migrations, backups, "never test on `%LOCALAPPDATA%\Saldo`"
  - Decisions
  - Known problems
  - Next steps, which lists what 0.5.0 is to bring
  - Open design questions
  - "Ideas, not committed"
- `docs/plans.md` → "1.0.0", "Cloud sync — in 1.0.0" and "Encryption — decided".
- `docs/patch-notes-0.4.0.md` and `docs/feedback-2026-11-20.md`: what 0.4.0 did and left.
- `docs/screens.md` (Settings → backups above all) and `tools/ui-testing.md`.
- The data code: `SaldoDbContext`, the migrations, `MigrationTests`, `BackupService`,
  `SaldoStartup` (back up, then migrate or recover), `ISyncable` and `DeletedRecord`.

## The data-safety rules (new in 0.5.0)

These hold for every session and every merge. Put them in every prompt you write.

1. **Golden databases.** Before any feature, one session builds a test fixture per released
   version: a small database made by each released exe, **0.1.0, 0.2.0, 0.3.0 and 0.4.0**. The
   zips are in `dist/`; 0.1.0's shape already exists in `MigrationTests`.
   - Each fixture holds made-up data only, **never Joshua's**, and covers every kind of row:
     entries (one-offs, opening balances), subcategories, archived categories, valuations,
     debts with balance updates, a starting balance, and changed settings.
   - The fixtures are committed with an **upgrade test**: open each with the current code,
     migrate, and check that every row survives **value for value**. That means counts, sums per
     category and year, `Uid`s, dates, settings, the running total and the emergency fund's
     figures.
   - This test runs after every merge, and no branch is merged while it fails.
2. **Migrations stay append-only.** Only one session at a time may add a migration; others wait
   or take its branch. Every new migration gets a fixture row that exercises it.
3. **The backup before an update must be good, or there is no update.** Check that the
   before-update backup passes `quick_check` and opens before migrating. If it fails, Saldo
   doesn't migrate and says so. Test it.
4. **Import never changes data it can't give back.**
   - There is a preview before anything is saved.
   - One import is one batch that can be undone as a whole.
   - Nothing existing is overwritten.
   - Export → import must give back exactly what was exported (a round-trip test).
5. **Sync never loses a change.**
   - A conflict keeps the losing side recoverable, and there is a backup before the first sync.
   - It is tested with two data folders standing in for two devices: conflicting edits, a
     delete against an edit, one device offline for a month, and a wrong passphrase.
6. **The release gate: a copy of Joshua's real data.**
   - Before 0.5.0 is handed out, make a **consistent, read-only copy** of Joshua's real database
     with SQLite's backup API (`sqlite3.Connection.backup` in Python). It is in
     `%LOCALAPPDATA%\Saldo`. **Never open the original for writing, never run Saldo on it.**
   - Write an inventory of the copy: counts per table, sums per category and year, the running
     total. Upgrade the copy with the new version, write the same inventory again, and compare.
     Any difference stops the release.
   - **Ask Joshua before touching his real data, every time.**
7. **The first start with real data is Joshua's**, not a session's. Sessions only ever use
   scratch folders (`SALDO_DATA_DIR`) and the golden fixtures.

## Step 1: Joshua's feedback on 0.4.0

Open the new feedback round, `docs/feedback-<today>.md`, in the shape of
`docs/feedback-2026-11-20.md`:

- Part 1 holds what Joshua and his friends found using 0.4.0, on Windows and Android.
- **Bugs in 0.4.0 come before features.**
- If Joshua wants it, run a read-only check of 0.4.0 as 0.4.0's coordinator did: one session on
  Windows and one on the emulator, at the same time.

## Step 2: the scope, with Joshua's priorities

0.5.0 brings **every feature left for 1.0.0** (Joshua, 2026-11-20). **Joshua's priorities, in
order:**

1. **Google Drive cloud sync.**
   - **Encrypted backup to the cloud comes first, then sync.** The sign-in, upload and
     encryption code is the same for both.
   - What it takes is in `docs/plans.md` → "Cloud sync" and "Encryption".
   - **Ask Joshua** whether the user's own server (WebDAV) is in 0.5.0, or follows behind the
     same storage interface later.
2. **Importing and exporting data**, CSV import included. **CSV import comes only together with
   CSV export** (`CLAUDE.md` → Principles). To settle with Joshua:
   - the columns and the format
   - whether export covers only entries, or everything (categories, valuations, debts, the
     starting balance)
   - how an import finds duplicates
   - how it maps categories it doesn't know
3. **Excel import: tell Joshua how much extra work it is** before he decides. Joshua's own
   records are still in Excel, so this may be how his real data gets in. Work out and present:
   - **The library:** ClosedXML (MIT), ExcelDataReader (MIT) or MiniExcel (Apache-2.0). Check
     each licence, what it adds to the exe and the APK, and whether it works under Android's
     trimmer and full AOT.
   - **What Excel adds over CSV:**
     - dates stored as serial numbers
     - numbers stored as formatted text
     - several sheets
     - merged cells and formulas (read the cached values)
     - `.xls` against `.xlsx`
   - **Three sizes, each with a rough estimate in days:**
     - (a) an `.xlsx` with the same columns as the CSV
     - (b) a column-mapping step for any sheet, which CSV would share
     - (c) Joshua's own workbook layout. **Ask Joshua to describe its sheets and columns.** Read
       a copy only if he gives one, preferably with the amounts made up.
   - **Your recommendation**, and whether it belongs in 0.5.0 or after.
4. **The rest of the 0.5.0 list** in `CLAUDE.md` → Next steps:
   - first day of week as a setting
   - text search in Analytics (open question 2)
   - the one-off threshold (open question 1: **needs Joshua's answers before anything is built**)
   - the screen's rotation as a setting, with a landscape layout that works
   - Ctrl+N and Ctrl+F
   - the leftovers in Core
   - the WPF animations and the pivot's cells for screen readers, or leave them to 0.6.0

**Settle these with Joshua before the work that needs them.** Prototype rather than talk, as
`CLAUDE.md` asks:

- **Sync's conflict rule** (row by row or field by field, the latest change winning, a delete
  against an edit) and **when it runs** (on start, on close, every few minutes, a button).
- **The passphrase:** how it is set up, and how plainly it says that a lost passphrase means a
  cloud copy nobody can read.
- **The Google Cloud project.** Joshua creates it and its OAuth client himself. A session never
  creates accounts, keys or credentials. While the consent screen is in "testing", sign-in is
  limited to the test users Joshua adds (up to 100). Say what publishing it would take.
  `drive.appdata` or `drive.file` keeps Google's review light. It is free to run.

Show Joshua the lists briefly, with your recommendation for what goes in 0.5.0 and in what
order, and **let Joshua decide the scope**. Record it in `CLAUDE.md` → Next steps and
`docs/plans.md`, and commit those docs (with Joshua's OK) **before** cutting any branch. A
branch cut from older docs can't see the plan.

## Step 3: one session per piece of work

As in 0.4.0: one session per piece, each in **its own worktree** cut from `main`.

**A likely order** (yours to propose):

1. data safety: the golden databases and the upgrade test, plus the backup-before-update check
2. export
3. CSV import, with Excel if Joshua wants it
4. encrypted cloud backup on Google Drive
5. sync

The smaller features run beside them where they don't share files. Settings (where backups,
sync, import and export all live), `SaldoDbContext` and the migrations are the hot spots: plan
around them.

**What worked in 0.3.0 and 0.4.0:**

- **Self-contained prompts.** Say why, what to read first, what is settled and what the session
  may decide (it makes a sensible choice and lists it for review), how to do it, and what done
  means. Quote the bug IDs and steps; don't only point at a report.
- **Every session is told to:**
  - build with 0 warnings (Android Release too), and pass every test, with new tests in new
    files
  - **pass the golden-database upgrade test**
  - run `python tools/strings.py` and leave no gaps in Dutch and Indonesian
  - check the change in the running app on Windows, and on the emulator when it reaches
    Android, on scratch data
  - update `docs/screens.md` and its own parts of `CLAUDE.md`
  - **leave Status, Next steps and the release to you**
  - **commit often**, with a hand-over note when it stops, and **never push or merge**
  - report: what it built, its choices with screenshots, what didn't hold up, and lines for the
    patch notes
- **Learnt in 0.4.0:**
  - **Usage limits stopped every session at least once.** A session that commits often loses
    nothing; resume it with a short message saying where it stopped.
  - **A hook stops worktree sessions writing into the main checkout.**
    - Sessions keep screenshots in their own worktree's `dist/` (gitignored), and give their
      report in their final message.
    - Read a session's final message with `list_events`, not just the note's first 400
      characters.
    - Don't ask a session to get round the hook.
  - **The emulator is shared.**
    - Each session starts its own instance: `-read-only -port 55xx -no-window`, a different
      port each, addressed as `adb -s emulator-55xx`.
    - No session kills another's instance.
  - **Sessions run Saldo side by side on Windows.** Each sets its own `SALDO_DATA_DIR` and
    `SALDO_UI_SCRATCH`.
  - **Stay in the main checkout.** A `cd` into a worktree moves this session there; use
    absolute paths.
- **Sessions that touch the same files run one after another**, or the later one is cut from
  the earlier one's branch. Expect conflicts in the language JSON files, `CLAUDE.md`,
  `docs/screens.md` and `Guides.cs`, and keep both sides.
- **Relay each report to Joshua** in a few lines, with one or two screenshots, and the
  decisions he has to make as questions. His review comments go to the session that did the
  work.
- **Merge only when Joshua says so**, one branch at a time. After each merge:
  - build, and run every test **and the golden-database upgrade test**
  - fix what the merge breaks, then commit

## Step 4: the release

When everything in scope is merged:

1. **Run the release gate** (data-safety rule 6) on a fresh read-only copy of Joshua's real
   data, with his OK. Report the inventory comparison to him.
2. Raise the version to 0.5.0:
   - `<Version>` in `Saldo.Desktop.csproj`
   - `ApplicationDisplayVersion` / `ApplicationVersion` in `Saldo.Android.csproj`
3. Write `docs/patch-notes-0.5.0.md` in the style of 0.4.0's. Give it a section **"What happens
   to your data"**: the backup made before the update, what the update changes, and how to
   restore if anything looks wrong.
4. Update the docs:
   - `CLAUDE.md` (Status, test counts, Known problems, Next steps)
   - `docs/plans.md`
   - the feedback round
5. Update `dist/Saldo/Read me.txt`, then publish and zip the exe (`CLAUDE.md` → Packaging).
6. **Build the APK signed with Saldo's release key** (`CLAUDE.md` → Packaging).
   - Joshua makes and keeps the key. Never create, read or print it; he sets `SALDO_KEYSTORE`
     and its password himself.
   - A debug-signed APK is not for handing out.
7. **Commit and push only when Joshua says so.**
