# Development tools

Single-file .NET apps that reference `Saldo.Core` directly. Run them from this folder:

```
dotnet run seed.cs
dotnet run inspect.cs
```

They go through EF and the real entities on purpose — `decimal` is stored as `TEXT` in
SQLite, so hand-written SQL against the database is easy to get subtly wrong.

Both carry `#:property PublishAot=false`, because .NET file-based apps default to NativeAOT
and EF Core cannot build a model under it.

**Both work on the folder the app itself would open**: `%LOCALAPPDATA%\Saldo`, or the folder
named in `SALDO_DATA_DIR` when that is set — the app reads the same variable. Seeding a
scratch folder and starting the app on it leaves the real data alone:

```
set SALDO_DATA_DIR=C:\Temp\saldo-test
dotnet run seed.cs
dotnet run --project ../src/Saldo.Desktop
```

`flags.py` writes the flags (`Saldo.UI/Themes/Flags.axaml`).

## seed.cs

Fills the database with plausible history from 2024-01-01 to today: 22 categories,
37 subcategories, 2–10 entries per week, and monthly portfolio valuations. Investment and
Pension get only their monthly contributions (into "Index fund", "Broker B" and an "Employer
scheme"), which is exactly what their valuations are grown from — so the Investments page
shows the growth the data was built with (~11 % and ~5 % a year). What each holding already
held at the start is booked as an **opening balance** (`Entry.IsOpeningBalance`), so it counts
as paid in but not as spending. **Debt** has three debts — a student loan (2,56 %), a car loan
from 2025-03-01 (6,9 %) and a mortgage (3,8 %) — each with a monthly repayment and the
lender's statements as balance updates, worked out with the interest. Income is raised by what
they cost, so the running total keeps its shape. Deterministic — the same seed always produces
the same ledger.

**It deletes every entry, valuation, subcategory and category first.** Settings are left as
they are (so a seeded database that never had the first-time setup will show it). That is
fine while the database holds test data only (see CLAUDE.md § Data) and must not be run once
real data exists.

**`dotnet run seed.cs -- --large`** seeds a few thousand entries instead: from 2018-01-01,
with 6–16 entries a week. It is for timing the heaviest screens (the Ledger on Lifetime, the
Analytics pivot by week); see "Measuring speed" in [ui-testing.md](ui-testing.md).

The shape is intentional: up through 2024, a deep 2025 dip, recovering in 2026, crossing
zero in both directions so charts have negatives to draw. Roughly 40% of entries carry no
subcategory, so the pivot's `(none)` row gets exercised.

## inspect.cs

Read-only. Runs `AnalyticsService` over whatever is in the database and prints the pivot,
the cash flow by year, the biggest categories and the cumulative series. Useful for checking
an aggregation without a UI in front of it.

## inventory.cs

Read-only. Everything a Saldo database holds, from **any** version (it reads with plain SQL),
and what the pages would show as of a date. It takes an explicit file, never the app's folder,
and **refuses anything in `%LOCALAPPDATA%\Saldo`**: point it at a copy.

```
dotnet run inventory.cs -- report <file.db> [--as-of 2026-11-21]
dotnet run inventory.cs -- compare <before.db> <after.db> [--as-of 2026-11-21] [--values]
```

- **report**: rows per table, the settings, income and expense per category and year, the
  running total and paid in per holding worked out from the rows, and (when the file is at this
  build's schema) the same through Saldo's services: running total, the emergency fund's
  average month and target, what is saved, paid in and worth per holding, owed per debt.
- **compare**: every table, row and stored value of the first file against the second, the
  migrations' intended changes named, and both reports' figures. It prints where a difference
  is (table, row, column), and the values only with `--values`. Exit code 0 when nothing
  differs, 1 when something does.

The code is `Saldo.Core/Safety` (`DatabaseInventory`, `InventoryComparison`, `InventoryFigures`,
`InventoryReport`), the same the golden-database tests use.

**The release gate** (coordinator rule 6; ask Joshua first, every time):

1. Make a consistent copy of the real database with SQLite's backup API, the original opened
   read-only, into a scratch folder: `before.db`. Copy that again: `after\saldo.db`.
2. `dotnet run inventory.cs -- upgrade <scratch>\after\saldo.db`: the update exactly as Saldo's
   start makes it (a before-update backup, checked, then the migrations), and nothing else.
3. `dotnet run inventory.cs -- compare before.db after\saldo.db --as-of <today>`.
   Any difference, or figures that disagree, stops the release.
4. Then, if wanted, start the new build on that copy (`SALDO_DATA_DIR` set to `after`) and
   look. Its start also does its own housekeeping, which a second compare will list: entries
   deleted more than 30 days ago are removed for good, 0.1.0's amounts are rounded once, and a
   ledger from before 0.3.0 gets the built-in Debt category.

`upgrade` writes only to the copy it is given (named `saldo.db`, its backup in `Backups` beside
it) and refuses `%LOCALAPPDATA%\Saldo` like the other commands.

## golden/

`make-golden.ps1` and `MakeGolden.cs` make the golden databases of the upgrade test, each with
its own release's code; see `src/Saldo.Core.Tests/Golden/README.md`.

## ui.ps1

Drives a running Saldo for checking UI changes (Windows PowerShell 5.1; see
[ui-testing.md](ui-testing.md)):

```
. .\tools\ui.ps1
Start-App seeded              # Saldo on <scratch>\seeded, with SALDO_DATA_DIR set to it
Invoke-Name 'Analytics'       # press a button by its automation name
Text-Of 'TotalIncomeValue'    # read a value by its AutomationProperties.HelpText
Shot ledger                   # <scratch>\shots\ledger.png
Stop-App
```

The scratch folder is `%TEMP%\saldo-ui`, or `SALDO_UI_SCRATCH`. It only ever touches the copy
of Saldo it started, on that folder — never the real data or a Saldo you have open — and by
default it neither moves the pointer nor types nor takes the foreground, so it can run while
the computer is in use. Seed its data first:

```
set SALDO_DATA_DIR=%TEMP%\saldo-ui\seeded
dotnet run seed.cs
```

## strings.py

```
python tools/strings.py                 # report for every language file
python tools/strings.py nl --missing    # the untranslated texts as JSON, ready to fill in
```

Lists every translatable English text and checks the language files against them: the
literals in XAML, `Loc.T/F/Plural` calls, what `Saldo.Core` tells the user (the keys of its
`UserErrorException`s and of the format and rate checks), and the catalogues translated where
they are shown (guides, themes, starter categories, sidebar, enum names). **Run it after
changing any English text** — an edited English string orphans its translations.

## flags.py

Writes `src/Saldo.UI/Themes/Flags.axaml`: one simplified flag per country the languages are
shown with (`Language.Flag`), drawn on a 30 × 20 box for icon size. Edit the script, not the
XAML, then run it from the repository root:

```
python tools/flags.py
```

## version.py

Checks that a change to the app raised its version by one step and says so in `CHANGELOG.md`
(CLAUDE.md → Versions). Commit first, then run `python tools/version.py`; GitHub Actions runs it on
every pull request.

## notices.py

Writes `THIRD-PARTY-NOTICES.txt`, the licences of the font and every library inside Saldo (shown in
Settings → Help → Licences). **Run it after adding or updating a package**, once both apps are
restored:

```
dotnet restore src/Saldo.Desktop -r win-x64
dotnet restore src/Saldo.Android
python tools/notices.py
```

It stops at a licence it doesn't know: check that it fits the GPL 3.0 first
([docs/plans.md](../docs/plans.md), "Open source"). `LicencesTests` fails when a package is missing.

## update-stand-in.py

A stand-in for GitHub's "latest release" answer, to try the check for updates (the notice, Help's
button, the switch) with no real release. `python tools/update-stand-in.py --tag v0.9.0` answers
on `http://localhost:5900/latest`; start Saldo with `SALDO_UPDATE_URL` set to that address. Its
header lists the other cases (up to date, 404, an answer that is not a release, a slow one), and
it prints every request with its headers, so you can see what Saldo sends: a `User-Agent` of
`Saldo/<version>`, an `Accept`, nothing else. "No connection" needs no server, only an address
nothing listens on. On the emulator: `adb -s <device> reverse tcp:5900 tcp:5900`, and a throwaway
build that allows cleartext traffic and sets the variable (Saldo itself only asks https).

## How to publish a release

Saldo's check for updates reads the **latest release of the public repository**
(`UpdateSource.Repository`, `JoshuaVinkhuyzen/Saldo`; called Saldo-releases until 1.0.0, and GitHub
sends older versions on). Nothing else announces a version, so a version **reaches people only through this**.

0. **Joshua asks for it.** Raising the version with each merge publishes nothing. Main's version
   (`src/Version.props`) is the one released; numbers between two releases are simply skipped, which
   the update check and the golden databases don't mind. **Write `docs/patch-notes-<version>.md`** from
   every section of `CHANGELOG.md` since the last release.
1. **Build** both downloads, on Joshua's PC (the Google client and the release key are only there):
   - **Windows**: `pwsh tools/installer/pack-windows.ps1` (Windows PowerShell works too). It makes
     `dist/windows/release`: `Saldo-Setup.exe`, the full package (`…-full.nupkg`), usually a small
     `…-delta.nupkg` against the previous release, and `releases.win.json`.
   - **Android**: the APK, **signed with the release key** (CLAUDE.md → Packaging), renamed
     `Saldo-<version>.apk`.
2. **Create a release** in that repository (GitHub → Releases → Draft a new release, or
   `gh release create v<version> --repo <owner>/<name> --title "Saldo <version>" --notes-file
   docs/patch-notes-<version>.md dist/windows/release/* <the apk>`).
   - **The tag is `v` and the version**: `v0.5.0`, `v0.10.0`. Plain numbers separated by dots,
     nothing after them: a tag like `v0.5.0-beta` is not read as a version and is ignored.
   - **Attach every file in `dist/windows/release`, with its name as it is, and the APK.** An
     installed Saldo finds its update through `releases.win.json` and takes the `.nupkg` it names;
     people only need `Saldo-Setup.exe`, so say so at the top of the notes.
   - **Title and notes**: free text. The notes are what people read on that page.
   - **Keep the older releases' files**: a small update needs the ones in between.
3. **Publish it**: not a draft, and **not marked "pre-release"**. GitHub's `releases/latest` skips
   both, so **a version only counts once it is a published, non-pre-release Release**. Of the
   published ones the newest counts, by date, so publish releases in order.
4. **Check it** (a minute): open `https://api.github.com/repos/<owner>/<name>/releases/latest` in a
   browser: it must show your tag and an `html_url`. Then run an older Saldo and press Settings →
   Help → Check for updates: it should say the new version is available.

**An installed Saldo on Windows installs what is published by itself**, at its next start but one.
So the release gate above comes before publishing, without exception. Deleting a release stops it
reaching anyone new, but whoever has it keeps it: the way back is a higher version that puts it right.

A released version stays announced as long as it is the latest, so withdrawing one means
deleting the release (the previous one becomes "latest" again), not editing it.

## installer/

- **`pack-windows.ps1`** builds the Windows installer and update package (above). `-NoGoogleDrive`
  for a test build, `-Version` and `-Output` for another version or folder.
- **`try-installer.ps1`** installs an older build, updates it to a newer one, starts it offline and
  uninstalls it, checking the Start menu and the ledger at each step. It uses the real
  `%LOCALAPPDATA%\Saldo`, so it **only runs on GitHub Actions**
  (`.github/workflows/windows-installer.yml`, on a pull request that touches the installer).
- **To try an update by hand**: set `SALDO_UPDATE_FEED` to a folder that holds a newer
  `dist/windows/release`, and start the installed Saldo.
