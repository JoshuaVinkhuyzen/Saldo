# Saldo 0.3.0 — patch notes

18 November 2026 · follows 0.2.0 (13 November 2026)

0.3.0 answers the feedback on 0.2.0 ([feedback-2026-11-15.md](feedback-2026-11-15.md)) and
moves Saldo to a new UI framework, so the same app can run on Windows and on Android. It brings
four features you asked for:

- the emergency fund set against what you have saved
- a starting balance
- an interest rate on savings
- debt tracking

**Updating from 0.2.0:** put the new `Saldo.exe` in place of the old one. Saldo backs up your
data before it updates it, and keeps your language, look and formats. Your entries, categories
and valuations are not changed. A built-in **Debt** category is added (see
[What happens to data from 0.2.0](#what-happens-to-data-from-020)).

---

## A new look under the hood: one app for Windows and Android

Saldo was built on WPF, which only runs on Windows. It is now built on **Avalonia**, which runs
on Windows and Android, so the phone version is the same app rather than a second one.

- **Analytics is about three times faster.** The table of categories against time is now drawn
  in one go instead of being built cell by cell. Changing the year or the grouping takes about
  0,3 s where it took about 0,9 s.
- **Saldo starts faster:** about 1,7 s where 0.2.0 took 2,4 s. The exe is 71 MB.
- **The window adapts to its width.**
  - A wide window keeps the sidebar.
  - A narrower one gets a rail of icons.
  - At phone width there is a bar along the bottom, and the cards stack.
  - The window can now be made as narrow as a phone.
- **A new typeface, Manrope**, comes with the app, so Saldo looks the same everywhere.
- **Dialogs open over the page** instead of as separate windows. Esc and Back close them.
- **Android:** Saldo runs on Android (tested on an emulator). On a phone:
  - the Ledger's table becomes a list of cards you tap to open
  - amounts get a number keyboard
  - touch targets are larger

  **No Android build is handed out with 0.3.0 yet**: a few things are still owed (see the end).

The pages, figures and settings are the same as in 0.2.0. If something looks or behaves
differently from before without being listed here, that is a bug: please say so.

## The emergency fund, set against what you have saved

Until now the Emergency fund page said what the fund *should* hold, and nothing about what you
have. It now also guesses what you have saved, and sets the two side by side.

- **"What you have saved"** is a new card. **The guess is the Ledger's running total as of
  today**: everything that came in minus everything that went out. Money you paid into
  Investment or Pension has already left it.
- **It is a guess, and says so** ("by Saldo's count", "about"). Saldo is never told a balance,
  so the guess is only as good as your Ledger is complete.
- It shows how many of your months are covered ("About 4 of your 6 months covered"), a bar with
  one segment per month, the share of the fund, and **what is still to go**. Once the fund is
  reached, it says how much more you have than the fund needs.
- **It estimates when you will reach the fund** at your current pace: the guess plus what is
  left over in an average month of the last 12.
- **If the guess is zero or negative**, there is no bar. The page explains why: most likely the
  money you had before your first entry is missing, and a starting balance (below) fixes that.
- The page no longer says "Advice, not a goal".

## A starting balance

What you had saved when you started with Saldo. Without it the running total starts at zero on
the day of your first entry, and the guess above falls short by everything you already had.

- **It is neither income nor expense.** It starts the running total, and so counts in what you
  have saved. **Nothing else changes:** Income, Expense, Left over, Analytics, the emergency
  fund's average month, Investments and Debt all leave it out.
- **You can give one when you like:**
  - in a new, optional step of the first-time setup ("What do you have saved now?")
  - from the empty Ledger
  - from the line under the running total ("Starts from € 4.000,00 on 2023-12-31")
  - from the Emergency fund page
- **There is one, and you choose its date.** You can change it or remove it at any time. It
  cannot be dated in the future.
- It is not a row in the Ledger's table, and has no category.

## An interest rate on savings

- On the Emergency fund page you can enter your savings account's **yearly interest rate**
  (0 to 30 %). Saldo shows **what it earns in a year** ("At 2,5 % this earns about € 350 a
  year") and counts it in the estimate of when you reach the fund.
- **Saldo never adds interest to what you have saved by itself.** Enter the interest you
  actually receive in the Ledger as income. That way the running total stays exactly what your
  Ledger says, and nothing is counted twice.

## Debt tracking

A new **Debt** page, beside Investments, built the same way. Each debt (a student loan, a car
loan, a mortgage) is a subcategory of a new built-in **Debt** category, just as brokers and funds
are subcategories of Investment.

- **Add a debt** with what you owe and since when, and optionally the loan's yearly rate.
- **Paying it off happens in the Ledger:** add an **expense in Debt** and choose the debt. An
  entry in Debt must say which debt it is for.
- **Balance updates** are what the lender says you owe on a date, from a statement. They are how
  interest and fees reach Saldo, just as valuations do for investments.
- **The figures:** what you owe now, what you have repaid, and **what it has cost so far**
  (interest and fees). You can see one debt at a time, or all of them together.
- **The chart falls:** what you owe over time, then an estimate of **the month it is paid off**
  and the interest still to pay. For one debt, a second line shows **paying € X more a month**.
  If your repayment doesn't cover the interest, the page says so plainly.
- **Repayments count in the emergency fund's average month**, because you would still have to
  pay them in an emergency. Money you invest is left out, as before.
- **Start a new loan with a balance update, not as income.** Money you borrow on an existing
  debt can be entered as income on that debt. But a whole new loan entered that way would show
  as a large income in Analytics.

## Fixed

- **The Ledger left open overnight kept showing yesterday's month.** "This month" now moves on
  with the day. A period you picked on purpose stays where it is.
- **The running total counted an entry dated ahead** before its day. It now waits for that day,
  like every other figure.
- A drop-down that still needs a choice (the category in the entry dialog, for one) is now
  outlined like any other field that needs attention.

## What happens to data from 0.2.0

- **A backup is made** before the update (a "before-update" backup; the last three are kept).
- **A built-in Debt category is added.** If you already have a category called "Debt" (or
  "Schulden", or "Utang"), Saldo adopts it instead of adding a second one. Entries in it from
  before 0.3.0 have no debt chosen, so the Debt page counts them nowhere, and says how many there
  are so you can open them in the Ledger and choose one.
- **No starting balance is set.** Add one from the running total or the Emergency fund page.
- Your language, theme, formats and every other setting stay as they were.

## Not done yet

- **Android:**
  - the on-screen keyboard can cover a dialog
  - "Open folder" does nothing on a phone
  - restoring a backup hasn't been tried on a real device
  - some texts still say "Windows"
  - there is no app icon
- **Small animations from 0.2.0 that are not back yet:**
  - the sliding highlight on the period pills
  - the fade when Analytics reloads
  - the Ledger's placeholder rows while it loads
  - the running total's line drawing itself in
- **Screen readers:** the cells of the Analytics table cannot be read one by one yet.
