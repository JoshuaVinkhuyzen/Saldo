# Golden databases

One small database per released version of Saldo, each **written by that version's own code**.
`GoldenDatabaseTests` copies each one, updates the copy with today's migrations and checks that
everything comes through value for value. **No branch merges while that test fails.**

| File | Version | Release commit | Schema (last migration) | Written as of |
|---|---|---|---|---|
| `saldo-0.1.0.db` | 0.1.0 | `1307897` | `ValuationSubcategory` | 2026-11-11 |
| `saldo-0.2.0.db` | 0.2.0 | `417608e` | `SyncIdentity` | 2026-11-13 |
| `saldo-0.3.0.db` | 0.3.0 | `291dcdb` | `StartingBalance` | 2026-11-18 |
| `saldo-0.4.0.db` | 0.4.0 | `e1b5a0a` | `StartingBalance` | 2026-11-21 |
| `saldo-0.5.0.db` | 0.5.0 | `4793e0a` | `BalanceChecks` | 2026-11-26 |
| `saldo-0.6.0.db` | 0.6.0 | `b7d49b6` | `BalanceChecks` | 2026-12-06 |
| `saldo-1.0.0.db` | 1.0.0 | `52ee043` | `SavingsPlaces` | 2026-12-23 |

The commits up to 0.6.0 are in the private development history, not in this repository.

0.1.0's commit was checked against `dist/Saldo-0.1.0-win-x64.zip`: the exe's file version is
0.1.0.0, built at 10:42 on 2026-11-11, a minute before `1307897` (10:43) was committed. Its
embedded source revision (`ae60acd…`) is the uncommitted tree that became that commit and is not
in this repository's history.

## What each holds

Made-up data only, never anyone's real records. Fixed dates (July 2025 to October 2026, and one
entry dated January 2027), with the version's release date as "today". All hold the same
ledger as far as each version could hold it:

- **Categories** with colours: Salary, Rent, Groceries, Travel, Gifts, and the built-in
  Investment (recoloured) and Pension; Debt from 0.3.0. 0.1.0 also keeps the "Uncategorized"
  its first migration made, never used, so the update removes it (the one intended change).
- **Subcategories**: Supermarket, Market, Flights, Hotels, Index fund, Broker B, Employer scheme;
  from 0.3.0 the debts Student loan (2,56 %), Car loan (6,9 %) and Credit card (no rate).
- **Archived**: the category Gifts and the subcategory Hotels, each after its entries were written.
- **Entries** (96–132): monthly pay, rent, groceries with and without a subcategory, monthly
  contributions to the index fund and quarterly ones to the pension; two **one-offs**; an
  income on an expense category (a refund); money taken out of a holding; money in Investment
  with no subcategory; one **soft-deleted** entry; one **dated ahead** (2027-01-25); and the
  **opening balance** of the index fund, booked with its first valuation (in 0.1.0 as the
  "Opening balance" expense the update flags). 0.1.0 also has one amount with three decimals
  (12.345), as 0.1.0 stored what was typed.
- **Valuations** per holding, and one on Investment itself (its money in no subcategory).
- From 0.3.0: **debt repayments** (expenses on a debt), **borrowing more** (income on the credit
  card), **balance updates** (the first of each debt, and later ones; the card paid off), and a
  **starting balance** of 2 500 on 2025-06-30.
- **Settings**, every one the version had, changed from its default: language `nl`, theme
  Midnight, every format part (`US$` after the amount, no space, `.` and `,`, `dd/MM/yyyy`),
  the fund's 9 months with one-offs counted, the three projection rates and 15 years, the
  setup done, guides off and one seen, Google Drive wanted; from 0.2.0 the Ledger's chart
  folded, the forecast hidden and the "amounts tidied" mark the first start leaves; from 0.3.0
  a savings rate of 2,25 % (3,1 % in 0.5.0, changed by its second import); from 0.5.0 the week
  starting on Sunday, the screen turned to landscape, backups to the device only, the update
  check off and 0.6.0 skipped.

