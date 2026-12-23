# Saldo

A personal finance tracker (income, expenses, an emergency fund and investment portfolios)
replacing Joshua's Excel sheet, for **Windows and Android**.

**Stack:** C# / .NET 10, Avalonia 12 (one UI for Windows and Android; WPF retired in 0.3.0)
with CommunityToolkit.Mvvm, EF Core + SQLite, xUnit.

**Read these when the task touches them:**

- [docs/screens.md](docs/screens.md): how every page looks and behaves. **Read the page's
  section before changing a view**, and update it in the same change.
- [docs/plans.md](docs/plans.md): the road to 1.0.0. It covers Avalonia and Android, cloud sync
  and encryption, CSV import and export, open source and the licence, stores, updates, bug
  reports and donations, and what a bank link would take.
- [docs/google-play.md](docs/google-play.md): getting Saldo onto Google Play: what is decided, the steps left, the forms and the listing.
- `website/`: the home page and privacy policy that Google sign-in needs, online at `https://saldo.joshuascomputerhulp.nl`
  since 2026-12-23 (steps, also for changing them:
  [docs/google-drive-setup.md](docs/google-drive-setup.md), step 7). **When what Saldo sends over the
  internet or keeps changes, change `website/privacy.html` in the same change.**
- [tools/ui-testing.md](tools/ui-testing.md): driving the running app to check a UI change.
  **Read it before any UI check.**
- `docs/feedback-<date>.md` and `docs/patch-notes-<version>.md`: each feedback round, and what
  each version changed.

---

## What Saldo is, and why

*The project's purpose. When a decision here changes, change it here and add a line to "How the
vision has moved".*

### The product

**A personal finance tracker for one household, not accounting software.** In Dutch terms it is
a *huishoudboekje*, not *boekhoudsoftware*. Business accounting (QuickBooks, Xero, Moneybird,
e-Boekhouden) is a different market with a different problem. **Never position Saldo against it**,
nor use words that invite the comparison. That is why the working title "Bookkeeping" became
**Saldo** ("balance" in Dutch and many other languages) on 2026-11-05.

**Its real competitor is the bank's own app**: free, no setup, no typing, already installed and
trusted. For "what did I spend last month?" the bank has won. **Saldo is for what a bank cannot
do because it is a bank.** These are Joshua's own reasons for building it, and so the
requirements:

1. **One bank only.** A bank sees its own accounts. Saldo combines **all accounts' spending in one
   ledger**, plus investments and pensions held anywhere.
