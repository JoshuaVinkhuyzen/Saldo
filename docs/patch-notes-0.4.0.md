# Saldo 0.4.0 — patch notes

21 November 2026 · follows 0.3.0 (18 November 2026)

0.4.0 is a **polish release**. It answers the feedback on 0.3.0
([feedback-2026-11-20.md](feedback-2026-11-20.md)): Joshua's own three points, and what two
checks of 0.3.0 found on Windows and on an Android emulator. It adds no new features. It is the
first version with **an Android app to hand out**.

**Updating from 0.3.0 (or earlier):** put the new `Saldo.exe` in place of the old one. **0.4.0
does not change how your data is stored**, so nothing in it is converted. Saldo still makes its
daily backup, and keeps your language, look and formats.

---

## A new typeface: Open Sans

Manrope, which came with 0.3.0, didn't suit Saldo's soft look. **Saldo now uses Open Sans**, a
softer typeface close to the Segoe UI that 0.2.0 had. It is the same on Windows and Android.
It was chosen from six candidates, compared side by side on the same pages.

## A new app icon

Saldo has an icon of its own: a white **S** on Saldo's green, like the badge at the top of the
sidebar. It is on the Windows exe, the window's title bar, the Android launcher and the start-up
screen.

## Analytics: every amount shows its currency

- **The table of categories against time no longer drops the currency symbol.** When full
  amounts don't fit, it rounds to whole amounts, as before, but now keeps the symbol: `-€ 1.580`
  where 0.3.0 showed `-1.580`. Because whole amounts with a symbol are wider, a year by month
  now fits from a window about 1450 pixels wide, and scrolls sideways below that.
- The note saying amounts are rounded now sits **above** the table, where you see it.
- The totals row shows the exact amount when you point at it, like every other row.
- The value axes of the Investments and Debt charts show the currency too.
- A new, empty ledger opens Analytics on "All years" without the Group by choice, and says
  nothing is recorded yet.

## Sliders follow your hand

The emergency fund's months slider and Investments' years-ahead slider now **update the page
on every step while you drag**, not only once you let go or pause. On a phone, the fund's
slider also has **− and +** to move a month at a time.

## Fixed

- **A language picked in the first-time setup now reaches the whole app at once.** In 0.3.0 the
  theme step and the Ledger's period buttons stayed in the old language until a restart.
- **After an update from 0.2.0, the Debt page now always says** how many old "Debt" entries have
  no debt chosen, even before you add a debt. A link opens exactly those entries in the Ledger.
- **A savings rate outside 0–30 % is no longer quoted** beside the box. Until it is put right,
  the page uses no rate at all.
- **The recovery screen** for data from a newer Saldo now speaks your language and uses your
  theme.
- **The running total:**
  - its pointer readout no longer stays behind when you change the period
  - a starting balance with no entries is drawn level, not as a slope from zero
- **Debt:**
  - a balance update can no longer be dated before a debt's first one
  - saving a balance update or valuation on a day that already has one now says it replaced the
    earlier one (Undo brings it back)
  - Settings → Categories calls a debt's balance updates by that name
- **Dutch:** the Debt page now says *je*, like the rest of Saldo, instead of *u*.
- **A figure that didn't change now follows a new currency at once.** An Income of 0 used to
  keep the old symbol.
- **"Save a copy…"** no longer names the file `.db.db`.
- **The icon rail** no longer breaks "Investments" in two.

## Smaller improvements

- **The Debt page says that a new loan starts with a balance update**, not as income. Entered
  as income, a loan shows up in Analytics as a large income.
- After **+ Add debt**, the page shows the new debt, and names already in use are no longer
  suggested.
- On Lifetime, the Ledger says when the line starts earlier because of a starting balance.
- "Add entry" and "Edit entry" are written like every other title.
- The first-time setup shows three languages to a row.
- Help → Getting started mentions the starting-balance step.
- The emergency fund's page guide no longer covers the line it explains.
- Quotes around names are the same everywhere.

## Android

Saldo has run on Android since 0.3.0. **0.4.0 makes it fit to hand out.**

- **Reopening Saldo after Back no longer shows an empty page.**
- **Dialogs move above the keyboard** and scroll, so Save can always be reached. On a phone a
  dialog opens with the keyboard down.
- **Back** closes a dialog first, then goes to the Ledger, then leaves the app.
- **The phone stays upright.** Landscape comes later, with a layout made for it.
- **Share the log and a copy of your data** from Settings, through Android's share sheet. This
  replaces the folder buttons a phone can't use. Send the log along with a bug report.
- **Every page fits a phone, down to 360 dp wide:**
  - **Investments and Debt** show holdings, debts, valuations and balance updates as cards, each
    saying which holding or debt it belongs to. Tap one to open it.
  - **Analytics:** swipe sideways through the periods. Two are always in view, and the page
    comes back where you left it.
  - **The Ledger** scrolls as one page, so your entries get the screen. All six period buttons
    are visible, and a custom range fits.
  - **Smaller fixes:**
    - Settings, the filter, the restore list and the chart legends no longer cut off their text
    - the colour dots in Categories are big enough to tap
- **Saldo starts about twice as fast**: it is now compiled ahead of time.
- The navigation bar follows the Dark and Midnight themes.
- Texts that said "this computer" or "Windows" now say "this device".

## What happens to your data

- **Nothing is converted.** 0.4.0 reads and writes data exactly as 0.3.0 does.
- **Coming from 0.2.0 or 0.1.0?** The update to 0.3.0's form happens as before, with a backup
  first. See [patch-notes-0.3.0.md](patch-notes-0.3.0.md).

## Not done yet

- **A real Android phone** hasn't been tried, only the emulator.
- **Landscape on a phone**, as a setting: in 0.5.0.
- The four small animations from 0.2.0, and the Analytics table's cells for screen readers.
- The cash-flow and per-category bar charts still show their amounts only when you point at
  them.