**0.5.0's own** (made from `4793e0a`, main's tip after "Merge 0.5.0: balance checks", when the
csproj files still said 0.4.0; its "today" is 2026-11-26):

- **Balance checks** (`BalanceCheckService`): 2 480 on 2025-06-30, the starting balance's day
  and before every entry; 15 000 on 2026-03-31, between entries and not what the ledger adds up
  to there, so the running total jumps; 17 950 on 2026-07-31, saved again an hour later as
  18 025,50 (it replaces the figure, so its `ModifiedUtc` is after its `CreatedUtc`); and one of
  19 000 on 2026-09-30, removed (a `BalanceChecks` note in `DeletedRecords`).
- **Import batches** (`ImportService.ApplyAsync`), both on 2026-11-26: a bank's CSV
  (`bank.csv`, three entries in November 2026, one in the new category Pets), and a Saldo export
  of another made-up ledger (`other-export.zip`: Utilities › Water, two entries) with "use this
  file's settings too", which changes the savings rate, so `ImportedRows` holds that setting with
  its value before.
- **Sync** (`SyncService` through `FolderCloudConnector` on a temporary folder, a made-up
  passphrase, keys kept in a temporary folder): this ledger ("Fixture PC") and a second made-up
  device ("Fixture phone", thrown away), eleven syncs. Both changed October's Rent and Pay before
  seeing each other's change; the phone's clock was a day on, so its changes won. Rent was then
  put back on this device (1 150, status `PutBack`), and Pay's conflict is `Open` (3 210 kept,
  3 190 lost). `SyncStates`, `SyncDevices` (the phone) and `SyncRows` (183) hold the rest.

`GoldenDatabase050Tests` checks that all of it is there after the update.

**0.6.0's** holds the same as 0.5.0's: 0.6.0 added no table and no kind of row. It is there because
0.6.0's own code wrote it (sync and export changed: the theme stays on each device).

**1.0.0's own** (made from `52ee043`, the tag `v1.0.0`), beside all of 0.5.0's:

- **Amounts given in another currency** (migration `OriginalCurrency`): an entry of 46.00 paid as
  40 GBP (2026-09-20), Broker B valued at 2 610 from 2 400 EUR (2026-09-30), and a balance check of
  18 400 from 17 250 EUR (2026-08-31). The starting balance has the columns too, but 1.0.0 only fills
  them when the main currency is changed, so its row leaves them empty.
- **Savings places** (migration `SavingsPlaces`): a balance check of 17 796 on 2026-10-31, made of
  Bank (17 500), Travel pocket (46, given as 40 GBP) and Cash (250).
- **A vote for OneDrive** that was counted (two settings).

They were written before its syncs, so its sync state holds them too. `GoldenDatabase100Tests`
checks that all of it is there after the update.

## How they were made

With [`tools/golden/make-golden.ps1`](../../../tools/golden/make-golden.ps1), which builds
[`tools/golden/MakeGolden.cs`](../../../tools/golden/MakeGolden.cs) against the release's
`Saldo.Core` and runs it:

```
.\tools\golden\make-golden.ps1 -Version 0.1.0 -Commit 1307897 -Symbol V010
.\tools\golden\make-golden.ps1 -Version 0.2.0 -Commit 417608e -Symbol V020
.\tools\golden\make-golden.ps1 -Version 0.3.0 -Commit 291dcdb -Symbol V030
.\tools\golden\make-golden.ps1 -Version 0.4.0 -Commit e1b5a0a -Symbol V040
.\tools\golden\make-golden.ps1 -Version 0.5.0 -Commit 4793e0a -Symbol V050
.\tools\golden\make-golden.ps1 -Version 0.6.0 -Commit b7d49b6 -Symbol "V050;V060"
.\tools\golden\make-golden.ps1 -Version 1.0.0 -Commit 52ee043 -Symbol "V050;V060;V100"
```

For each, the script:

