# Saldo 0.2.0 — patch notes

13 November 2026 · follows 0.1.0 (11 November 2026)

0.2.0 is the answer to the feedback on 0.1.0
([feedback-2026-11-11.md](feedback-2026-11-11.md)): the bugs found by using it, the mistakes
found by reading the code, and two bugs Joshua found himself. Nothing was added for its own
sake, with one exception that was asked for: a backup can now be put back from inside the app.

**Updating from 0.1.0:** use the new `Saldo.exe` in place of the old one. Saldo makes a backup
before it updates your data, keeps your language, look and formats, and tidies a few things
once (see [What happens to data from 0.1.0](#what-happens-to-data-from-010)).

**Some figures will differ from 0.1.0.** That is on purpose: several were worked out wrongly.
[Figures that changed](#figures-that-changed) lists every one.

---

## The two bugs Joshua reported

- **The language drop-down kept saying "English" after switching to Dutch.** The translator
  that puts Dutch into the screens was also rewriting text that comes from data, and then held
  on to it — so the drop-down's own field got stuck. It now only touches text that was written
  as text. The same fault could have frozen any name that happens to read like one of Saldo's
  own words (a category called "Other", say); that is gone with it.
- **The currency list stayed open** when you scrolled the page or switched to another tab. It
  now closes when you scroll outside it, click elsewhere, switch tab or page, move the window,
  or press Esc. Scrolling inside the list still works. The Ledger's period calendar and the date
  fields got the same treatment.

## Fixed

### Typing amounts and dates

- `12.50` is read as 12,50, not 1.250,00. A dot or a comma before one or two digits is the
  decimal sign, whichever your format uses; `1.250` and `1.234,56` still mean what they say.
- Under the amount box you now see what Saldo understood (`= € 12,50`) while you type.
- An amount can be at most € 999.999.999.999,99. In 0.1.0 one absurd number stopped the Ledger,
  Analytics and the Emergency fund from opening at all.
- Amounts are stored as whole cents. `1,239` becomes € 1,24 and stays that; totals no longer
  drift from the rows you see.
- `0`, `-5` and `abc` each get a message that says what is wrong.
- A date you type is read loosely — `11-9-2026` is understood where the format is `2026-09-11`
  — and a text that is no date stays in the box, outlined, with a line saying how to write one.
  It used to snap back to the old date without a word.
- A date in the future asks first ("12 November 2031 has not happened yet. Save the entry with
  that date?"), so a mistyped year no longer stretches the charts or opens Analytics on an
  empty 2031.
- The entry dialog opens with the cursor in Amount, and Esc closes it (and the valuation dialog).
- After a failed save, the old "Added …" line no longer stays above the error.

### Ledger

- **Usable at the smallest window size.** The period pills and "+ Add entry" stay in one fixed
  row in every period; the running total shrinks and then folds away when the window is short
  (it can also be folded by hand); the table keeps its amount and its buttons on screen.
- The cards and the pills no longer jump when you switch between Day, Week, Lifetime and Custom.
- **Amounts are signed and coloured** — `+€ 2.500,00` in the income colour, `-€ 12,50` — so the
  Type column is gone. "Left over" turns to the expense colour when it is negative.
- **Column headers sort.** Click DATE or AMOUNT, and again for the other way round.
- **Click a category or subcategory in the table to filter by it.** The filter dialog has a
  search box over its category list.
- The running total has a scale beside it (top and bottom) and the period's dates under it.
  "Not enough entries to draw a line" is gone: the line starts with your first entry.
- **Save and add another** has Undo, the Ledger behind the dialog updates as you go, and the
  button reads "Close" once something was saved.
- A drill-down from Analytics is titled ("Food · Mar 2026"), has a **Back to Analytics** button,
  and no longer shows the whole balance beside one category's entries.
- An empty ledger says "No entries yet" with an "Add your first entry" button.
- Enter opens the selected row and Delete removes it (with Undo, as before).

### Analytics

- **The table fits the window.** Amounts are shown in full when they fit, as whole numbers when
  they do not (the exact amount is in a tooltip), and only a year of weeks scrolls sideways —
  with the Total column frozen beside the names and a scroll bar at the top of the table too.
- Income is in the income colour in the table and its totals.
- The expand arrows are real buttons, and rows without one line up with the rows that have one.
- Changing the year or the grouping is much quicker (about 0,6 s for a year of weeks, where it
  took up to 2 s), and holding an arrow key in the Year list no longer reloads on every step.
- A chart with a single bar has its label under the bar.
- Week columns belong to the calendar year: the weeks at either end are cut at 1 January and
  31 December, so a cell and the entries behind it agree.
- The page opens on this year (or the latest year before it), not on a year in the future.

### Investments

- Rates and the monthly amount that cannot be used are **outlined, with a line saying why**:
  out of range, not a number, or in the wrong order (conservative must not be above expected).
  They used to be ignored silently.
- `2.5` typed as a rate is 2,5 %, not 25 %.
- **History only** shows the chart without the years ahead, so real data is not squeezed into
  the left fifth.
- **+ Add holding** adds a broker, fund or pension scheme without leaving the page.
- The mouse wheel no longer gets stuck over the valuations list.
- Edit and Delete in that list are icons, so nothing is cut off in Dutch; the "Worth now"
  caption wraps instead of being clipped.
- A valuation of `0` asks first; a valuation dated in the future is kept but not counted until
  that day.

### Emergency fund

- **The slider does one job.** It sets the months of coverage. The average month is always
  taken from the last 12 months, so dragging no longer moves "per month".
- **A short history gives a sensible figure.** With less than a year of entries the average
  comes from the history there is (never less than one month), and the page says so: "Worked
  out from the 9 days of entries you have so far".
- "Where it goes" shows amounts per month, like the rest of the page.

### Settings

- **Categories is lighter.** One line per category: arrow, colour, name, how much it is used,
  and the one action that applies — Archive when it has entries, Delete when it has none. The
  colour swatches are behind the arrow. Saving says so.
- **Archived categories and subcategories can be restored**, and a name that clashes with an
  archived one says that, instead of "already exists" about something you cannot see.
- `groceries` and `Groceries` count as the same name.
- The three theme cards sit in one row; the languages that work are listed first, and the
  language list opens from its top.
- The page guides put the page back where it was scrolled when they end.

### Language

- Everything new is in Dutch as well, and so is what was missed in 0.1.0: "Everything", the
  drill-down banner, "(none)" in the table, "Expense" in the filter summary and every error
  message.
- Error messages are plain sentences. `Category name cannot be empty. (Parameter 'name')` is
  no more.

### Keyboard and screen readers

- Tab passes a table in one step instead of walking through every cell.
- Screen readers get names and values: "2026-11-05, Food › Lunch, -€ 12,50" rather than
  `Saldo.Core.Entities.Entry`.
- Dialogs have no maximise button; the one-off choice is a switch like the others.

## New

- **Restore a backup** (Settings → General → Backups). Choose a backup from the list, or a file
  you keep elsewhere. What is in Saldo at that moment is set aside as a backup first, so a
  restore can itself be undone; Saldo then restarts on the restored data.
- **Back up now** and **Save a copy…** (to a USB stick or a cloud folder).
- **When the data cannot be opened** — a damaged file, or one written by a newer Saldo — Saldo
  no longer just fails to start. It says what is wrong and offers: restore a backup, start
  with empty data, or close. The file that could not be opened is kept beside the backups.
- **Starter categories.** The first-time setup offers a handful of common categories in your
  language (Groceries, Home, Transport, …), so the first entry has somewhere to go. Nothing is
  preselected in the entry dialog any more — it used to be Investment.
- **A new ledger starts from Windows.** The language follows Windows when Saldo speaks it, and
  the separators and date format follow the Windows region; the setup shows what that looks
  like. (Choosing US dollar used to give `$ 1.234,56`.) Existing data keeps its own settings.
- **Opening balance** is its own kind of entry: money that was already in a holding before you
  started. It counts as paid in, but not as spending.
- **A log.** Settings → Help → "Open the log folder". If something goes wrong Saldo says so and
  carries on, and the log says what happened. It holds no amounts or names from your ledger.

## Figures that changed

These were wrong in 0.1.0, so the numbers on your screen will move.

| Where | 0.1.0 | 0.2.0 |
|---|---|---|
| Emergency fund | Expenses over the chosen months, divided by those months — far too low with a short history, and "per month" moved with the slider. | An average month of the last 12 months (or of the history there is, at least one month), times the months of coverage. |
| Ledger, Analytics, Emergency fund | An opening balance was a € 50.000 expense: it sank the running total, "Left over", the table and the expense donut. | Opening balances are left out of every cash-flow figure. They still count as paid in on Investments. |
| Investments · paying in per month | Averaged everything of the last 12 months over 12, opening balances included. | Opening balances left out; averaged over the months since your first payment when that is less than a year. |
| Investments · worth and gain | A holding never valued counted as a total loss; money paid in after the last valuation likewise. | A holding is worth its latest valuation plus what was paid in since; one never valued counts at what was paid. |
| Investments · paid in | Withdrawals were not taken off, so selling made the gain fall. | Paid in is what went in minus what came out. |
| Investments · estimates | Started at the last valuation date, so "in 10 years" could end eight years from now. | Start today. |
| Investments · growth so far | Skewed when one holding was valued later than another. | Each holding is followed up to its own latest valuation. |
| Analytics · weeks | The first and last week of a year reached into the neighbouring year, and the drill-down showed entries the cell had not counted. | Weeks are cut at the year's ends. |
| Everywhere | Two rounding rules, a cent apart now and then; `-€ 0,00` could appear. | One rule (a half rounds away from zero), applied when an amount is stored. |

## What happens to data from 0.1.0

On its first start 0.2.0:

- makes a backup marked "Before an update";
- gives every entry, category, subcategory and valuation a permanent identity (groundwork for
  using Saldo on more than one device — nothing you will notice);
- recognises the opening balances 0.1.0 booked as ordinary expenses on Investment and Pension
  holdings, and marks them as opening balances;
- removes the category "Uncategorized" if nothing uses it (0.1.0 created it and never used it);
- rounds amounts stored with more than two decimals, and caps any above the new maximum.

Deleted entries are now removed for good 30 days after they were deleted. Until then Undo and
a restore still have them.

## Under the hood

- **Backups** are made on the first start of each day and before every update, not at every
  start (ten restarts used to erase every older backup). Kept: 10 daily, 3 before an update,
  3 before a restore, 5 made by hand. The data is checked before it is backed up.
- **Only one Saldo per data folder** can run; a second one brings the first to the front.
- **Nothing reads or writes the database on the window's own thread** any more, pages load
  once per visit instead of twice, and a change no longer reloads all four pages — each
  reloads when you next open it. Analytics reads the entries once instead of three times.
- **Core checks what it is given**: the amount, a sane date, that the category exists and the
  subcategory belongs to it, and how long a description or a name may be.
- **For the move to Avalonia and Android**: rows carry a permanent id, a changed-at stamp and
  a record of what was deleted; the view models no longer use any WPF type (sizes are
  fractions, dialogs are awaited, the clock, the theme and the file pickers come in through
  interfaces); the data folder is handed in rather than fixed. Set `SALDO_DATA_DIR` to run
  Saldo, or the seed tool, on another folder.
- The generic host is gone: Saldo needs dependency injection and nothing else of it.
- 292 unit tests (172 in 0.1.0), running in parallel again.

## Not in this version

- **Bringing in history (CSV or Excel import)** — set aside on purpose for now.
- **Amounts as whole cents in the database** (review item D10). Rounding is now enforced where
  amounts are stored, which removes the problem it was meant to solve; changing the column
  type can still be done later, and would get in the way of currencies with three decimals or
  none.
- **Moving the view models into a project of their own** (review item F1). They are ready for
  it — no WPF type is left in them — but the move itself touches every screen and is better
  done as a change of its own.
- Checking Entity Framework under Android's trimmer (F10). The pinned SQLite package does have
  Android builds.
- Still open from before: a setting for the first day of the week, text search, the one-off
  threshold rule, and the stubs under Settings → Help.

## Known issues

- Category names you typed yourself, and currency names, are not translated — they are data.
  The built-in Investment and Pension get the language you choose in the first-time setup, and
  can be renamed.
- Checked by code and tests but not by hand in this round: Tab, Enter and Delete in the tables,
  restoring from a file chosen with "Choose a file…", "Save a copy…", the message for data
  from a newer version, the first-time setup and the restore dialog in Dutch, and a pass over
  the Midnight theme. Everything else in these notes was driven in the running app — in
  English and in Dutch, on seeded data, on an empty ledger and on a copy of a 0.1.0 database.
