# Saldo 0.6.0 — patch notes

6 December 2026 · follows 0.5.0 (26 November 2026)

0.6.0 answers the first feedback from using 0.5.0 with real data
([feedback-2026-11-27.md](feedback-2026-11-27.md), Part 1). **Nothing about how your data is
stored changes**: no update step runs, and a 0.5.0 database opens as it is.

**Updating from 0.5.0:** put the new `Saldo.exe` in place of the old one, or install the new APK
over the old app (never uninstall first: that removes the app's data). Because nothing is
updated, Saldo makes no "before update" backup by itself this time. **Press Settings → Data →
Back up now first**, on each device.

---

## The Ledger

- **Week, Month and Year are the past seven days, month and year**, up to today or a day you
  pick, instead of the calendar week, month and year. **Day is gone.** A calendar month is still
  a custom range away.
- **Clear filters** sits beside the Filter button whenever a filter or a figure opened from
  Analytics narrows the entries.
- **The running total's scale**: "Scale: from zero" (as before) or "Scale: fitted" (from the
  line's lowest to its highest point, so small changes show). One tap under the chart; remembered
  on each device.

## Adding an entry

- **Expense or income** is two buttons now, − Expense and + Income, instead of a drop-down.
- **Ctrl+Enter** is Save and add another.
- **Enter in New subcategory** creates the subcategory; it no longer saves the entry beneath it.

## Back

- **On a phone, Back never closes Saldo.** On the Ledger it clears a filter, or does nothing.
- **Back from a figure opened in Analytics** (or Debt) goes back there, and the Ledger drops
  that figure's filters and returns to the period it showed before. On Windows too.

## Sync

- **Your theme stays on each device.** Light on the PC and Dark on the phone, say: sync no
  longer shares it, and an export no longer carries it. The language and the formats still
  travel. A device still on 0.5.0 keeps its own theme too.
- **A device that already holds data now asks** when it first syncs, over the page instead of
  quietly in Settings: what each side holds, which changed more recently, and Merge both, Use the
  cloud's data, or Decide later. Nothing syncs until you answer. A checked backup still comes
  first.
- **You can see it sync**: a small label at the foot of the page says "Syncing…", or "Sync is
  waiting for you" / "Sync stopped" with a tap to the answer.

## Report a bug

- **Settings → Help → Report a bug** fills in an issue on GitHub (the public Saldo-releases
  page) from what you write, with Saldo's version, your system and, if you tick it, the last lines
  of the log. It opens in your browser; nothing is sent until you press Submit there. You need a
  GitHub account, and anyone can read the issue, so leave out amounts and names.
- **Send, without leaving Saldo** (once Saldo's relay is set up): the report goes to GitHub from
  inside the app, with no GitHub account, and the dialog says which issue it became. **Offline**,
  Saldo keeps the report on the device and sends it by itself the next time it starts with a
  connection. Open on GitHub stays as the other way.
- The boxes of several lines start their text at the top left.

## Smaller things

- On a phone, the scale button sits under the chart's dates instead of over them.
- The Ledger's guide describes the new periods.

## What happens to your data

- **Nothing is changed.** 0.6.0 adds no tables and changes no stored value. Every earlier
  version's data (0.1.0 to 0.5.0) still comes through value for value in the tests.
- **The theme**: each device keeps the theme it has now. Change it on one device and the others
  stay as they are.
- **If anything looks wrong**: Settings → Data → Restore a backup.

## Not done yet

- **A real Android phone** is being tried with this version for the first time with real data.
- Still open from the feedback: the guide highlighting the wrong place when you click through
  the pages fast, or charts that aren't there on an empty ledger; search boxes partly behind a
  phone's keyboard; Lifetime's running total starting with a spike; Ctrl+Z for undo.