2. **Fixed categories, no questions.** Saldo has the user's own categories and subcategories, a
   **pivot of categories against time**, filtering, and **text search** (0.5.0: in Analytics,
   narrowing every figure, and carried into the Ledger's filter).
3. **Rigid periods.** Saldo has day, week, month, year, lifetime and any custom range.
4. **No method.** A bank reports what happened. Saldo says what *should* be true:
   - an **emergency fund worked out by a stated rule**. No mainstream app was found doing this,
     which makes it Saldo's most distinctive feature.
   - for portfolios, **paid in against worth**, the past growth rate and three futures.

### Principles

- **One ledger, one currency, no accounts, until 1.0.0.** The user checks balances in their bank
  app; Saldo answers how they spend *across all of them together*, and a single ledger is that
  answer. **Multiple accounts may be argued for after 1.0.0.** Until then, develop as if there
  will never be any: no design bends towards them, and if they come, big changes are accepted then
  (Joshua, 2026-11-16). **One main currency**, written
  however the user likes: every figure is in it. An entry or valuation may be *given* in another and is
  converted when saved (2026-12-22).
- **Manual entry is first-class.** For 1.0.0: **CSV import, only together with CSV export.** Saldo
  must never hold data it cannot give back. **A direct bank link is always optional** if it ever
  comes: after 1.0.0, perhaps a 2.0.0, perhaps never if too hard. What it takes is in
  [docs/plans.md](docs/plans.md).
- **The user's data stays theirs.** It lives on the device. **Cloud sync (in 1.0.0) goes only
  through storage the user owns**: their Google Drive, or their own server. **Saldo never runs a
  server that holds anyone's data.** **What leaves the device is encrypted first**, with a key
  from a passphrase only the user knows, so the storage can never read it (Joshua, 2026-11-16).
- **Usable by anyone, anywhere.** Currency, symbol position, separators (typed as well as shown),
  date format, first day of week, theme and language are **settings, not assumptions**. Each part
  can be set on its own (euro amounts with ISO dates); the Windows region is the starting point.
- **Accessibility and correct money handling matter because they are right.** Colour never
  carries meaning alone.

### What kind of project it is

- **Not a business, never sold** (Joshua). Saldo is the app Joshua wants, shared because there is
  no reason not to. **Success is one other person being glad it exists.** No growth metrics, no
  funnel. Free: no subscription, no paid tier, no trial. **Donations: still open.**
- **Little or no running cost.** That is why there is **no iPhone version** (Apple's developer
  programme is a yearly fee) and why sync uses the user's own storage. Weigh any choice that
  costs money (signing, stores, services) against this.
- **It will be open source**, free for anyone to use and change. Anyone using the code must
  **keep the credit to Joshua** (always the full name, Joshua van Saarloos Vinkhuyzen), and share the code of a version they hand out: **GPL 3.0**
  (Joshua, 2026-12-22; [docs/plans.md](docs/plans.md)). **A new package must fit the GPL 3.0** (MIT,
  Apache-2.0 and BSD do): run `python tools/notices.py` after adding or updating one.
  The project **says plainly that it was built with Claude Code**. **The public repository started fresh at 1.0.0, without the development history**,
  which is in the private `OLD--Saldo-History` (Joshua, 2026-12-23). **Never push anything from there here**: it
  holds private notes. **Everything written here is public**: no private details of anyone, nor
  anything from a real ledger.
- **Scope discipline is a feature.** There is no pressure to match YNAB or Monarch. Ideas go under
  "Ideas, not committed" and are not built without asking.
- **Rapid prototyping over brainstorming** (Joshua, 2026-11-08). Build it, review it running,
  refine after. Design talk that could be a prototype should be the prototype.
- **Released in rounds.** A version goes to Joshua and friends as one exe. Their feedback goes
  into `docs/feedback-<date>.md`, and the next version answers it, with patch notes.

### 1.0.0, and after

**1.0.0 = Windows and Android, with every feature Joshua will definitely use, cloud sync
included** (2026-11-16). **Languages in 1.0.0: twelve** (2026-12-22; see Language). **What comes after
1.0.0 is for other people**: multiple accounts, a bank link, platforms beyond Windows and
Android, and more languages.

The road to it (detail in [docs/plans.md](docs/plans.md)):

1. **0.1.0 and 0.2.0:** WPF on Windows, refined round by round.
2. **ViewModel tests**: the safety net for the UI move, and why the view models live in
   `Saldo.Presentation`. **Done in 0.3.0.**
3. **One Avalonia UI for Windows and Android, with WPF retired. Done in 0.3.0**, after the speed
   test: with a drawn pivot Avalonia was about three times faster than WPF on Analytics, so WPF
   did not stay for Windows (results in [docs/plans.md](docs/plans.md)).
4. **Debt tracking. Done in 0.3.0** (planned for 0.4.0; Joshua moved it into 0.3.0 on 2026-11-18).
5. **0.4.0: polish on both platforms**, and the first Android build handed out (Joshua,
   2026-11-20). No new features.
6. **0.5.0: every feature left for 1.0.0**, cloud sync and CSV import and export among them
   (Joshua, 2026-11-20).
7. **0.6.0: another round of testing and bug fixing.**
8. **Then getting ready for the 1.0.0 release** (open source, stores, licence;
   [docs/plans.md](docs/plans.md)).

### How the vision has moved

So a future session does not bring back an earlier idea by mistake:

- **"First commercial software product" → "not a business"** (2026-11-05).
- **"Functionality first, visuals later" → a deliberate look early on.** Three directions were
  explored and "Soft Cards" chosen, with three themes.
- **Design on paper first → prototype first** (2026-11-08).
- **Emergency fund: "advice, never a goal" → set against what is saved** (2026-11-15). What is
  saved is a guess from the running total, with a starting balance. Still no accounts, and the
  user is never asked for balances.
- **"Every asset" was open → Pension built in, holdings, and debt tracked (0.3.0).** Saldo is
  edging from "how do I spend" to "where do I stand".
- **"Linux first, then mobile" → Windows first, then Android; everything else after 1.0.0**
  (2026-11-16).
- **"Strictly local" → cloud sync in 1.0.0**, through the user's own storage, encrypted before
  upload (2026-11-16).
- **"No accounts, no bank link, ever" → not before 1.0.0** (2026-11-16).
- **"Public release" as the last phase → handed to friends from 0.1.0.** Open source decided
  (2026-11-16).
- **UI language "later" → English and Dutch done, then Indonesian** (2026-11-16) **→ twelve
  languages in 1.0.0**, translated by Claude and put right through feedback (2026-12-22).
- **"The user is never asked for balances" → the user may tell Saldo one, as a balance check**
  (2026-11-24): "on this date all my money together is € X". The running total counts on from
  there, so a forgotten entry can be put right without guessing it. Saldo still never asks, and
  there are still no accounts.
- **"Not multi-currency" → one main currency, with entries in any** (Joshua, 2026-12-22): what was
  paid abroad is converted at that day's rate and the original kept below it. Share prices stay on
  hold.
- **"One total across all accounts, never per account" → a balance check may name its places**
  (2026-12-22), each with a currency. Entries still belong to none.
- **The one-off threshold: "agreed in principle" (2026-11-09) → not before 1.0.0**
  (2026-11-23). One-offs are marked by hand; users are trusted to do it.
- **The font: Segoe UI (WPF) → Manrope (2026-11-17) → Open Sans (2026-11-21)**, the same on
  Windows and Android. Manrope was too geometric for Soft Cards; Open Sans is close to Segoe UI
  Variable's softness and can ship with the app.

### Open questions about direction

- **How far "where do I stand" goes**: debt is tracked (0.3.0) and its repayments count in the
  emergency fund's average month; whether what is owed should ever be set against what is saved
  is still open (it is not, on purpose).

---

## Status — version 1.0.0

**1.0.0 is the first public version** (released 2026-12-23): [docs/patch-notes-1.0.0.md](docs/patch-notes-1.0.0.md).
Code, downloads and bug reports are in one public repository,
[JoshuaVinkhuyzen/Saldo](https://github.com/JoshuaVinkhuyzen/Saldo): the old Saldo-releases, renamed, so 0.5.0
and 0.6.0 still find updates through GitHub's redirect. **Never make another repository called
Saldo-releases**: that would break it. How to publish a version: tools/README.md. Its golden
database is in. **Next:** Google Play ([docs/google-play.md](docs/google-play.md)).

### Version 0.5.0

**0.5.0 is released** (2026-11-26): every feature left for 1.0.0, and **the first version Joshua
uses with his real data**. What it changed is in
[docs/patch-notes-0.5.0.md](docs/patch-notes-0.5.0.md): sync between devices and an encrypted
backup through the user's own Google Drive, export and import (CSV and Excel), balance checks,
text search in Analytics, a check for updates, the Data tab, first day of week, landscape,
Ctrl+N/Ctrl+F, and the polish. Downloads (the Windows zip and the APK) are GitHub Releases of
the public repository (then called Saldo-releases),
which the update check reads: **[v0.5.0](https://github.com/JoshuaVinkhuyzen/Saldo/releases/tag/v0.5.0)
was published on 2026-11-27** with `Saldo-0.5.0-win-x64.zip` and `Saldo-0.5.0.apk`, the APK signed
with the release key (checked with `apksigner`: SHA-256 `f2a22356…75ba`), and Saldo's own
`UpdateChecker` against it said "0.5.0 is available" as 0.4.0 and "newest" as 0.5.0. **0.4.0 has
no update check**, so its users need the link once. **The release gate passed** on a read-only copy of Joshua's real
database (2026-11-26; in 0.3.0/0.4.0's shape: 14 settings, 14 categories, 5 subcategories, no
entries yet): through the three new migrations, no difference in any table, row or value. An
older ledger of 935 entries, in 0.1.0's shape, also came through all six with no difference but
0.1.0's unused "Uncategorized".

**Inside the Claude desktop app, `%LOCALAPPDATA%` is not the real one** (found 2026-11-26): the
app is packaged, and what its sessions run sees `C:\Users\Joshua\AppData\Local\Packages\
Claude_pzs8sxrjxfjjc\LocalCache\Local` in its place. So:
- **Joshua's real `%LOCALAPPDATA%\Saldo` can't be read from a session**, only from an ordinary
  terminal (the release gate's copy step: `dist/release-gate/copy-real-db.py`, run in Joshua's
  terminal; the rest runs on the copy on `D:`). The `Saldo` folder a session sees is the app's
  own, not Joshua's.
- **The Android SDK lives in the app's folder**: outside the app it is at
  `C:\Users\Joshua\AppData\Local\Packages\Claude_pzs8sxrjxfjjc\LocalCache\Local\Android\Sdk`,
  so a build in an ordinary terminal needs `-p:AndroidSdkDirectory=` that path.
- **The build's "signed with the release key" can be wrong**: an incremental build that reuses
  a debug-signed APK says it anyway. Delete `src/Saldo.Android/bin/Release` and `obj/Release`
  first, and check the APK with `apksigner verify --print-certs` before handing it out.

- `dotnet build`: 0 warnings, Android Release too. `dotnet test`: **1362 passed** (829 Core, 533
  view models), the golden databases of 0.1.0–0.4.0 among them (2026-11-26).
- **Feedback on 0.5.0** goes into [docs/feedback-2026-11-27.md](docs/feedback-2026-11-27.md),
  to be answered by 0.6.0.

### From 0.5.0 on: Joshua's real data (Joshua, 2026-11-26)

**Joshua live-tests Saldo with his real data from 0.5.0 on. No later version may corrupt, lose or
fail to open a database made by any earlier version**; where the shape changes, the new version
updates the old database itself. So every version from here:

- **Migrations stay append-only**, and each one keeps every stored value (or lists itself, with
  a reason, in `InventoryComparison.IntendedChanges`).
- **The golden databases** (0.1.0 to 1.0.0, and each release's own at its
  release) must come through `GoldenDatabaseTests` value for value. **No branch merges while it
  fails.**
- **No update without a checked backup** (`BackUpBeforeUpdateAsync`), and retries never prune
  the copy from before the update.
- **Before every release, the release gate** (tools/README.md) on a fresh read-only copy of
  Joshua's real database, with his OK each time. Any difference stops the release.
- **Never run a session's build on `%LOCALAPPDATA%\Saldo`.** The first start on real data is
  Joshua's.

### Before 0.5.0

0.1.0 went to Joshua and friends on 2026-11-11. 0.2.0 (2026-11-13) answered the feedback on it:
see [docs/feedback-2026-11-11.md](docs/feedback-2026-11-11.md), with a table of what became of
each item, and [docs/patch-notes-0.2.0.md](docs/patch-notes-0.2.0.md). 0.3.0 (2026-11-18) moved
Saldo to Avalonia, on Windows and Android, and added debt tracking, a starting balance, a
savings rate and the emergency fund set against what is saved
([docs/patch-notes-0.3.0.md](docs/patch-notes-0.3.0.md)).

**0.4.0 is finished** (2026-11-21): a polish release, and the first with an Android app to hand
out. It answers the feedback on 0.3.0
([docs/feedback-2026-11-20.md](docs/feedback-2026-11-20.md)). What it changed is in
[docs/patch-notes-0.4.0.md](docs/patch-notes-0.4.0.md):

- Open Sans in place of Manrope, the same on both platforms
- an app icon: the sidebar's S badge
- the currency on every amount in Analytics
- sliders that follow the thumb
- the bugs found by checking 0.3.0 on Windows and the emulator
- the Android head made fit to hand out: Back, the keyboard, portrait, sharing, start-up time
- every page laid out for a phone

**0.4.0 changes nothing in the database** (no migration). **Feedback on 0.4.0** goes into a new
`docs/feedback-<date>.md`.

| Area | State |
|---|---|
| Ledger | Entries with date, amount, type, category, subcategory, description, one-off and opening-balance flags. Day/Week/Month/Year/Lifetime/Custom, sortable signed amounts, click-to-filter, a filter dialog, a running total that starts from an optional starting balance. |
| Analytics | A pivot of categories × time that fits its window, subcategory drill-down, drill-through to the Ledger; cash flow, donuts and per-category charts, all driven by Year and Group by. |
| Emergency fund | An average month of the last 12 × months of coverage (1–24), one-offs switchable, breakdown and month-by-month bars, set against a guess of what is saved (the running total as of today): months covered, a bar, what is to go, and when the target is reached at this pace; an optional savings rate shows what a year earns. |
| Investments | Investment / Pension / Both; holdings; paid in, worth, gain, past growth; three projected futures. |
| Debt | All debts / one; owed now, repaid, cost so far, payoff month; what is owed falling, with an estimate and "paying more"; balance updates. Repayments are Ledger expenses. |
| Settings | General (theme, language, currency, formats, backups), Categories (incl. archive/restore), Help. |
| Safety net | A log, a last-resort fault handler, one Saldo per data folder, daily and pre-update backups, an integrity check, a recovery screen. |
| Look and language | Light, Dark (true black), Midnight; twelve languages, switched live. |
| First run | A six-step setup (one step, the starting balance, can be skipped) and a short guide on each page's first visit. |

- `dotnet build`: 0 warnings, Android Release too. `dotnet test`: **744 passed** (387 on Core,
  in parallel; 357 on the view models, the language files and flags, and the built-in
  categories) (2026-11-21).
- Branch `main`, public repo
  [JoshuaVinkhuyzen/Saldo](https://github.com/JoshuaVinkhuyzen/Saldo), at `D:\Programing\Projects\Saldo`
  (the old `D:\Programing\Saldo` holds the private history: never push from it here).
- SDK 10.0.403, `dotnet-ef` 10.0.10.
- `SQLitePCLRaw.lib.e_sqlite3` is **pinned to 3.50.3 on purpose**. Don't let it fall back to the
  2.1.x that EF Core would pull in. (It ships Android builds.)

---

## Commands

```
dotnet tool restore
dotnet build
dotnet test
dotnet run --project src/Saldo.Desktop       # Saldo on Windows
dotnet build src/Saldo.Android -c Release    # the Android app (an .apk in bin/Release)
```

**Android** needs the .NET Android workload (`dotnet workload install android`) and the Android
SDK in `%LOCALAPPDATA%\Android\Sdk`, which `Saldo.Android.csproj` points at (installed
2026-11-17, with an emulator called `SaldoTest`). Use a **Release** build on the emulator: a
Debug build leaves its assemblies out of the APK for fast deployment and crashes when installed
by hand. How to drive it is in [tools/ui-testing.md](tools/ui-testing.md).

**`SALDO_DATA_DIR`** points Saldo, the seed and the inspect tool at a folder other than
`%LOCALAPPDATA%\Saldo`. **Set it for every test run.** The seed **wipes that folder's
database** (see `tools/README.md`):

```
set SALDO_DATA_DIR=C:\Temp\saldo-test
cd tools
dotnet run seed.cs
dotnet run inspect.cs
```

Add a migration:

```
dotnet tool run dotnet-ef migrations add <Name> --project src/Saldo.Core --startup-project src/Saldo.Core
```

After changing any English text, run `python tools/strings.py` (see Language).

**Stop the app before building.** A running `Saldo` locks `Saldo.Core.dll`, and the build fails
with MSB3027.

---

## Layout

- **`src/Saldo.Core`**: **no UI framework reference, ever.** It is what made the move from WPF to
  Avalonia affordable.
  - `Entities/`: `Entry`, `Category`, `Subcategory` (with a debt's `YearlyRate`), `Sync`
    (`SyncState`, `SyncRow`, `SyncDevice`, `SyncConflict`: sync's local bookkeeping),
    `PortfolioValuation` (per holding; also a debt's balance update), `StartingBalance` (one per
    ledger), `BalanceCheck` (one per day, 0.5.0), `AppSetting`; `ISyncable` and `DeletedRecord`
  - `Data/`: `SaldoDbContext` (stamps ids and change times in `SaveChanges`), `AppPathsOptions`,
    `EntryQueries.CashFlow()`
  - `Updates/` (0.5.0): `UpdateSource` (the releases repository), `UpdateChecker`, `ReleaseVersion`
  - `Feedback/` (0.6.0): `IssueLink` (Report a bug's prefilled GitHub issue) and `BugReport`;
    `BugReportSender` (posts to the relay; `ReportRelay.Address`, `SALDO_REPORT_URL`) and
    `BugReporting` (sends, or keeps an offline report in the data folder's `Reports/` to send later);
    `OneDriveVote` ("Ask for OneDrive")
  - `Analytics/` (`RunningTotal`: the one place the running total is added up, 0.5.0),
    `Formatting/` (`FormatSettings`, `IValueFormatter`, `Currencies`), `Services/`
    (entries, categories, emergency fund with `SavingsProjector`, the starting balance, balance
    checks, investments, debts with `DebtProjector`, settings, backups)
  - `Transfer/` (0.5.0): export and import. `SaldoExport` (the zip, both ways), `Csv`,
    `SheetReader` (CSV and Excel through ExcelDataReader), `ColumnMapping`/`ColumnGuess` and the
    column readers (`DateReader`, `AmountReader`, `DirectionReader`), `SpreadsheetImport`,
    `Incoming*` (a file read but not yet compared), `ImportPlan`, `ImportService` (plan, apply,
    undo, recent, forget)
  - `Cloud/` (0.5.0): `ICloudStorage` (list, read, write, delete) with `FolderCloudStorage` and
    `Google/GoogleDriveStorage`; `ICloudConnector`; `CloudKey` and `CloudCipher` (the encryption);
    `SecretStore` over a platform `ISecretProtector`; `CloudBackupService`; `CloudState`;
    `Google/GoogleLoopbackAuthorizer` and `GoogleClient`
  - `Rates/` (after 0.6.0): `IExchangeRates`, `EcbExchangeRates` (fetches and keeps the European
    Central Bank's file), `RateTable` (reads it)
  - `Cloud/Sync/` (0.5.0): `SyncService` (one sync, the first-sync choice, put back, dismiss),
    `SyncMerge` (pure: row by row, the clash rules), `VersionVector`, `SyncVersion`, `SyncLedger`
    (the database read into versions and a merged state written back), `SyncFile` (the file in
    the cloud, `SyncLocalState`)
  - `Money`, `TextQuery` (what a search box matches, 0.5.0), `Weeks` (a week's start, span and
    number from any first day), `YearlyRate` (a yearly rate compounding monthly, shared by every
    balance with a rate),
    `UserErrorException`, `Background.Hop()`, `Diagnostics/` (`ILog`, `FileLog`)
- **`src/Saldo.Presentation`**: what every screen shows and does, with no UI framework. It is
  plain `net10.0`, references Core and CommunityToolkit.Mvvm, and **must never reference a UI
  framework**. `Saldo.UI` (Avalonia) draws it; the tests drive it with no window.
  - `ViewModels/` (pages derive from `PageViewModel`; Settings is split into partials such as
    `SettingsViewModel.Data.cs`, the Your data card, and `SettingsViewModel.Backups.cs`, the Data
    tab's one Back up now and one Restore; `ImportViewModel` is the import dialog),
    `Messages/`
  - `Localization/` (`Loc`, `Strings.nl.json`)
  - `Services/` (`IDialogService`, `IPlatformService`, `IThemeService`, `Errors`, `Debouncer`,
    `BulkObservableCollection`, `Guides`, `StartupState`, `CloudBackupTimer`, `CloudSyncTimer`)
  - `Charts/` (`DonutSlice`, `GrowthChartData`, `GrowthScenario`)
  - Namespaces are `Saldo.Presentation.*`; XAML reaches them as
    `xmlns:vm="using:Saldo.Presentation.ViewModels"`.
- **`src/Saldo.Presentation/Startup`**: what starting Saldo does on every platform:
  `SaldoServices` (the data folder, `SALDO_DATA_DIR`, every service and view
  model), `SaldoStartup` (back up and migrate or recover; apply theme, language and formats;
  tidy up), `InstanceLock`. **`Diagnostics/SpeedTest`** times the heaviest screens
  (`SALDO_SPEEDTEST`; see [tools/ui-testing.md](tools/ui-testing.md)).
- **`src/Saldo.UI`** (Avalonia 12): the views, controls, themes and platform services every head
  shares. Plain `net10.0`, compiled bindings (every view has an `x:DataType`).
  - `App.axaml(.cs)`: startup, given a `SaldoHead` by the platform
  - `Themes/` (`Colors.Light|Dark|Midnight.axaml` under theme variants, `Shapes.axaml`,
    `Flags.axaml` from `tools/flags.py`, `Saldo.axaml` styles, picked by class: `Classes="Card"`)
  - `Localization/T.cs` (the `{l:T ...}` markup), `Converters/`, `Formatting/UiFormat`
  - `Services/` (`DialogService` shows dialogs as overlays, `ThemeService`, `PlatformFiles`
    picks files through `StorageProvider`, `SpeedTestHost`)
  - `Controls/`: drawn: `PivotTable`, `BarChart`, `DonutChart`, `CurveChart`, `GrowthChart` and
    `DebtChart` (both on `TimeChart`: axes, today, the hover readout), `FundCharts` (share bar,
    month bars, fill bars, the coverage bar), `FlagIcon`; built: `DateBox`,
    `MonthCalendar` (Saldo's own: names in the interface language), `PeriodPicker`,
    `CurrencyPicker`, `SplitFlapText`, `DialogLayer`, `KeyboardRoom` (everything ends above a
    phone's keyboard: page, dialogs and popups),
    `GuideOverlay`, `CardRow` (cards side by side, stacked when narrow), `FairRow` (the phone's
    bottom bar), `PageHost` (the page on screen, fading in); `Icon` and `Icons` (drawn icons);
    attached: `Guide.Key`, `Paint.Fill`, `TouchDrag.Kind` (a finger's sideways drag on a slider or a
    chart stays there instead of becoming the page's scroll; set in `Saldo.axaml`); `Motion` (off with the system's animations);
    `FirstField` (a dialog's first field takes the focus, except on a touch screen)
  - `Assets/Fonts`: Open Sans Regular, SemiBold and Bold, with its licence; `Assets/Saldo.ico`, the
    window's and the exe's icon (`tools/icon.py`)
  - `Views/` (`ShellView` is the one view; a desktop puts it in `MainWindow`), `Views/Dialogs/`
- **`src/Saldo.Desktop`**: the Windows head (`Program`, `DesktopHead`, `PlatformService`,
  `DpapiProtector`, `SelfUpdate`).
- **`src/GoogleOAuth.targets`**: builds the Google OAuth client into each head from the gitignored
  `src/GoogleOAuth.props` (see `GoogleOAuth.props.example` and
  [docs/google-drive-setup.md](docs/google-drive-setup.md)).
- **`src/Saldo.Android`**: the Android head (`MainApplication` settles the data folder in the
  app's own storage, `MainActivity` (portrait until the user chooses; paints the navigation bar
  from the theme), `Rotation` (applies Settings → Screen, 0.5.0), `AndroidHead`,
  `PlatformService` (shares files through the share sheet), `SharedFiles` (the
  `FileProvider` that lets another app read a shared file), `Resources/` (the start-up screen,
  the adaptive icon `mipmap-anydpi-v26/saldo_icon`), `KeystoreProtector`, `PlayServicesAuthorizer`
  (Google sign-in from the phone's accounts)). Application id `app.saldo`, a placeholder
  until a store decides it; `SharedFiles.Authority` repeats it. The one permission it asks for
  is INTERNET (`MainApplication`), for the check for updates, exchange rates and Google Drive. **SQLite's Android library comes from
  the pinned `SQLitePCLRaw.lib.e_sqlite3` 3.50.3**: the project excludes the old
  `lib.e_sqlite3.android` package that Microsoft.Data.Sqlite's bundle would bring.
- **`src/Saldo.Core.Tests`**: xUnit against real SQLite files in temp folders
  (`SqliteTestDatabase`, with a settable clock).
- **`src/Saldo.Presentation.Tests`**: the view models with the real services, Core.Tests'
  `TestSupport` compiled in by link, and fakes for the platform (`FakeDialogService` says what
  the user answers and records what was asked). Derive from `ViewModelTest`; `Until.TrueAsync`
  waits out a debounce. **These tests do not run in parallel** (known problem 5).
- **`tools/`**: `seed.cs` (`--large` for about five thousand entries), `inspect.cs`, `strings.py`
  (translatable texts and gaps), `flags.py` (writes `Saldo.UI/Themes/Flags.axaml`), `icon.py`
  (writes the app icon: `Saldo.ico` and Android's icon drawables), `notices.py`
  (writes `THIRD-PARTY-NOTICES.txt`), `version.py` (checks that the version went up), `ui.ps1` (drives the running app).

---

## Packaging

**Windows: an installer that keeps itself up to date** (Joshua, 2026-12-22, in place of the loose
exe up to 0.6.0), made with Velopack (MIT, free):

```
pwsh tools/installer/pack-windows.ps1
```

It makes `dist/windows/release` (gitignored): everything in it goes on the GitHub release with the
APK (steps in tools/README.md, "How to publish a release").

- **The program and the ledger are in different folders**: `%LOCALAPPDATA%\JoshuaVinkhuyzen.Saldo`
  and `%LOCALAPPDATA%\Saldo`. Velopack **removes its folder when uninstalling**, so **the package
  id must never be "Saldo"**, and never change at all: an installed Saldo only follows its own id.
  Uninstalling leaves the ledger.
- **The loose exe and the installed one share the ledger**, so moving over is only installing.
  The old exe can then be deleted.
- **No administrator rights**, a Start menu entry, nothing on the desktop.
- **Updates** (`Desktop/SelfUpdate`, behind `IUpdateInstaller`): downloaded in the background after
  start, installed at the next start **before the ledger is opened and holding the instance lock**,
  or on Restart now. Never on Velopack's own auto-apply: a second start could then close a Saldo
  that is still running. A failed one is not retried until the start after.
- **Unsigned**, so SmartScreen warns when the installer is first run.
- **Separate files, not a single exe**, so an update carries only what changed. **Keep
  `PublishReadyToRun`**: it halves start-up. The graphics libraries' native debug symbols are left
  out by `Saldo.Desktop.csproj`.
- **Checked on a real Windows by GitHub Actions** (`windows-installer.yml`): install, update, a
  second start, offline, uninstall, and the ledger compared row by row.
- **Android:** `dotnet build src/Saldo.Android -c Release` makes a **69 MB APK**
  (`bin/Release/net10.0-android/app.saldo-Signed.apk`). **Every assembly is compiled ahead of
  time** (`AndroidEnableProfiledAot` false, 0.4.0): it halves start-up on the emulator (first
  frame 2.5 s against 4.9 s) for 27 MB more. Whether a version hands one out is decided per round.
- **The release key** (0.4.0). Android installs an update only over an app signed with the same
  key, so **every APK handed out is signed with Saldo's own key, from the first one on**. Lose it
  and nobody can update: they would have to uninstall, and lose their data with it. The key is
  never in the repository, and never made or seen by Claude. Joshua makes it once, with the JDK's
  `keytool`, in PowerShell (it asks for a password and a name; the folder must exist first):

  ```powershell
  & "C:\Program Files\Zulu\zulu-21\bin\keytool.exe" -genkeypair -v -storetype PKCS12 -keystore "$env:USERPROFILE\Documents\Saldo keys\saldo-release.keystore" -alias saldo -keyalg RSA -keysize 4096 -validity 36500
  ```

  - **Keep the file and its password** outside the repo (`Documents\Saldo keys`), **with a
    copy somewhere else** (a USB stick, a password manager), since there is no second key.
  - To sign, set `SALDO_KEYSTORE` to the file and `SALDO_KEY_PASSWORD` to its password (and
    `SALDO_KEY_ALIAS` if it is not `saldo`) before `dotnet build src/Saldo.Android -c Release`;
    or name the file in `src/Saldo.Android/Signing.props` (gitignored; `SaldoKeyStore`,
    `SaldoKeyAlias`, `SaldoKeyPass` as `env:NAME` or `file:PATH`).
  - The build says which key it used. **Without one it falls back to the debug key**: fine for
    the emulator, not for handing out. A keystore named but missing stops the build.
  - **Building the APK to hand out, step by step** (learnt the hard way on 2026-11-26/27):
    1. **Joshua builds it, not a session**: only he has the password. A session clears the
       way (step 2), gives him the command (step 3) and checks the result (step 4).
    2. **Delete `src/Saldo.Android/bin/Release` and `src/Saldo.Android/obj/Release` first.** An
       incremental build reuses whatever APK is there and still prints "signed with the release
       key": after a debug-signed build it hands back that debug-signed APK, and after a failed
       signing it hands back the broken half-signed one (`apksigner`: "Missing
       META-INF/MANIFEST.MF") and calls it a success in seconds. A real signing build takes
       minutes.
    3. **Run it in an ordinary PowerShell window, outside the Claude app**, and name the SDK:
       inside the app `%LOCALAPPDATA%` is the app's own folder (Status above), so the SDK a
       session installed is not where an outside build looks (`XA5300: The Android SDK directory
       could not be found`). Don't use `-t:Rebuild`. The password is read without echo and
       cleared after:

       ```powershell
       $env:SALDO_KEYSTORE = "$env:USERPROFILE\Documents\Saldo keys\saldo-release.keystore"; $env:SALDO_KEY_PASSWORD = [Runtime.InteropServices.Marshal]::PtrToStringBSTR([Runtime.InteropServices.Marshal]::SecureStringToBSTR((Read-Host "Keystore password" -AsSecureString))); dotnet build D:\Programing\Projects\Saldo\src\Saldo.Android -c Release -nodeReuse:false "-p:AndroidSdkDirectory=C:\Users\Joshua\AppData\Local\Packages\Claude_pzs8sxrjxfjjc\LocalCache\Local\Android\Sdk"; Remove-Item Env:SALDO_KEY_PASSWORD
       ```

       `MSB6006: "java.exe" exited with code 2` at `_Sign` is a wrong password (or alias).
       `keytool -list -keystore <file>` checks the password without building; the key's alias
       is `saldo`.
    4. **Check the APK before handing it out**, from a session: `apksigner verify --verbose
       --print-certs` (in the SDK's `build-tools`) on `bin/Release/net10.0-android/app.saldo-Signed.apk`.
       It must verify, and its certificate's SHA-256 must be the release key's,
       **`F2:A2:23:56:88:A1:96:B6:32:69:C7:07:1E:71:16:22:C8:E7:29:2B:7D:BE:31:EE:61:16:7D:41:9E:69:75:BA`**
       (CN is not "Android Debug"). Then rename it `Saldo-<version>.apk`.
- For each version handed out, write patch notes in `docs/` from `CHANGELOG.md` (tools/README.md).
  Its number is already there (Versions, below).

---

## Versions

**Every merge that changes the app raises its version** (Joshua, 2026-12-23), one step from main's:

| Step | For |
|---|---|
| **0.0.1** | something minor: a small bug fix, a text, a translation |
| **0.1.0** | a bigger change to a feature, or a new one |
| **1.0.0** | a redesign that changes how users interact with Saldo |

- **In the same pull request**: `SaldoVersion` in **`src/Version.props`** (the one place; Windows and
  Android both take it, and Android's own number follows from it), and a section on top of
  **`CHANGELOG.md`**, `## 1.0.1 (2026-12-24)`, saying in a line or two what a user notices.
- **A step puts the numbers after it back to 0** (1.0.4 → 1.1.0). A pull request with several changes
  takes one step, the biggest.
- **Only docs, tests, tools, the website or the relay changed: no new version.** Anything else in `src/`
  counts, also when a user won't notice it (0.0.1).
- **Two pull requests with the same number** clash in `CHANGELOG.md`. Whichever merges second takes
  the next number after main's, its section above the other. Never settle that clash by joining them.
- **`python tools/version.py`** checks all this, on every pull request too (`version.yml`). **Don't merge while
  it fails.** It doesn't run again when main moves, so bring the branch up to date with main first.
- **A new version is not a release.** Publishing stays a step of its own, when Joshua asks
  (tools/README.md). Released versions may skip numbers; only they get a golden database.

---

## Data

`%LOCALAPPDATA%\Saldo\` (or `SALDO_DATA_DIR`) holds `saldo.db`, `Backups\` and
`Logs\saldo.log`. `*.db`, `*.db-wal` and `*.db-shm` are gitignored, all but the golden databases.

**Joshua's own records are still in Excel, so Joshua's database is test data. But 0.1.0 and
0.2.0 are on other people's machines:**

- **Migrations are append-only.** `MigrationTests` runs them over a 0.1-shaped database.
- **An update keeps what the user set.** Language, theme and formats are only taken from Windows
  when the database is new.
- **Never test on `%LOCALAPPDATA%\Saldo`.** For an upgrade test on a copy of real data, make a
  consistent copy with SQLite's backup API (`sqlite3.Connection.backup` in Python), opened
  read-only.

**Golden databases** (0.5.0): `src/Saldo.Core.Tests/Golden/` holds one small database per
released version (0.1.0–1.0.0; 0.5.0 made from `4793e0a`, with its import batches, sync
state and balance checks), **written by that version's own Core** in a throwaway worktree
whose default data folder is switched off (`tools/golden/make-golden.ps1`; never a released exe,
since 0.1.0 always opens `%LOCALAPPDATA%\Saldo`). Made-up data, every kind of row the version
could hold. `GoldenDatabaseTests` updates a copy of each and checks it **value for value**:
every table, row and stored value, the `Uid`s, each entry, sums per category and year, the
settings, and the pages' figures as of 2026-11-21 (pinned in `GoldenFigures`). **No branch
merges while it fails.** Its README says what each holds and how it was made.

- **A new release gets its fixture at its release**: a `#if V110` block in
  `tools/golden/MakeGolden.cs` for whatever the version brought, `make-golden.ps1`, then the
  version in `GoldenDatabaseTests.Versions` and its figures in `GoldenFigures` (steps in the
  README). Every new migration needs a fixture row that exercises it.
- **A migration that changes or removes a stored value on purpose** lists itself in
  `InventoryComparison.IntendedChanges` (today only SyncIdentity's unused "Uncategorized").
  Anything else is a difference.

**The inventory** (`Saldo.Core/Safety`): `DatabaseInventory.Read` opens any version's database
read-only and reads every row with plain SQL; `InventoryComparison` sets two side by side;
`InventoryFigures` gives the figures from the rows (any version) and through today's services
(at this build's schema); `InventoryReport` prints them. **`tools/inventory.cs`** runs it
(`report <file>`, `compare <before> <after>`, `upgrade <copy>`, `--as-of`, `--values`); it refuses
`%LOCALAPPDATA%\Saldo`. It is the release gate's tool for a copy of real data (tools/README.md).

**No update without a good backup** (0.5.0): with a migration pending,
`BackupService.BackUpBeforeUpdateAsync` makes the `before-update` copy, opens it read-only, runs
`quick_check` and compares every table's row count with the data in use. A copy that fails is
deleted and older backups are kept. **`SaldoStartup` migrates only after that worked**;
otherwise nothing changes and the user is asked: Try again, or Close Saldo
([docs/screens.md](docs/screens.md)). A failing daily backup still only goes to the log and
Settings.

**A failing update** (EF Core 10, found 2026-11-21, `MigrationTransactionTests`): **each
migration runs in a transaction of its own**. One that fails is undone whole; the ones before
it stay applied. So a failure leaves the data between versions, never half a migration: this
version updates the rest at its next start (after a new checked backup), and the version it
came from can no longer open it; the before-update backup is the way back. **So retries never
prune it**: besides the newest three, the newest before-update backup of each schema (its last
migration) is kept (`BeforeUpdateRetentionTests`). Not yet tried: a
migration that rebuilds a table (SQLite's way of changing a column); try one that fails before
trusting it the same way.

**Import never changes data it can't give back** (data-safety rule 4, 0.5.0; Decisions →
Export and import says how):

- a preview before anything is saved (`ImportService.PlanAsync` writes nothing)
- **one import is one batch**, written in one transaction, recorded in `ImportBatches` and
  `ImportedRows` (migration `ImportBatches`, the only one of 0.5.0's wave 2): each row it added
  (table, Uid, its change stamp as imported) and each value it changed (a setting, a built-in's
  name or colour, with the value before)
- **Undo takes the batch back whole**: what it added goes (leaving `DeletedRecord`s, as any
  removal does), what it changed is put back, stamp and all; but a row changed since (its stamp
  differs), a category or subcategory something else now uses, and a setting changed since all
  stay. `ImportUndoTests` checks that an undone import leaves the inventory as it was, but for
  the `DeletedRecords` it adds.
- **nothing existing is overwritten**: a Uid the ledger has is skipped, a valuation on a day the
  holding has one is skipped, a starting balance the ledger has is kept; only the settings and
  the built-ins' names and colours change, and only when the user ticks "Use this file's
  settings too"
- **export → import gives back exactly what was exported**: `ExportImportRoundTripTests`, on a
  ledger made through the services and on every golden database once updated, compares every
  row by its Uid, value for value
- the batch tables are local bookkeeping: never exported, never synced, and **forgotten 30 days
  after the import** (`ForgetOldImportsAsync` at start-up), when Undo is no longer offered. The
  rows themselves stay.

**The encrypted backup to Google Drive** (0.5.0, `Core/Cloud/CloudBackupService`; the decisions
and the file format are in [docs/plans.md](docs/plans.md), "Cloud sync" and "Encryption"):

- **The snapshot is the local backups' own** (`SaveCopyAsync`'s `VACUUM INTO`, then `CheckAsync`),
  locked with the key from the user's passphrase (`CloudCipher`, AES-GCM), and put in a visible
  "Saldo" folder through `ICloudStorage`. **A failure never touches local data**; it is logged and
  kept in `Cloud/state.json` for Settings to say quietly.
- **A restore from the cloud goes through `IBackupService.RestoreAsync`**, like a local one.
- **Settings → Data** (0.5.0, feedback-2026-11-23 item 1) holds this device's backups and Google
  Drive in **one Backups card** with **one Back up now** (to both, this device only or Drive only,
  offered while Drive is connected; remembered as `Backups.Destination`, never exported) and
  **one Restore list** (both places, newest first, each marked). This device's backup is made
  first and stands whatever the cloud does. Drive's section is `CloudBackupCard`; sync's block
  goes at its foot. Your data (export and import) is the tab's second card.
- **Secrets live in `Keys/`** in the data folder (`SecretStore`), locked by DPAPI or the Android
  Keystore: the passphrase's key and Windows' refresh token. **Never in the database, the log or
  `state.json`.** The passphrase itself is never stored.
- **Android's own backup to Google is kept off** (Joshua, 2026-12-23; `Saldo.Android/Resources/xml`):
  it would hold the ledger without the passphrase. A direct move from phone to phone still takes it.
- **`SALDO_CLOUD_FOLDER`** swaps Google Drive for a folder: use it for every UI check (no Google
  account is ever signed in to by a session). On Android it is built in with
  `-p:SaldoTestCloudFolder=…` (docs/google-drive-setup.md).
- The tests run it end to end through the folder on the 0.4.0 golden database, and the inventory
  shows a restored database equals the one backed up (`CloudBackupFlowTests`).

**The user's own server** (after 0.6.0, `Core/Cloud/WebDav`; docs/plans.md, "Cloud sync"): WebDAV in
place of Google Drive, one at a time, with the same files, passphrase, backup and sync.
`WebDavConnector` finds the folder and tries it out; its sign-in is the secret `cloud-server`.
**An answer that isn't WebDAV's is "no connection", never an empty folder.** Tests run against
`FakeWebDavServer` (real HTTP on localhost) and the storage contract.

**Sync between devices** (0.5.0, `Core/Cloud/Sync`; the design and the file format are in
[docs/plans.md](docs/plans.md), "Cloud sync"):

- **Each device writes one file of its own**: its whole ledger, every row with a version vector,
  encrypted like a backup, through the same `ICloudStorage`, key and sign-in. Nothing of Drive's.
- **What changed here is found by hash** against `SyncRows` (the state at the last sync), so any
  path that writes is seen. Sync's own writes set `SaldoDbContext.ApplyingSync`: rows keep the
  stamps they came with, and removals are noted with the other device's time.
- **Never loses a change** (rule 5): a clash keeps the later change and the other in
  `SyncConflicts` (synced; Put back, Dismiss); a checked `before-sync` backup before a device's
  first sync; a wrong or changed passphrase, a newer Saldo elsewhere, a failed backup or no
  connection stop it **before anything here changes**; the merge is written in one transaction,
  committed before the upload.
- **Migration `Sync`** (the only one of wave 3): `SyncStates`, `SyncRows`, `SyncDevices`,
  `SyncConflicts`. Local bookkeeping: never exported. It changes no stored value.
- The device id is kept in `Keys/` too (`SyncService.DeviceSecretName`); a database that isn't
  the one the device last synced (restored, copied, another account) joins again under a new id.
- **Tests**: two data folders on one `FolderCloudStorage` (`SyncTestDevice`, `SyncTestCloud`);
  after every scenario both hold the same ledger value for value (`UidView`).

**Backups** (`BackupService`): `VACUUM INTO` after `PRAGMA quick_check`, named
`saldo_<UTC time>_<kind>.db`. How many of each kind are kept:

| Kind | When | Kept |
|---|---|---|
| daily | the first start of a day | 10 |
| before-update | a migration is pending | 3, and the newest of each schema |
| before-restore | before a restore | 3 |
| manual | Back up now | 5 |
| damaged | a file that could not be opened, set aside | 2 |
| before-sync | before a device's first sync, checked like before-update | 3 |
| before-currency | before converting to another main currency, checked too | 3 |

Restore sets the current data aside, closes every connection, copies the backup in and restarts
the app.

**One Saldo per data folder**, enforced by a named mutex on the folder's path. A second one
brings the first to the front and leaves.

---

## Decisions

**Money and dates**

- `decimal`, never `float`/`double`. `Entry.Amount` is always positive; `Type` gives the sign.
  Signed cash flow means income positive, expense negative; that is what the pivot shows.
- **Every amount is stored as whole cents**, rounded half away from zero (`Money.Round`; .NET's
  default banker's rounding disagreed with the formatter), and **at most `Money.Largest`**
  (€ 999.999.999.999,99). One unbounded amount in 0.1.0 took three pages down.
- **Amounts stay `TEXT` in SQLite on purpose** (review item D10). Integer cents would get in the
  way of currencies with three decimals or none.
- **Dates are `DateOnly`.** An entry's year must lie between 1900 and 2200. A future date is
  allowed, but the user is asked.
- **Everything is "as of today".** An entry or valuation dated ahead is kept, but not counted
  until its day.

**Currencies** (after 0.6.0; Joshua asked for it on 2026-12-22, the rules are the session's)

- **The main currency is `FormatSettings.ListedCurrency`** (`Format.CurrencyCode`, when its symbol is
  the listed one). **`Amount`/`Value` is always in it**, so no figure anywhere needs to know about
  rates. A symbol of the user's own has no rates, and then no currency can be picked.
- **What was given in another currency is kept beside it**: `OriginalAmount` and `OriginalCurrency`
  (`IConvertedAmount`; migration `OriginalCurrency`, which only adds empty columns) on entries,
  valuations, the starting balance and balance checks. Both null, or both set. Whatever changes an
  amount by hand must set or clear them (`SetOriginal`). Sync (file version 2) and export carry them.
- **Rates are the European Central Bank's** daily reference rates: one a day, about 16:00 on working
  days, 30 currencies since 1999, free to use with the source named. (So there is no choice of
  opening or closing rate.) A weekend uses Friday's. **One fixed public file is fetched, with no key,
  and nothing about the user or the ledger in the request.** Only when a rate is needed and the
  kept copy (`Rates/` in the data folder; never synced, exported or backed up) is too old. Offline,
  the kept copy answers. `SALDO_RATES_URL` points it elsewhere for a check.
- **Converted once, when saved.** Later rates never move a stored amount.
- **Another main currency** (`CurrencyChangeService`): every amount at its own day's rate, in one
  transaction after a checked `before-currency` backup; one missing or outdated rate and nothing
  changes. Changing back gives exactly the amounts there were, because a row given in the new
  currency takes its original back. **Known limits:** a rate typed by hand is not remembered, so an
  amount converted with one is worked out with the bank's after a change; a sync conflict put back
  from before a conversion is still in the old currency.

**Shape of the data**

- **Subcategory is optional and exactly one level deep.** It is not called "tag", because `Tag`
  used to mean Category in code.
- **Names are unique within a parent, compared without case.** A clash with an archived name says
  so.
- **Entries are soft-deleted, then removed for good 30 days later** (at startup). Categories and
  subcategories in use are archived, not deleted, and can be restored.
- **`Category.PortfolioCategory` (None/Investment/Pension/Debt) drives investment and debt logic.
  Never match on names.** Investment and Pension are the **portfolios**
  (`PortfolioCategoryExtensions.IsPortfolio`); Debt is not one, so a rule about "a portfolio"
  must not be written as `!= None`.
- **Investment, Pension and Debt are fixed, built-in categories** (2026-11-09; Debt 2026-11-18):
  - exactly one category per role, created if missing once the first-time setup has closed,
    before the first page loads (`BuiltInCategories.EnsureAsync`, from
    `MainViewModel.StartAsync`), so a new ledger gets them **in the language chosen in the
    setup**; an existing ledger's names are never touched
  - they can be renamed and recoloured, but not archived or deleted
  - no other category can take a role
  - brokers, funds, schemes and debts are their **subcategories**
  - the one place a name is matched is that seeding, which adopts an existing category called
    "Investment"/"Pension"/"Debt" (or the name in the ledger's language)
  - an existing ledger gets Debt on its first start with 0.3.0
- **No "Uncategorized".** A new ledger is offered starter categories instead.
- **An opening balance** (`Entry.IsOpeningBalance`; an expense on a portfolio holding) is money
  that was already there. It counts as **paid in** on Investments and is **left out of every
  cash-flow figure**. **Cash-flow queries go through `EntryQueries.CashFlow()`**; never write that
  filter by hand.
- **A starting balance** (`StartingBalance`, 0.3.0) is what the user had saved when they started:
  **neither income nor expense**, so not an `Entry`, and never through `CashFlow()`. It is the
  **running total's first amount** and counts **only there** (and so in the emergency fund's
  guess): not in Income, Expense or Left over, Analytics, the fund's average month, Investments
  or Debt. **One per ledger** (`IStartingBalanceService`), its own table so sync carries it (a
  `Uid`, a `ModifiedUtc`); zero or more, dated between 1900 and today (never ahead), changeable
  and removable. It joins the curve on its date; entries before that date still count. Not a
  row in the Ledger and no category. **Never confuse it with an opening balance**, which is the
  reverse: in Investments, out of the running total.
- **A balance check** (`BalanceCheck`, 0.5.0; Joshua, 2026-11-24) is the user telling Saldo "on
  this date all my money together is € X": one total, never per account. Saldo never asks for
  one. It works like a debt's balance update:
  - **the running total on that day is the check**, that day's entries included, and counts on
    from there; the latest check on or before a day decides it. Before the first check the
    running total is what it always was. So **an entry added later, dated on or before a check,
    shows before it and changes nothing from the check on**: a forgotten entry is never counted
    twice (chosen over a plain "+ € 120" correction, which would)
  - **neither income nor expense**, like the starting balance: not an `Entry`, never through
    `CashFlow()`; it counts only in the running total and so in the fund's "what is saved", never
    in Income, Expense or Left over, Analytics, the fund's average month, Investments or Debt
    (`BalanceCheckTests` checks every one)
  - **`Analytics/RunningTotal` is the one place it is added up**: the starting balance joins on
    its date before that day's entries, the entries, then a check sets the day's total and keeps
    what Saldo had counted (`CheckMark`: counted, amount, difference). The Ledger's line, the
    fund's guess, a check's "Saldo counted" and `GetCumulativeAsync` all come from it
  - **one per day** (a unique index on `Date`): saving on a day that has one replaces it, says
    so, and Undo puts it back; a check moved onto another's day replaces that one the same way.
    Zero or more, at most `Money.Largest`, dated between 1900 and today (never ahead).
    Changeable and removable, with Undo; a removed check comes back with its Uid
    (`IBalanceCheckService`)
  - **never before the starting balance** (the session's choice, for review): the starting
    balance is where the count begins, so a check before it would be overtaken by it; and a
    starting balance can't be dated after the first check. Should sync or an old file bring one
    anyway, a starting balance after a check adds on, as it always does. A check **before the
    first entry** is fine: it starts the line like a starting balance, and Lifetime widens to it
  - its own table so sync carries it (`Uid`, `CreatedUtc`, `ModifiedUtc`, a `DeletedRecord`
    when removed); two on one day from two devices keep the later and set the other aside
  - named **"saldocontrole"** in Dutch and **"cek saldo"** in Indonesian (the session's choice)
- **A balance check can be made of savings places** (after 0.6.0; Joshua, 2026-12-22: "a name that
  encapsulates all space where a user saves money", with a place, a currency and a value each. The
  rest is the session's; **"Savings places" is a working name**): a bank account, a pocket, cash.
  - **Still no accounts**: entries belong to no place, and Saldo keeps no balance per place. A check
    holds the places it was made of; the next new check starts from them, with their last amounts
  - **`BalanceCheck.Amount` stays their sum in the main currency**, so nothing that counts knows
    about places. They are JSON in `BalanceChecks.Places` (`SavingsPlaces`; migration
    `SavingsPlaces` only adds that empty column), **in the check's own row**, so a sync clash keeps
    one check whole. One place without a name is a plain total and leaves the column null
  - each place converts like any amount (`IConvertedAmount`), and `CurrencyChangeService`
    converts place by place
  - **What is saved now follows today's rates** (Joshua: "with current exchange rates"): the
    Emergency fund adds what money in other currencies gained or lost since the check
    (`Rates/RateMovement`), and says so. Nothing stored moves, so **the Ledger's running total
    keeps the check's own rates** and can differ from the fund by that amount
- **Every row has a permanent identity**, stamped in `SaldoDbContext.SaveChanges`:
  - `ISyncable.Uid`, a GUID (the built-ins have fixed ones)
  - a `ModifiedUtc`
  - a `DeletedRecord`, left behind when the row is removed for good

  These are for sync.

**The emergency fund**

- **Target = an average month × months of coverage.** The average month comes from the last 12
  months, or from the history there is if shorter, but never less than one month. It counts
  expenses only: Investment, Pension and opening balances are left out (**debt repayments count**,
  since 0.3.0: they must still be paid in an emergency), and so are one-offs
  unless "Count one-off purchases" is on (`EmergencyFund.IncludeOneOffs`, off by default).
  Coverage defaults to 6 (slider 1–24).
- **The slider sets the coverage and nothing else.** In 0.1.0 it also set the look-back. **The
  look-back stays fixed at 12 months and is not a setting** (2026-11-14).
- **Sliders follow the thumb** (Joshua, 2026-11-20): what a page shows moves on every step of a
  drag, never held until release; only saving waits (900 ms). Both sliders recompute from what
  is loaded, with no database read: the fund through `EmergencyFundResult.ForMonths`, which
  agrees with a full calculation to the cent (tested), and Investments' projection, which never
  needed one. Timed on `--large` (2026-11-21): one frame a step (17 ms median), so nothing is
  throttled.
- **Set against what is saved, as a guess from the running total** (asked 2026-11-15, built
  2026-11-16, the starting balance and the savings rate added 2026-11-18). Saldo is never told
  a balance.
  - **What is saved** = the Ledger's running total as of today: the **starting balance**, plus
    income minus expenses over the whole history, entries dated ahead not counted until their
    day, opening balances left out. Money paid into Investment or Pension is an expense, so it
    has already left it. **From a balance check** (0.5.0) it is the latest check on or before
    today plus what came in and went out after its day (`SavedEstimate.LatestCheck`), and the
    note names it: "A guess: your balance check of € 5.230,00 on …, plus what came in minus what
    went out in your Ledger since." The card always offers **Not right? Enter what you have**.
  - **Worked out in one place**: `IEmergencyFundService.EstimateSavedAsync` gives a
    `SavedEstimate` (`FromEntries` + `StartingAmount`); `FundStanding.Of(target, saved)` sets it
    against the target (months covered, share, to go, spare, and which of five cases it is).
  - **Always said to be a guess**: "by Saldo's count", "about", and a line saying what it is
    made of: from the starting balance when there is one, otherwise "since {first entry}", with
    money from before then not in it unless added as a starting balance. Whole months are
    rounded down (5,8 is not yet 6 of 6).
  - **Zero or negative** says the Ledger shows more (or as much) going out as coming in, so Saldo
    can't guess; without a starting balance it says to add one (with a button). No bar is drawn.
- **A rate on savings is for looking ahead only** (2026-11-18). **Saldo never adds interest
  itself**: interest received is entered as income, so what is saved stays what the Ledger says
  (adding calculated interest would count it twice once entered).
  - One yearly rate, the savings account's now: `Savings.Rate`, optional (empty is none),
    0–30 %, typed leniently (`TryParseNumber`), a `YearlyRate` like Debt's and Investments'.
    It applies as it is typed (debounced) and is remembered once settled. **A rate outside the
    range is not used at all** until it is put right (0.4.0): no "earns" line, and the pace
    without a rate.
  - "At 2,5 % this earns about € 351 a year": what is saved × the rate, in whole money.
  - **When the target is reached** (`SavingsProjector.ToTarget`), shown only while short of it:
    what is saved, month by month, earning the rate and gaining the **average monthly left
    over** (`EmergencyFundResult.MonthlyLeftOver`: income − every expense, invested and one-off
    included, over the fund's own look-back). "At this pace, about March 2027"; not within 50
    years; or, when nothing is left over and the interest alone won't get there, it says so.
    Always called an estimate.
  - The open questions left are in [docs/feedback-2026-11-15.md](docs/feedback-2026-11-15.md).

**Investments**

- **A portfolio is made of holdings** (2026-11-10). A holding is each subcategory of Investment
  or Pension, plus the category's money in no subcategory.
- **A valuation belongs to one holding** (`PortfolioValuation.SubcategoryId`; null means no
  subcategory). There is **one per holding per day**, enforced by a unique index on a computed
  `HoldingKey` (SQLite treats NULLs as distinct).
- **Worth:** a holding is worth its latest valuation plus what was paid in since. A holding never
  valued is worth what was paid into it. **Paid in is net of withdrawals.** A portfolio is the sum
  of its holdings. Gain = worth − paid in.
- **The past growth rate** is money-weighted over all holdings, solved by bisection in
  `InvestmentService.AnnualGrowthRate`:
  - each holding's first valuation counts as money arriving that day
  - later entries are contributions or withdrawals
  - each holding is followed up to its own latest valuation
  - holdings never valued are left out

  It **needs two years** of valuations. `double` is fine for a rate; money stays `decimal`.
- **The projection is three scenarios** (`PortfolioProjector.Project`):
  - it grows today's worth from today, month by month, at **user-set yearly rates**: defaults
    3 / 6 / 9 %, remembered as `Investments.*Rate`, compounding at (1+r)^(1/12)
  - plus a **monthly amount paid in**, prefilled from the last 12 months and not remembered
  - rates must lie between −20 and 30 and be in order (`ValidateRates`)
  - **"Suggest from my history"** sets expected to the past rate, and the other two to ± one
    typical year's swing (clamped to 1–8 points, ±3 with fewer than six steps), each rounded to
    half a point
  - the page calls these **estimates, not promises**

**Debt** (0.3.0, 2026-11-18; the design is Joshua's, the category structure Claude's)

- **One built-in Debt category; each debt is a subcategory** (a student loan, a car loan, a
  mortgage), as brokers are holdings of Investment. So Analytics keeps Debt as one row with each
  debt a drill-down away. Student loan, Car loan, Mortgage and Credit card are **suggestions** for
  a new debt's name, not fixed subcategories.
- **An entry in Debt must say which debt** (`EntryService` refuses it; the entry dialog outlines
  the field and says why). Entries in an adopted "Debt" from before 0.3.0 with no debt are
  counted nowhere, and the page says how many.
- **A repayment is an expense on Debt › that debt; borrowing more** (a loan paid out, a card used)
  **is income on it.** Both are ordinary cash flow: in the Ledger's totals, the running total and
  Analytics.
- **A balance update** is the lender's "on this date € X is owed", stored as a
  `PortfolioValuation` of the debt (the `HoldingKey` index includes the category, so one per debt
  per day; saving on a day that has one replaces it, and says so). It brings in interest and
  fees. **Every debt starts with one** (Add debt asks what is owed and since when), so a debt has
  **no opening balance**.
- **Nothing is dated before a debt's first balance update** (0.4.0, bug W-L5): `DebtService`
  refuses a later one dated before it (`CheckBalanceDateAsync`, asked before the dialog's
  questions); the first one itself may move earlier. Undo goes through `RestoreBalanceAsync`,
  which puts any update back as it was.
- **Owed now** = the latest balance update − repaid since + borrowed since; a balance update
  already includes its own day. Never shown below zero; at zero the debt is **paid off**.
- **Repaid** and **borrowed** count from the day after the first balance update. **Cost so far** =
  owed − first balance + repaid − borrowed: interest and fees, taken before owed is kept above
  zero (overpaying is not interest). Below zero, the page asks whether a repayment is missing.
- **The rate** is stored per debt (`Subcategory.YearlyRate`, percent, 0–30, optional; migration
  `DebtRate`). `YearlyRate` is the one rate type: (1+r)^(1/12) a month, also used by
  `PortfolioProjector`, and meant for the 0.3.0 savings rate.
- **The projection** (`DebtProjector`): from today, each month the interest is added (rounded to
  cents) and the repayment taken off. The repayment is prefilled from the last 12 months of
  repayments on that debt (or the months since the first) and not remembered. It shows the
  **payoff month** and the **interest still to pay**, and for one debt a second line for
  **paying € X more**. A repayment that does not cover the interest has **no payoff date and no
  line**; over 50 years is "not within 50 years". All debts together: each at its own repayment
  and rate, added up month by month. An **estimate**, said so.
- **Out of scope:** money owed *to* the user, accounts, asking for bank balances, amortisation
  schedules.

**Export and import** (0.5.0; the scope is Joshua's, 2026-11-21; the rest the session's
choice, for review)

- **The export is everything, as one zip** ("Saldo export 2026-11-22.zip"): `entries.csv`
  (deleted ones left out), `categories.csv` and `subcategories.csv` (archived ones too, with
  colour, role and a debt's rate), `valuations.csv` (valuations and balance updates),
  `starting-balance.csv`, `balance-checks.csv` (0.5.0), `settings.csv`, a manifest
  `saldo-export.json` (`format`, `formatVersion` 3, `saldoVersion`, the time) and a `README.txt`.
  Version 2 added the balance checks, version 3 the original amounts; older files still read. **Every row carries its Uid**,
  its creation and change times, and the names beside the Uids it points at, so it reads in a
  spreadsheet too. UTF-8 with a byte-order mark (Excel shows accents), comma-separated, RFC 4180
  quoting, a header row, ISO dates, times in UTC to the tick, amounts with a dot and no grouping
  or symbol, `true`/`false`. A later `formatVersion` is refused.
- **Settings carried** (`SaldoExport.SettingIsCarried`, which sync uses too): language, every
  `Format.*`, the fund's months and one-offs, the savings rate, every `Investments.*`, the Ledger's
  folded chart. Never what one device keeps (**the theme**, since 0.6.0: Joshua uses Light on the
  PC and Dark on the phone; rotation, setup, guides, the tidied mark) nor anything a cloud
  connection keeps. Sync ignores a setting no longer carried on every side
  (`SyncTables.IsShared`): what a 0.5.0 device still sends is not applied, and a theme this
  device synced before is forgotten, not sent as removed. The formats come in as a set, or not at all if they would not work together.
- **Not built**: an "entries only, in my own formats" CSV for Excel. A Dutch Excel splits a comma
  file badly when it is double-clicked; the README in the zip says to use Data → From Text/CSV.
- **One import screen** for CSV (`.csv`, `.txt`, `.tsv`; any of `, ; tab |`, UTF-8 or
  Windows-1252), Excel (`.xlsx`, `.xls`, through **ExcelDataReader** 3.9.0, MIT, no
  dependencies; formulas give their cached values; code pages registered for `.xls`) and Saldo's
  export (recognised by its manifest, no mapping).
- **The mapping guesses from names and contents**: column names in English, Dutch, Indonesian,
  German and French; a balance, account or IBAN column is never the amount; a role the name
  suggests but the values don't bear out (60 % must read) is dropped. **Dates and decimal signs
  are settled per column, not per value**: one "13-02-2026" makes the column day-first, one
  "12,50" makes it decimal-comma (the majority wins; a value that can only be read one way still
  is), and when nothing tells, the user's own formats decide. Dates: Excel's own and serial
  numbers (from 1000, 1902), `yyyyMMdd`, two-digit years, a time after the date, month names.
  Amounts: currency symbols and codes, any spaces, a sign before or after, brackets.
- **Rows become entries under the ledger's rules**: whole cents (0,004 is zero, and skipped), at
  most `Money.Largest`, years 1900–2200, descriptions and names cut to 500 and 60 with a remark,
  an entry in Debt must name a debt the ledger knows (a spreadsheet can't create a debt: one
  starts with a balance update), an opening balance only in Investment or Pension, a one-off only
  on an expense.
- **Categories**: Saldo's own by Uid; Investment, Pension and Debt **by role**; otherwise by name
  (ignoring case) into the ledger's, which the user can change; any other is made, unless the
  user puts it into one of the ledger's. A new one gets the next colour; from a Saldo export its
  own colour, Uid and stamps. Rows naming no category go to "Imported" (in the user's language)
  unless moved.
- **Duplicates**: a row of Saldo's whose Uid the ledger has is "already in Saldo"; any other row
  with the same date, amount in cents, type and description (case and edge spaces aside) as an
  entry is a **likely duplicate, unticked**. Each entry matches one row at most, so two identical
  coffees in the file against one in the ledger leave one ticked.
- **A Saldo export into a ledger with data adds only what is new** (by Uid). Its settings are
  taken only when the user ticks it (ticked by default only when the ledger has no entries), and
  undone with the import.

**Sync** (0.5.0; the scope is Joshua's, the rules the session's, a prototype for review)

- **Row by row; a version made knowing another replaces it** (version vectors, never clocks).
  **Two changes neither saw: the later change time wins and the other is kept** whole, on every
  device, to be put back. A removal against an edit is the same rule.
- **Clashes by rule:** categories (and subcategories under one parent) of one name, or one role,
  merge into the built-in or the oldest; one valuation per holding per day, one balance check
  per day and one starting balance keep the later; a category removed on one device while used on another is kept.
- **First sync:** no data here takes the cloud's; the first device puts its own up; data on both
  asks: Merge both, or Use the cloud's data. A checked backup first, always.
- **Runs** a few seconds after start, a minute after a change, every 15 minutes, on Android when
  back in front, and on Sync now. Quiet when it fails.

**Text search** (0.5.0, open question 2; [docs/screens.md](docs/screens.md) → Analytics, Search)

- **`Core/TextQuery` is the one matcher**: case and accents folded away (`TextQuery.Fold`, which
  `Currencies` uses too), every word must be found, each anywhere, as part of a word.
- **It searches an entry's description, subcategory and category** (the session's choice, for
  review): many entries have no description, and the shop or service is often the subcategory.
- **In memory, after the read**: `AnalyticsService.GetOverviewAsync(…, search)` narrows the
  entries before anything is counted, so every figure follows it; the years don't. SQLite
  cannot compare without accents, and the year's entries are read anyway. **No index, no
  migration.**
- **The Ledger's filter holds it**: `EntryFilter.Text` (one part of the filter, shown as Words in
  the dialog and “…” in the summary). `DrillDownRequest.Search` carries it from Analytics; a
  request with no `CategoryId` is "Show them in the Ledger", every match of the span.

**Colour never carries identity.** Category colours are user-chosen or generated, and the name
always appears beside the colour. With unbounded categories, no palette can keep every hue
apart.

**Errors.** What Core tells the user is a `UserErrorException`. Its key is the English sentence
(a translation key) and its arguments are raw values; the app shows it through `Errors.Describe`,
which writes amounts and dates the user's way. Any other exception is a fault: it goes to the
log, and the screen says only that something went wrong and where the log is. **Never show an
exception's own message.**

**Services do their work off the UI thread.** Every public service method starts with
`await Background.Hop();` (Microsoft.Data.Sqlite's async methods complete synchronously, which
froze the window). Because one load can overtake another, **view models number their loads** and
drop any result that is no longer the latest.

The donate button under Settings → Help is a deliberate stub; see [docs/plans.md](docs/plans.md).
**Report a bug** (0.6.0) opens a prefilled GitHub issue on the public repository
in the browser (`Core/Feedback/IssueLink`, `BugReportViewModel`). **Send** files it from inside
Saldo through **Joshua's relay**, a Cloudflare Worker in `relay/bug-reports` that holds the token
and stores no reports (Joshua, 2026-12-07). **Never put a GitHub token in the app.** Offline, a
report waits in `Reports/` in the data folder (not the database; never synced, exported or
backed up) and goes at the next start or resume; dropped after 30 days. The relay is
`https://saldo-bug-reports.saldo-ledger-app.workers.dev` (`ReportRelay.Address`, deployed
2026-12-09); released versions send there, so it must stay up. **It also counts the votes of
Ask for OneDrive** (Settings → Data; Joshua, 2026-12-22): one per Saldo, as a random number and the
day, the only thing it stores. The count is at its `/votes`.

---

## Formatting and locale

**The formatter is the only place money and dates become text, and the only place typed text
becomes money or a date.**

- `FormatSettings` holds symbol, symbol position, spacing, decimal separator, group separator
  and date format, each independent. It also stores `CurrencyCode`, but amounts are written with
  the symbol only.
- `ValueFormatter` builds its own `NumberFormatInfo`. No culture offers euro amounts with ISO
  dates. **Nothing sets the thread's culture.**
- **Never format money or dates in a view**, and never use a `StringFormat=C` binding.
  - View models take `IValueFormatter` by injection.
  - Views reach the formatter through `Converters/MoneyConverter` and the `UiFormat.Current`
    static, because the XAML loader builds converters and controls.
  - `Errors.Describe` uses the same formatter, through `Errors.Formatter`.
- **They are stored and editable.** `FormatSettingsService` keeps one `Format.*` setting per
  part, writes them together, validates them, and falls back to defaults if the stored set is
  invalid. Settings edits a draft with a live preview, and only Save applies it
  (`IValueFormatter.Update` plus a `DataChangedMessage(Formats)`).
- **Where the formats start.** An existing database keeps what it stored, or Joshua's defaults
  (`€ 1.000.000,01`, `2026-11-05`). **A new database starts from the Windows region**
  (`FormatSettings.FromCulture`), **except the currency, which comes from the device's home
  location** when it has one that differs (0.5.0): a Dutch user on an en-US Windows is offered
  euros, written the American way. `SaldoHead.HomeRegion` supplies the two-letter code: Windows'
  GeoID through `GetUserGeoID`/`GetGeoInfo` (`Desktop/HomeLocation`), **not** the region of the
  user's culture; Android's region preference (the locale's `rg` extension). Core only takes the
  code, so it stays free of the platform. It is read only for a database with no stored formats.
- **Typed amounts are read leniently** (`TryParseAmount`, and `TryParseNumber` for rates):
  - a dot or a comma followed by one or two digits at the end is the decimal sign, whatever the
    setting, so `12.50` is 12,50
  - a separator followed by exactly three digits is grouping (`1.250`)
  - amount boxes are bound to text, parsed on Save, and show what was understood (`= € 12,50`)
- **Dates are typed or picked in `Controls/DateBox`, never a stock date picker.** One takes its
  format from a culture and silently drops what it cannot read. DateBox reads
  leniently (`11-9-2026` works where the format is `yyyy-MM-dd`), keeps unreadable text in the
  box with an outline and a hint, and shows Saldo's own calendar (`Controls/MonthCalendar`) in
  the interface language.
- **The date format is chosen from `DateFormats.Supported`**, eight plain patterns. (Until 0.5.0
  each was paired with a "carrier" culture for WPF's DatePicker, and `FormatSettings` had a
  `DateControlCultureTag`; both are gone. Stored settings never held them.)
- **The currency is picked from a searchable list** (`Controls/CurrencyPicker`, data in
  `Currencies`): 57 currencies, found by code, name, country or Dutch name, ignoring case and
  accents. A short text matching nothing can be used as a symbol of its own.
- **The first day of the week is a format** (0.5.0): `FormatSettings.FirstDayOfWeek`, stored
  as `Format.FirstDayOfWeek` ("Sunday"), in Settings' draft beside the others.
  - **Offered: Monday, Sunday, Saturday and Friday** (`Weeks.FirstDays`), every day a .NET
    region starts its week on (Friday: the Maldives); a test checks every culture against it.
  - **An existing ledger keeps Monday**: a missing key is Monday, and so is a stored value Saldo
    doesn't offer, without dropping the other formats. **A new database takes the region's**
    (`FromCulture`, which carries Windows' own first-day choice); the setup doesn't ask.
  - **It drives Analytics' week columns and `MonthCalendar`'s columns** (the Ledger's Week is
    the past seven days since 0.6.0, whatever the first day).
    `Core/Weeks` is the one place a week is worked out: its start, span and number.
  - **Numbering**: from Monday ISO-8601 (week 1 holds the first Thursday); from any other day
    week 1 holds 1 January, as the regions that start there count. One rule underneath: a week
    belongs to the year of its fourth day (Monday) or its last (otherwise). Analytics still
    cuts weeks at the year's ends, so a column never counts another year's days, and a December
    stub that is the next year's week 1 is labelled "2027 W01", as before.

---

## Language

**English text is the key** (2026-11-11). Code writes `Loc.T("Add entry")`, `Loc.F("Added
{0}.", …)` (numbered placeholders) or `Loc.Plural(n, "{0} month", "{0} months")`. A language
with more than two plural forms lists them all in the second form's translation, separated by
`|`.

**XAML says what to translate** (2026-11-16):
`Text="{l:T Add entry}"`, quoted when the text holds a comma (`{l:T 'Yes, delete'}`), and the
element form `<l:T Key="..." />` when it holds an apostrophe. (WPF's AutoTranslate guessed
which text was literal; Avalonia has no way to ask.) XAML writes its English, **data is never translated** (only what says `l:T` is), and the text follows a change
of language at once (each `T` is a binding to `Translations.Version`). English arriving by
binding (an enum's name, a theme's name) goes through **`{l:Tr}`** (`Text="{l:Tr Description}"`,
or `{l:Tr}` for the item itself), which binds the value and `Translations.Version` together.
**Never bind through `TrConverter` in XAML**: it translates once, so a list that is not rebuilt
stayed in the old language (bug W-H2, 0.4.0). Headers of columns made in code use `Loc.T`.
`tools/strings.py` reads both forms. `Loc.Plural(n, one, many, more…)` fills `{1}` onwards
after the count.

Text made in a view model is made at load, so **a page reloads when the language changes**
(`Loc.Changed` → `DataChangedMessage(Formats)`).

**Language files** are `Localization/Strings.<tag>.json` in Presentation (English →
translation). They are embedded with **`WithCulture="false"`**, otherwise MSBuild moves them
into a satellite assembly. Missing keys fall back to English.

**`python tools/strings.py`** collects every key and reports what each language lacks or no
longer uses. It reads XAML literals, `Loc` calls, Core's error keys, and the catalogues
translated where they are shown. `--missing` prints the gaps as JSON. **Run it after changing
any English text**: an edited English string orphans its translations.

- **Twelve languages** (Joshua, 2026-12-22: about the ten that other developers translate into):
  English, Dutch, German, French, Spanish, Italian, Portuguese (Brazil), Russian, Indonesian,
  Chinese (simplified), Japanese and Korean. `Loc.Languages` lists only languages that are done.
  A new database starts in Windows' language when Saldo speaks it. **Claude wrote every
  translation**, unread by a native speaker; they get better through feedback, and Settings says so.
- **A new text needs all eleven files in the same change**: `LocalizationTests` fails when a
  language lacks a key that Dutch has, or changes a key's placeholders. `python tools/strings.py`
  lists the gaps.
- **Adding a language** means one JSON file, a line in `Loc.Languages`, a flag (`tools/flags.py`),
  its plural rule in `PluralForms` when it isn't one/many, and how it writes a date in words
  (`ValueFormatter`'s `WrittenDates`). Russian takes three plural forms, separated by `|`; French
  and Portuguese count 0 as one. **Look at every page 360 wide**: long words are what breaks.
- **Chinese, Japanese and Korean use the device's own font**, since Open Sans has none of their
  characters. Not yet looked at on a real Windows or phone.
- **Indonesian's word choices**, to keep new texts consistent: the formal *Anda*; an entry is a
  *catatan*, the Ledger the *Buku kas*, a holding an *aset*, a valuation a *valuasi*, paid in
  *disetor*, one-off *sekali waktu*, a backup a *cadangan*. Both plural forms are the same text.
- **Settings refreshes itself on a language change**, being the one page open at that moment.
- **Set the formatter's language before `Loc.SetLanguage`** (`IValueFormatter.SetLanguage`),
  whose change event makes views rewrite their dates.
- **Automation names stay English** (`AutomationProperties.Name`), for the UI tests.
- **Each language shows a flag** beside its name, in Settings and the first-time setup
  (2026-11-16). `Language.Flag` is the country's ISO code; `Controls/FlagIcon` draws `Flag.<code>`
  from `Themes/Flags.axaml`, which `python tools/flags.py` writes (simplified drawings, no icon
  set and no licence to carry). A flag is a country, not a language, so it is decoration beside
  the name, never instead of it. The choices that could be argued: English → United
  Kingdom, Spanish → Spain, Portuguese → Brazil (it is Brazilian Portuguese). A new language needs a flag (`LocalizationTests` checks).

---

## The look

**"Soft Cards"**, chosen from three directions
([design canvas](https://claude.ai/artifact/PdvA9LjTNuE91rwycuqMyp)).

**Three themes**, one colour file each with the same keys:

| Theme | Ground | Cards | Notes |
|---|---|---|---|
| Light | warm cream `#FBF8F3` | white | ink `#2A2622`, accent `#1F6A5C` |
| Dark | **true black** `#000000`, for OLED | `#0B0B0B`, with a hairline `CardBorder` | accent `#4DB39C`, dark `OnAccent` text |
| Midnight | navy `#0B1120` | `#131C30` | |

- `ThemeService` sets the app's theme variant (Midnight is a variant of Dark); the colour files
  sit under their variants in `App.axaml`, so everything recolours at once, the title bar too.
  The choice is stored as `Appearance.Theme`. Fluent's own controls take the accent from the
  palettes in `App.axaml`.
- **Every colour reference is `DynamicResource`.** Drawn controls look their colours up by key
  and redraw when the theme changes (`ThemedChart`).
- **Never hardcode a colour in a view.** Add a key to all three files. The flags are the one
  exception: a flag's colours are its own in every theme (`Themes/Flags.axaml`). The other is
  the Android start-up screen's ground (`Resources/values/styles.xml`), shown before the app.

**Data colours are separate from the accent, and validated**, not chosen by eye:

- income `#00806B` and expense `#D2600F` in Light
- `#28A085` and `#C9792A` in Dark and Midnight

Income carries a `+` and expenses a `-`: the sign says it, the colour repeats it.

**Controls are restyled in `Themes/Saldo.axaml`**, over Fluent:

- buttons, pills (radio buttons drawn as pills), fields, drop-downs, lists, the calendar cells
- `DataGrid`: headers, rows and the just-saved glow
- **an unusable value is outlined** (`Classes.Invalid`) and explained in a line of text
- `FigureFit` draws a big figure smaller rather than cutting it off

**Other rules:**

- **The font is Open Sans, shipped with the app, the same on Windows and Android** (chosen by
  Joshua on 2026-11-21 over Manrope, which didn't match Soft Cards: he wanted Segoe UI
  Variable's softness, and Segoe can't ship). Three static weights, Regular, SemiBold and Bold
  (`Saldo.UI/Assets/Fonts`, SIL Open Font Licence beside them), cut from the variable font at
  normal width with fontTools. **Never ship a variable font**: Avalonia draws it in its default
  weight only. Its widths and line height are within about 1 % of Manrope's.
- **Icons are drawn** (`Controls/Icon`, lines on a 24 grid), not glyphs of Segoe Fluent Icons,
  which Android does not have.
- **The app icon is the sidebar's badge** (Joshua, 2026-11-21): Open Sans Bold's S in white on
  the Light accent, in a rounded box, sized as in `ShellView`'s badge (34 box, corner 11, S at
  17). A drawn card was tried first and turned down: it read as a wallet or a credit card.
  `tools/icon.py` writes every surface from the font: Android's adaptive icon (its foreground
  and one-colour version; the launcher's mask shapes the box, and the start-up screen shows it)
  and `Saldo.ico` on the exe and the window. Change the badge, then run it.
  **Windows looks like Android** (Joshua, 2026-11-21): `Saldo.ico` is a square with the small
  corner Android's launcher gives the icon (9 of 118), not the badge's rounder one.
- **The layout adapts to the width** (Avalonia, 2026-11-17): the shell sets `Wide`, `Medium` or
  `Narrow` on itself (below 1100 and 640 device-independent pixels) and `Touch` on a touch
  screen, and styles follow. Wide keeps the sidebar; Medium has an icon rail; Narrow (a phone)
  has a bottom bar, cards stacked by `CardRow`, and the Ledger's entries as cards. Touch makes
  targets 44 points. **A value set on the element itself beats every style**: anything a size
  class changes must take its default from a style, never from an attribute.
  - **`Short`** (0.5.0) is set beside Wide or Medium, never with Narrow, below 520 high: a phone
    on its side (about 870 × 380) or a low window. The side drops the badge and lists each
    destination as a row, icon beside name, so all six fit (bug A-H3); the Ledger scrolls as one
    with its entry cards, as on a phone; page frames are tighter, titles smaller, and a page's
    one-line introduction (`TextBlock.PageIntro`) is left out, since a page's header stays put
    while the page scrolls. Selectors for the phone's scrolling Ledger name both classes
    (`ShellView.Narrow X, ShellView.Short X`).
  - **The rotation is a setting** (0.5.0, Joshua's idea): Settings → General → Screen,
    **Portrait** (the default), **Landscape** or **Follow the phone**, stored as
    `Appearance.Rotation` (`ScreenRotation`) and offered only where `IPlatformService.CanRotate`.
    It applies at once and at start-up. Android's head sets the activity's requested
    orientation (`Rotation`; Landscape is `UserLandscape`, Follow the phone `User`, which keeps
    to the phone's rotation lock) and keeps a copy in its preferences, so a new activity starts
    the right way up. A turn is a configuration change: the activity is not made anew, and the
    page and an open dialog's typing stay as they were.
  - **A table on a wide window, cards on a phone** (0.4.0): mark the two `Classes="WideOnly"` and
    `NarrowOnly` (`Themes/Saldo.axaml`), and give neither an `IsVisible` of its own. Investments'
    holdings and valuations, Debt's debts and balance updates and the Ledger's entries work so.
    A card's buttons (`StackPanel.CardActions`, `.CardAction`) go under its title on a phone.
  - **On a phone the page scrolls, never a box inside it**: card lists grow (virtualised through
    the page's `ScrollViewer`), and the Ledger's frame is a `ScrollViewer.PhoneScroll`, fixed on a
    wider window so its DataGrid keeps its own scrolling.
- **Navigation:** five destinations (Ledger, Analytics, Investments, Debt, Emergency fund) and
  Settings pinned at the foot, as a sidebar, a rail or a bottom bar (`Views/ShellView`). The
  bottom bar shares its width by need (`Controls/FairRow`), so six names fit a 360-wide phone.
- **Charts are hand-drawn** (`Render` with a `DrawingContext`: `GrowthChart`, `DonutChart`,
  `BarChart`, `CurveChart`, `FundCharts`), and so is **the pivot** (`PivotTable`), so there is no
  charting dependency. **An amount shows its currency every time** (Joshua, 2026-11-20): where
  space is short it is whole money (`FormatWholeMoney`, "€ 1.235"), never a bare number; the
  pivot's whole-money form and `TimeChart`'s value axis both follow it. So does **`BarChart`'s
  value axis** (0.5.0): `SignedBarChart.Build` picks round gridlines (`NiceStep`) and the plot ends on
  one each way, so the view model, not the control, knows what a gridline is worth.
  **Draw, don't build**: a tree of elements per bar was five thousand
  elements for a year of weeks in WPF, and the pivot as a DataGrid cost about a millisecond a
  cell. If a library is ever wanted, LiveCharts2 covers Avalonia.
- **Buttons and pills are rounded rectangles** (`PillRadius` = 8).
- **Motion is small, cheap and optional** (2026-11-09). It animates opacity, never layout, and
  snaps when the system's animations are off (`Controls/Motion`, set by the head from Windows'
  setting or Android's animator scale).
  - **Page transition**: the new page fades in over 150 ms (`Controls/PageHost`). Not
    Avalonia's `TransitioningContentControl`: its cross-fade left a presenter at opacity 0, and an
    Android activity made anew (Back and reopen) showed the page there, blank (0.4.0).
  - A just-saved entry's row glows and fades back (a brush transition).
  - `SplitFlapText`: bind `Value`, not `Text`.
  - Not brought over from WPF: the pills' sliding highlight, the pivot's fade on reload, the
    Ledger's placeholder rows and the running total's drawn-in line.

---

## How the views work

Per-page behaviour is in [docs/screens.md](docs/screens.md). Shared by every page:

- **Pages derive from `PageViewModel`.** `MainViewModel` activates the page it shows.
- **A page loads when it is shown and something changed since**: data, formats, language, or the
  date. Changes are announced with `DataChangedMessage(DataKind)` (Entries, Categories,
  Valuations, Formats). The page on screen reloads; the others are marked out of date.
- **View models are singletons**, so a page keeps its state.
- **View models hold no UI types and no pixels.**
  - Sizes are fractions (0–1) that the view scales.
  - Dialogs are awaited (`IDialogService.ShowAsync`, `ConfirmAsync`, `ShowMessageAsync`).
  - The clock is `IDateTimeProvider`.
- **A view that is never navigated to loads itself**: every view's code-behind activates its
  view model on `Loaded`.
- **Popups close themselves** when the user taps elsewhere (`IsLightDismissEnabled`).
- **Dialogs are overlays** (`Controls/DialogLayer`): a card over the dimmed page, on top of any
  dialog beneath it. Esc and Android's Back close the top one as a cancel. Each dialog view is
  registered in `Services/DialogService`. **On a phone** everything ends above the
  on-screen keyboard (`Controls/KeyboardRoom`, from `TopLevel.InputPane`; never per control), so a
  page or dialog scrolls and its focused field stays in sight; a
  dialog's first field takes the focus only where there is a real keyboard
  (`Controls/FirstField`), so a phone's dialog opens with the keyboard down.
- **Keyboard shortcuts** (0.5.0): `ShellView.OnKeyDown` turns **Ctrl+N** into
  `MainViewModel.NewEntryCommand` (Add entry from any page) and **Ctrl+F** into `ShowFilterCommand`
  (the Ledger's filter, going to the Ledger first). Ctrl and the letter **alone** (AltGr is
  Ctrl+Alt); neither fires while `IDialogService.IsDialogOpen`, a guide shows, or one is already
  opening. Tooltips of the + and Filter buttons name them, and Settings → Help lists them where
  `IPlatformService.HasKeyboard` (Android says no). A new shortcut goes in all three places.
  **Ctrl+Enter** (0.6.0) is the entry dialog's Save and add another (`EntryEditDialog.OnKeyDown`).
  **Ctrl+S** (after 0.6.0) syncs now (`CloudSyncViewModel.SyncFromShortcutCommand`), or says how to
  set sync up; its tooltip is on Sync now.
  **Ctrl+Z** (after 0.6.0) is the Undo of the toast on the page on screen
  (`MainViewModel.UndoCommand` → `PageViewModel.UndoFromShortcutAsync`; Ledger, Investments,
  Debt), only while it shows, never in a text box; the Ledger also offers Undo after an entry is
  added or changed. Its tooltip is on each toast's Undo.
  **Enter and Esc belong to the top dialog**: `DialogLayer` turns off `IsDefault`/`IsCancel` in a
  dialog while another covers it (Avalonia's default button listens to the whole window).
- **The check for updates** (0.5.0): `Core/Updates` (`UpdateSource` holds the one constant
  `Repository` and `SALDO_UPDATE_URL`; `UpdateChecker` reads GitHub's `releases/latest`;
  `ReleaseVersion` compares tags) and `UpdatesViewModel`, shared by the notice over the shell
  (`ShellView` sets its DataContext and calls `CheckOnStartAsync` once the first page is up) and
  Settings → Help (`SettingsViewModel.Updates`). **On start it is silent whatever goes wrong**
  (a line in the log, no message, no delay); by hand it says every outcome. The switch is
  `Updates.CheckOnStart` (on by default); off means no request at all. Only the version number
  is asked for, with `User-Agent: Saldo/<version>`. A link out of an answer is opened only if it
  is https (http to this computer, for a stand-in), else the releases page is used. Where
  Saldo can't install (Android, a loose exe) Download is `IPlatformService.OpenUrl`; the installed
  Windows app goes through `IUpdateInstaller` instead (Packaging). Tests use a fake `HttpMessageHandler`
  (`TestSupport/FakeHttp.cs`); **none reaches the network.**
- **Back** (`ShellView`): a dialog, popup or guide first. Then on Android
  (`SaldoHead.BackGoesToLedger`) any page but the Ledger goes to the Ledger
  (`MainViewModel.BackToLedger`). **Back never closes Saldo** (Joshua, 0.6.0): a drill-down goes
  back to where it came from and the Ledger drops its filters (`LedgerViewModel.EndDrillDown`);
  the Ledger clears a filter, or does nothing. On Windows Backspace and the
  mouse's side buttons walk back through the pages, as before.
- **New formats make every binding read its value afresh** (`PageViewModel` raises a change of
  every property after reloading): a value written through a converter is otherwise written
  again only when it changes, and an Income of 0 kept the old currency (0.4.0).
- **The layout adapts to the width** (see The look): give anything a size class changes its
  default in a style, not as an attribute.

---

## Verifying UI changes

**Check UI changes in the running app**, driven from PowerShell through UI Automation with
`tools/ui.ps1`. It has caught many bugs that builds and unit tests missed. **Read
[tools/ui-testing.md](tools/ui-testing.md) first.** Its three rules:

- **Never the real data, never Joshua's own window.** It uses a scratch copy and only the
  process it started.
- **Hands off.** Automation patterns and `PrintWindow`, never Joshua's mouse or keyboard,
  unless `$AllowInput` is set and nobody is at the computer.
- **Close with `Stop-App`**, never `taskkill /F`.

---

## Feedback rounds

- **2026-11-09**: Joshua's review in person, eleven points. All done (git history).
- **2026-11-11**: feedback on 0.1.0
  ([docs/feedback-2026-11-11.md](docs/feedback-2026-11-11.md)). Answered by 0.2.0.
- **2026-11-15**: feedback on 0.2.0
  ([docs/feedback-2026-11-15.md](docs/feedback-2026-11-15.md)). **Answered by 0.3.0**: the
  starting balance, an interest rate on savings, the emergency fund set against what is saved,
  and debt tracking. Its Part 3 (bugs from using 0.2.0) stayed empty.
- **2026-11-20**: feedback on 0.3.0
  ([docs/feedback-2026-11-20.md](docs/feedback-2026-11-20.md)): Joshua's three points and two
  read-only checks of 0.3.0 (Windows, the Android emulator). **Answered by 0.4.0**.
- **2026-11-21**: feedback on 0.4.0
  ([docs/feedback-2026-11-21.md](docs/feedback-2026-11-21.md)): none from use yet; the scope of
  0.5.0 and what was left from 0.4.0. **Answered by 0.5.0**.
- **2026-11-23**: notes from trying 0.5.0 while it is built
  ([docs/feedback-2026-11-23.md](docs/feedback-2026-11-23.md)): the Data tab, the cogwheel, the
  one-off threshold left out, balance checks; Google Drive tried on Windows, and it worked.
  **Answered by 0.5.0**.
- **2026-11-27**: feedback on the released 0.5.0
  ([docs/feedback-2026-11-27.md](docs/feedback-2026-11-27.md)), the first round on real data.
  **To be answered by 0.6.0**. Its Part 4 lists what 0.5.0 built for Joshua's review (sync's
  rules, the Data tab, text search, balance checks and others).

---

## Known problems

1. *Closed in 0.5.0:* first day of week is a setting (see Formatting and locale).
2. *Closed in 0.5.0:* text search, in Analytics' filter bar (see Decisions → Text search).
3. **The one-off flag is a free switch** on any amount, set by hand. **By decision, not a
   bug** (Joshua, 2026-11-23): no threshold rule before 1.0.0; users mark one-offs themselves
   (open question 1).
4. **Not checked by hand.** Most of 0.2.0's list was checked by the read-only checks of 0.3.0
   (2026-11-20): the message for data from a newer version, the setup and the recovery screen in
   Dutch, Midnight on every page, and "Save a copy…" and restoring from a file on Android. Still
   not checked:
   - Tab, Enter and Delete in the tables, a pivot cell's double-click, and real slider drags on
     Windows (they need the mouse and keyboard)
   - "Choose a file…" on Windows
   - a real Android phone
5. **One-per-process state shared by the view models**: the default messenger, `Loc`'s
   language, `Errors.Log`/`Errors.Formatter`, and what the entry dialog remembers. That is why
   ViewModel tests run one at a time and reset the messenger after each.
6. **What the ViewModel tests cover** (2026-11-16), the safety net for Avalonia:
   - **Analytics**: the pivot per Year and Group by with signed cells, opening balances left out,
     the year it opens on, week columns cut at the year's ends, subcategory drill-down with its
     `(none)` line, drill-through (`DrillDownRequest`), cash flow, donuts, the per-category
     charts, reloading on a change.
   - **Ledger**: every period (weeks Monday to Sunday, and from Sunday or Saturday since
     0.5.0), row order and sort keys, click-to-filter, the filter dialog (`EntryFilterViewModel`), the running total (carried-in balance, scale,
     opening balances and the filter ignored, hover), add, edit, delete with Undo, drill-down.
   - **Emergency fund**: the 12-month look-back, a shorter history, never under a month, what is
     left out, one-offs only when switched on, breakdown, bars, top categories, remembered choices.
   - **Categories** (incl. the New name dialog), **valuations and the Investments scopes**,
     **Settings** (formats draft, theme, language order, backups through the fakes), the
     **first-time setup**, the **restore dialog**, and `MainViewModel` navigation and Getting started.
   - **They found two bugs, both fixed** (2026-11-16): the Ledger left open past midnight kept
     the old month, and the running total counted an entry dated ahead.
   - **Not covered:** the entry dialog's Save and add another and its Undo, the Investments
     projection and "Suggest from my history", Add holding, the page guides (`Guides`), Analytics
     and Ledger in another language, and anything a view does itself (layout, fitting, glow).
7. **The pivot is drawn** (`Controls/PivotTable`), about three times faster than WPF's DataGrid
   was ([docs/plans.md](docs/plans.md)). Being drawn, **its cells are not in the automation
   tree**: a screen reader and `ui.ps1` see only the table's name.
8. **The pivot loads every entry for the period** and groups them in C#. That is fine at ~900
   entries.
9. **"Paid in" only counts entries.** Money invested before the first entry shows as profit
   unless booked as an opening balance. The page says so.
10. **The test database was found corrupt twice** in the 0.1.0 days, after force-killing the app.
    The cause was never found. Safeguards are in place now (see Data), and there is a log to read
    if it happens again.
11. **Some text is English in Dutch on purpose**: names the user typed, currency names, automation
    names, and Windows' own message box for "cannot use its data folder" at start-up, before
    anything of Saldo's can show.
12. **Guides depend on `Guide.Key` attributes.** Renaming a marked element silently drops that
    step.
13. **Android has only been tried on the emulator.** 0.4.0 settled the "owed" list in
    [docs/plans.md](docs/plans.md) ("One UI"). Landscape works since 0.5.0 (a setting; portrait
    by default), on the emulator as a phone and as a tablet. Left: a real phone, and an EF
    compiled model if start-up on a phone asks for one.
14. *Closed in 0.5.0:* the date formats' "carrier" cultures are gone from Core.

---

## Next steps

**0.4.0 is finished** (2026-11-21); see
[docs/patch-notes-0.4.0.md](docs/patch-notes-0.4.0.md). It is a polish release, and the first
with an Android app to hand out. It was built as five sessions, each on its own branch:

- the font
- Analytics and the sliders
- the Android platform
- the fixes from the Windows check
- the phone layouts

**The road to 1.0.0** (Joshua, 2026-11-20):

| Version | What it brings |
|---|---|
| **0.4.0** (finished 2026-11-21) | **Polish, on Windows and Android**, and the first Android build handed out. It answers [docs/feedback-2026-11-20.md](docs/feedback-2026-11-20.md). |
| **0.5.0** (finished 2026-11-26) | See [docs/patch-notes-0.5.0.md](docs/patch-notes-0.5.0.md). **Every feature left for 1.0.0** (below). **The first version Joshua tests with his real data.** |
| **0.6.0** (prepared 2026-12-06) | **Another round of testing and bug fixing.** The first answers to [docs/feedback-2026-11-27.md](docs/feedback-2026-11-27.md) and Report a bug; the theme kept on each device. See [docs/patch-notes-0.6.0.md](docs/patch-notes-0.6.0.md). No migration. |
| then | **Getting ready for the 1.0.0 release**: open source, the licence, stores ([docs/plans.md](docs/plans.md)). |

**0.5.0** (Joshua, 2026-11-21). It is run by a coordinating session, as 0.4.0 was. Its prompt
is [docs/prompts/coordinator-0.5.0.md](docs/prompts/coordinator-0.5.0.md), and it starts with
the feedback on 0.4.0.

- **Joshua will use real data from 0.5.0 on**, so **no update may damage it**:
  - golden databases made by every released version, with an upgrade test that every row
    survives value for value
  - a checked backup before every update
  - import that can always be undone
  - sync that never loses a change
  - before release, an upgrade test on a read-only copy of Joshua's real data

  The rules are in the prompt.
- **Joshua's priorities, in order:**
  1. **Google Drive cloud sync**, an encrypted backup first, then sync
  2. **import and export of data**, CSV import with CSV export
  3. **Excel import**
- **Scope, decided by Joshua on 2026-11-21:**
  - **No feedback on 0.4.0 yet**, so no read-only check of 0.4.0; 0.5.0 starts with features.
  - **CSV export covers everything** Saldo holds: one CSV per kind of row (entries, categories
    and subcategories, valuations and balance updates, the starting balance), together in one
    zip. Saldo must never hold data it cannot give back.
  - **Import is for user-friendliness above all**: one import screen for CSV and Excel
    (`.xlsx` and `.xls`), with a **column-mapping step** that guesses the columns and lets the
    user correct them, and a preview. Saldo's own export is recognised and needs no mapping.
    The library is **ExcelDataReader** (MIT, about 200 KB, no dependencies, trimmable; reads
    the cached values of formulas). Joshua's own workbook is **not** a target: he will bring his
    records in another way.
  - **Google Drive only in 0.5.0.** **WebDAV** (the user's own server: a NAS, Nextcloud,
    ownCloud) **comes after 0.5.0 but before 1.0.0**. The cloud code is written against one
    small storage interface (list, read, write, delete a file) so WebDAV slots in behind it.
  - **Google Drive, as the user sees it** (Joshua, 2026-11-22): **just "sign in with your
    Google account"**, in the browser on Windows and from the phone's accounts on Android.
    Saldo asks for `drive.file` (only the files it made; non-sensitive, so no heavy review) and
    keeps its files in a **visible "Saldo" folder**. Joshua makes the Google Cloud project and
    its OAuth clients once (free); a session never does. The consent screen goes from
    "Testing" (100 test users, sign-ins expire after 7 days) to "In production" before it is
    handed out. **Publishing needs a home page and a privacy policy on a domain Joshua owns and
    verifies** (found 2026-11-23; docs/google-drive-setup.md, step 7). **Saldo is In
    production since 2026-12-23** (Joshua published it): anyone with a Google account can sign in, and
    sign-ins no longer end after a week. Steps 1–6
    are done (2026-11-23): the project, the Drive API, the consent screen and the clients exist,
    and the Desktop client's id and secret are in the gitignored `src/GoogleOAuth.props`, which
    stays gitignored: GitHub refuses a push that holds a Google client.
- **Added by Joshua on 2026-11-22: a check for updates.**
  - **On start**, with a connection, Saldo asks GitHub for the latest release; **without one,
    or on any error, it fails silently** (a line in the log).
  - A newer version shows a small notice: **Download** (the release page in the browser) or
    **Later**. Settings → Help → **Check for updates** stops being a stub and says what it
    found, "no connection" included.
  - A switch, **"Check for updates when Saldo starts"**, on by default. Nothing is sent but
    the request.
  - Saldo **doesn't install** the update itself in 0.5.0 (Velopack, later if ever).
- **Downloads stay on GitHub, for Windows and Android** (Joshua, 2026-11-22): the exe zip and
  the APK are attached to a GitHub Release in a **public repository for releases only** (no
  code), which Joshua creates; this repository stays private. **No store for now**: Google Play
  costs a one-off fee and a new personal account must first run a closed test with 12 testers
  for 14 days. **To watch:** Google's Android developer verification, which from 2027 is to
  require a registered developer even for apps installed from a file (a free hobbyist account
  covers up to 20 devices). Settle it before 1.0.0.
- **The order of the work** (the coordinator's plan; each piece a session in its own worktree):

  | Wave | Session | Note |
  |---|---|---|
  | 1 | **Data safety**: golden databases of 0.1.0–0.4.0, the upgrade test, a checked backup before an update | Nothing merges before it |
  | 1 | **First day of week** | no migration |
  | 1 | **Rotation and a landscape layout** | the Android head and the layouts |
  | 1 | **Ctrl+N, Ctrl+F, the leftovers in Core** | small |
  | 2 | **Export, then import** (CSV and Excel), one session | a migration, so one import is undone as a whole |
  | 2 | **Encrypted backup to Google Drive** | needs Joshua's Google Cloud project |
  | 2 | **The update check** | no migration; needs the public releases repository |
  | 3 | **Sync**, on the cloud backup | the second migration, after import's; the engine first, its screens once the Data tab is merged |
  | 3 | **The Data tab** (feedback-2026-11-23, item 1): backups and Google Drive in one tab, one Back up now | a prototype for Joshua |
  | 3 | **Text search in Analytics** | a prototype first (open question 2) |
  | 3 | **Polish**: the Settings icon as a cogwheel (Joshua, 2026-11-23), and what was left from 0.4.0 and waves 1–2 | small |

  | 4 | **Balance checks** (Joshua, 2026-11-24): a correction of the running total, as "on this date I have € X" | a migration; sync and export carry it |

  **The one-off threshold is out** (Joshua, 2026-11-23): not before 1.0.0.

  **Balance checks** (Joshua, 2026-11-24): a user who forgot an entry, or wants Saldo to match
  the bank, enters what all their money together is on a date. **It works like a debt's balance
  update**: the running total on that day *is* the check, and counts on from there with the
  entries after it, so an entry added later before the check doesn't count twice. **Neither
  income nor expense**, like the starting balance: it counts only in the running total and so in
  the emergency fund's "what is saved", never in Income, Expense, Analytics, the fund's average
  month, Investments or Debt. Chosen over a plain "+ € 120" correction, which would count a
  forgotten entry twice once it is entered.

  Only one session at a time adds a migration.

  **Wave 1 is merged** (2026-11-21): data safety, first day of week (with the leftovers in
  Core), rotation and landscape, and Ctrl+N/Ctrl+F. 888 tests pass (488 Core, 400 view models),
  the golden-database upgrade test among them; 0 warnings, Android Release too.
  `EmergencyFundRulesTests.OneOffs_AreCountedOnlyWhenTheSwitchIsOn` failed once in four full
  runs (a timing wait under load) and wants a look.

  **Wave 2 is merged** (2026-11-22): the check for updates, export and import (migration
  `ImportBatches`), and the encrypted Google Drive backup (Joshua made the Google Cloud project and
  tried it against the real Google on Windows on 2026-11-23: everything worked; Android untried,
  it needs a real phone; `docs/google-drive-setup.md`). 1189 tests pass (731
  Core, 458 view models); 0 warnings, Android Release too. Joshua approved "Skip this version"
  as built: a skipped version isn't shown again; the next one is.

  **Wave 3 is merged** (2026-11-24): polish (the cogwheel, the bar charts' axis, the currency
  from the home location, the empty Analytics guide, the fund's switch, the Ledger's room on a
  short window), text search in Analytics, the Data tab, and sync (migration `Sync`; its
  conflict rules await Joshua's review against real Drive and a phone). The flaky emergency fund
  tests are fixed (`Until`: a wait covers every figure it checks). 1322 tests pass (800 Core,
  522 view models); 0 warnings, Android Release too.
- **The rest of the features left for 1.0.0:**
  - first day of week as a setting (known problem 1)
  - text search in Analytics (open question 2)
  - ~~the one-off threshold~~: **not before 1.0.0** (Joshua, 2026-11-23); one-offs stay marked
    by hand
  - **the screen's rotation as a setting** (Joshua's idea, 2026-11-20): 0.4.0 locks the phone to
    portrait, and 0.5.0 adds a landscape layout that works and lets the user choose
  - the settings-and-polish pass: Ctrl+N for a new entry, Ctrl+F for the filter
  - the leftovers in Core (known problem 14)
  - probably the four WPF animations and the pivot's cells for screen readers, unless 0.6.0
    takes them
  - ~~a native speaker's read of the Indonesian~~ (not waited for, Joshua, 2026-12-22: feedback
    improves every language)
- **Left from 0.4.0's round:**
  - the cash-flow and per-category bar charts show amounts only on hover
  - a new database ignores Windows' home location when guessing the currency
  - the Analytics guide greys an empty page

**Still open:**
- ~~**WebDAV**~~: built after 0.6.0 (Data → The user's own server)
- "paying more" across all debts (a strategy question for Joshua)
- the checks in known problem 4 that need a mouse, a keyboard or a real phone (for 0.6.0's
  testing round)
- **the release key:** Joshua makes it (Packaging) before an APK is handed out

**Finished pull requests are merged without asking** (Joshua, 2026-12-23), each with its version
(Versions). **Publishing a release still waits for Joshua.**

---

## Open design questions

1. **The one-off threshold. Not before 1.0.0** (Joshua, 2026-11-23): "users will be
   responsible", so a one-off stays marked by hand only. If it ever comes back: agreed in
   principle, only expenses above a value derived from the user's own spending, provisionally
   **2,5× the average expense**. Open then:
   - the average of what: every expense, the look-back window, or a rolling **median** (which
     resists the very outliers it is looking for)?
   - can the user set the multiplier, and does a manual override remain?
   - what happens to entries already flagged by hand?
   - it must not be self-referential: big expenses raise the average until they stop qualifying
2. *Settled in 0.5.0:* **where text search sits**: a search box in Analytics' own filter bar,
   beside Year and Group by, narrowing the whole page (a separate "Search" view inside Analytics
   was weighed and not built: it would repeat the pivot and the charts). For Joshua's review.
3. **The emergency fund's "where the number comes from" breakdown**: prototyped 2026-11-10,
   awaiting review.
4. **How a one-off shows in the Ledger.** It is an underline now. The options are a marker after
   the amount, or a muted "one-off" tag. This ties into question 1.

---

## Ideas, not committed

Do not build without asking. Plans for 1.0.0 and after are in [docs/plans.md](docs/plans.md).

- **Recurring transactions, budgeting**, share prices from the internet (on hold, 2026-12-22).
- ~~**Asking the user for their actual balances** stays out~~. **Changed by Joshua on
  2026-11-24:** Saldo still never *asks*, but the user may *tell* it, with a **balance check**
  (0.5.0; Next steps). Since 2026-12-22 it may be split over savings places (Decisions).