1. checks the release commit out in a **throwaway, detached worktree** under `%TEMP%\saldo-golden`;
2. **switches that version's default data folder off**: its `AppPaths` (the only code in any
   release that names `%LOCALAPPDATA%`) is patched to throw, and the script stops if anything
   else in the tree names that folder. 0.1.0 has no `SALDO_DATA_DIR`, so this is what keeps it
   away from the real data;
3. builds only `Saldo.Core` of that version (no UI, no exe from `dist/`), with the generator
   compiled in, and runs it on a new file under `%TEMP%\saldo-golden` (with `SALDO_DATA_DIR`
   pointing there too). The generator migrates the new file with that version's migrations
   and writes every row through that version's services (`CategoryService`, `EntryService`,
   `InvestmentService`, `DebtService`, `StartingBalanceService`, `SettingsService`,
   `FormatSettingsService`, `EmergencyFundService`), with a fixed clock;
4. copies the file here and removes the worktree.

Every row is the version's own writing; nothing is inserted by hand. Ids, amounts as stored
text, and the stamps from the fixed clock are the same each run; the `Uid`s are random, and
0.1.0's created and changed times are the moment it ran (0.1.0 read the system clock).

## Adding the next release's fixture

**Every release up to 1.0.0 has its fixture** (above). Each later one gets its own at its release:

1. Add a symbol for it in `MakeGolden.cs` (`V110`), with its release date as "today", and
   write whatever the version brought (a new kind of row, a new setting) under `#if V110`, so
   every row it can hold is in its fixture. Every new migration needs a row that exercises it.
2. Run `make-golden.ps1 -Version 1.1.0 -Commit <release commit> -Symbol "V050;V060;V100;V110"`.
3. Add the version to `GoldenDatabaseTests.Versions` and its figures to `GoldenFigures`
   (take them from the services, then check them by hand).
4. Update the table above, and say in the patch notes' "What happens to your data".

**What 0.5.0's fixture needs for the `ImportBatches` migration** (export and import): write,
under `#if V050`, one import through `ImportService.ApplyAsync` of a small CSV (two or three
entries, one new category), so `ImportBatches` holds a batch and `ImportedRows` its rows; and a
second import, with "Use this file's settings too", of a Saldo export of another made-up ledger,
so `ImportedRows` also holds a changed setting with its value before. Date both within 30 days of
the fixture's "today", or start-up forgets them. The batch tables are bookkeeping, not the
ledger: an export never carries them.

**What 0.5.0's fixture needs for the `Sync` migration** (sync between devices): run, under
`#if V050`, two made-up devices through `SyncService` on a `FolderCloudStorage` in a temporary
folder (as `SyncTestDevice` does), so the fixture's own database has synced: `SyncStates` holds
its device id and counters, `SyncRows` a row per ledger row and carried setting (with version
vectors naming both devices), and `SyncDevices` the other device. Make one conflict before the
last sync (the same entry edited on both), so `SyncConflicts` holds one, and put a second one
back, so one is `Open` and one `PutBack`. Nothing of this is the ledger: an export never carries
it, and the inventory comparison only needs the tables to come through as they were. Never use a
real cloud account or the OAuth ids.

**What 0.5.0's fixture needs for the `BalanceChecks` migration** (balance checks): write, under
`#if V050`, two balance checks through `BalanceCheckService.SaveAsync` (or straight into the
table): one between entries, with an amount that differs from what the ledger adds up to that day
(so the running total jumps), and one before every entry, on or after the starting balance. Then
replace one (save a third on the second's day) so a row has a `ModifiedUtc` after its
`CreatedUtc`, and remove another so `DeletedRecords` holds a `BalanceChecks` note. Pin the running
total, the fund's "what is saved" and the latest check in `GoldenFigures`: from the latest check on
or before the fixture's "today", the running total is that check plus the entries after its day.
`InventoryFigures.FromRows` follows the checks too (`RowFigures.BalanceChecks`, `LatestCheck`).

A migration that changes or removes a stored value on purpose lists itself in
`InventoryComparison.IntendedChanges`; anything not listed there is a difference, and fails.
