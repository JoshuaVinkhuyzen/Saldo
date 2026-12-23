# Saldo's screens

How each page looks and behaves, as built. **Read the section for a page before changing it**,
and update it in the same change. The rules every page shares (loading, view models, popups,
scrolling) are in [CLAUDE.md](../CLAUDE.md) under "How the views work".

---

## Narrow windows and phones (the Avalonia UI)

Every page adapts to the width (2026-11-17). The shell sets one of three size classes:

- **Wide** (1100 or more): the sidebar, as before.
- **Medium** (640 to 1100): an **icon rail**, each destination an icon with its name small
  under it; pages have tighter margins.
- **Short** (below 520 high, beside Wide or Medium; 0.5.0): a phone on its side, or a low window.
  See "A phone on its side" below.
- **Narrow** (below 640, a phone): **a bottom bar** with the five destinations and Settings, one
  page at a time. Since Debt (0.3.0) the bar shares its width fairly (`Controls/FairRow`): each
  name as wide as it needs plus an equal part of what is left, so "Investments" and "Instellingen"
  stay whole at 360 wide in the twelve languages; on a narrower screen the widest names
  ("Emergency fund") take two lines first.

A row of buttons **wraps** when its words are long (a dialog's Cancel and Save, the buttons under a
card's title), so Save can always be reached at 360 wide in every language.

Rows of cards (the Ledger's totals, Emergency fund, Investments, Debt, the Analytics charts) sit side
by side while each has room, and **stack** when it does not. The Ledger keeps its three totals
in one row even on a phone, their figures drawn smaller; its running total keeps to its smallest
height there. **On a phone the Ledger's table becomes a list of cards**: category and
subcategory, date and description (a long one ends in "…" before the amount), the signed
amount, and a delete button; a tap opens the entry. On the Emergency fund the "Count one-off
purchases" switch moves under the slider, and does so on every window under 1100 wide too
(0.5.0): beside the slider and its months it overprinted them at about 750. Dialogs are never wider than the screen. On a touch
screen every button, field and pill is at least 44 points tall.

**Tables become cards on a phone** (0.4.0, bugs A-M3 and A-M4). A table squeezed into a phone's
width overprinted its headers and amounts, so below 640 wide each row is a card instead (the
table stays on a wider window; `WideOnly` and `NarrowOnly` in `Themes/Saldo.axaml`):

- **Investments' holdings**: the name and its portfolio, worth and gain on the right, and "Paid
  in € 7.050,00 · last valued 2026-11-21" under them, with the row's note.
- **Debt's debts**: the name (with **Paid off**), what is owed on the right in the expense colour,
  "6,9 % a year · updated …", "Repaid … · Cost so far …", the note, and the edit button.
- **Valuations and balance updates**: the holding or debt in bold, so two on one date are told
  apart, then the date and the note; the value on the right and a delete button. A tap opens it.
  The list is as long as it needs to be and the page scrolls, never a box inside the page.
- A card's title keeps the line to itself: its buttons (Rename or remove, + Add holding, + Add
  valuation, + Add debt, + Add balance update) go under it, so "Holdings" is never cut to "Hold".

**Keyboard shortcuts** (0.5.0; Windows, and any hardware keyboard):

- **Ctrl+N** opens Add entry from any page, as the Ledger's + does; the page on screen stays where
  it is. **Ctrl+F** opens the Ledger's filter; from another page it goes to the Ledger first, so
  Apply lands on the entries it filters (Back returns to the page it was pressed on).
- Neither fires while a dialog is open (Esc closes it first), while a guide is showing, or while
  one of them is already opening (a key held down opens one dialog). They need **Ctrl and the
  letter alone**: AltGr arrives as Ctrl+Alt and types a letter on some layouts. A text box uses
  neither, so they work with the cursor in one. Backspace (back a page, not in a text box) and the
  mouse's side buttons were there before.
- They are learnt from the **tooltips** of the + Add entry and Filter buttons ("Add entry
  (Ctrl+N)") and from **Settings → Help → Keyboard shortcuts**, shown only where there is a
  keyboard (`IPlatformService.HasKeyboard`; Android says no).
- **Ctrl+S** (after 0.6.0) syncs now, as Settings → Data → Sync now does, and says how it went,
  since the user asked: the sync indicator says "Syncing…", then **"Synced"** for three seconds.
  The first time both this device and the cloud hold data it asks how to join, as sync always
  does. A failure is said in a message: "Sync didn't go through" with the reason, or, where sync
  needs the user (signed out, a changed passphrase, a newer Saldo elsewhere), "Sync stopped" with
  **Open Settings**. **Sync not set up** (no Google Drive, or no passphrase on this device): "Sync
  isn't set up", how to set it up, and **Open Settings** (the Data tab) or Later. Like the others
  it does nothing while a dialog is open, so a dialog's own keys are never taken over. Its
  tooltip is on Sync now ("Sync now (Ctrl+S)").
- **Ctrl+Z** (after 0.6.0) takes back what the page on screen offers to undo, as its toast's
  **Undo** does: in the Ledger an entry added, changed or deleted and a change of date; in
  Investments and Debt whatever their toasts offer. **Only while the toast shows** (six seconds),
  and only the page on screen: nothing is undone out of sight. With no toast it does nothing. In
  a text box it is the box's own (the typing is taken back), and like the others it does nothing
  while a dialog is open. Its tooltip is on each toast's Undo ("Undo (Ctrl+Z)").
- Code: `MainViewModel.NewEntryCommand`, `ShowFilterCommand` and `UndoCommand` (which asks the
  page's `PageViewModel.UndoFromShortcutAsync`), and `CloudSyncViewModel.SyncFromShortcutCommand`,
  called from `ShellView.OnKeyDown`.

**A phone, in particular** (0.4.0):

- **Upright unless the user chooses** (0.5.0): Settings → General → Screen offers **Portrait**
  (the default, as in 0.4.0), **Landscape** and **Follow the phone**; see "A phone on its side".
- **Back** closes a dialog, a popup or a guide first. Then, from any page other than the Ledger,
  it goes to the **Ledger**. **It never closes Saldo** (0.6.0, feedback-2026-11-27; until then
  Back on the Ledger left the app): from a drill-down it returns to the page the figure was
  opened on (Analytics, Debt), and the Ledger drops the drill-down and its filters, back to the
  period it showed before; on the Ledger it clears a filter if there is one, and otherwise does
  nothing (Home leaves). It does not walk back through every page seen. On Windows, Backspace and
  the mouse's side buttons still go back a page at a time; leaving a drill-down that way ends it
  too.
- **The keyboard.** A dialog opens with the keyboard down, so it is seen whole first; a tap on a
  field brings the keyboard up (with a mouse and keyboard, the first field takes the focus as
  before). While the keyboard is up, **everything Saldo shows ends above it** (after 0.6.0,
  `Controls/KeyboardRoom`; until then only the dialogs did): the page, the dialogs and the lists
  that drop down over them. The bottom bar is left out meanwhile, so the page has its room. The
  field being typed in is scrolled into sight; a dialog taller than what is left scrolls, Save
  included a swipe away. **A search box stays where it is while typing**: the currency list and
  the filter dialog's categories keep their height when fewer are found, and the filter dialog's
  box comes with its first results (`KeyboardRoom.Below`).
- **The system's bars** follow the theme: the status bar takes the page's ground, the
  navigation bar the bottom bar's colour.
- **Reopening** after Back, or after the phone changes its display size, shows the page as it
  was (in 0.3.0 it came back blank but for the bottom bar).
- **The Ledger scrolls as one** (A-M6): heading, pills, totals, running total and entries are
  one page, so once the totals have gone by the entries have the whole screen (in 0.3.0 they had
  a box about 3½ cards tall). The running total stays unfolded at its smallest height; it
  scrolls away with the rest. The list is still virtualised (only the cards in view are built),
  and a wider window keeps the page fixed with only the table scrolling.
- **The period pills wrap** (W-M1): all six are always in sight, on two rows where they need it,
  and **+ Add entry** moves up beside the heading to give them the row. A custom range's From
  and To share the phone's width, so both fit 360 wide (A-M7).
- **The pivot swipes** (A-M5): a finger moved sideways scrolls the periods, and glides on when
  let go; one moved up or down scrolls the page. The Total scrolls with the periods, after the
  last, and long names end in "…", so two periods are always in view (with the Total frozen
  beside the names, a 360 wide phone had room for none). Year and Group by fit one row, and the
  search (0.5.0) takes the whole width under them. Each
  pie stands above its legend, so the names are whole (beside it they were cut to "…").
- **The fund's slider** has − and + beside it, a month at a time (A-L8: a month of the track
  is about 15 px on a phone), and the slider takes the card's width with the months shown
  beside its caption.
- **Settings → General**: the six fields of Amounts and dates sit two to a row while each has
  300 wide, one under the other on a phone (each was half a phone wide, its text cut), and the
  language list takes the card's width.
- **Settings → Categories**: a colour swatch is a 44-point target, the swatches wrapping; the
  name boxes are narrower, how much each is used ("96 entries") moves under the name, and **Add
  category** and **Add subcategory** go under their boxes when there is no room beside them
  (A-L4).
- **Dialogs**: the restore list puts the backup's kind and size under its date (A-L3: the date
  ran under the kind); the filter dialog's hint wraps, its two amount boxes are narrower and its
  one-off pills wrap (A-L5).

**A phone on its side** (0.5.0; bug A-H3 in 0.3.0: the rail could not reach Emergency fund or
Settings, and the Ledger showed no entries):

- **The setting**: Settings → General → **Screen**, a card shown only on a phone or a tablet
  (Windows just resizes): "Which way up Saldo is shown. Follow the phone turns with it, unless
  auto-rotate is off on the phone." Three pills, **Portrait**, **Landscape**, **Follow the
  phone**; a choice applies at once and is remembered. Landscape is either way round. Saldo
  starts the way last chosen.
- **Turning keeps everything**: the page, where it was scrolled, an open dialog with what was
  typed in it, and the keyboard.
- **The side** (a phone on its side is about 870 × 380, so Medium width and Short): no badge, and
  each destination one row, its icon beside its name, so all six fit the height with Settings at
  the foot. Should even that not fit, the destinations scroll.
- **Pages**: the frame is tighter and the title smaller, and the line under a page's title that
  says what the page is for (Investments, Debt, Emergency fund, Settings) is left out, because a
  page's header stays in place while the page scrolls under it.
- **The Ledger scrolls as one**, as on a phone upright, and shows its entries as cards; the
  running total keeps its chart at its smallest rather than folding it away.
- **The Emergency fund**: "Count one-off purchases" goes under the slider (beside it, it
  overprinted the months).
- **Dialogs** stop above the keyboard, which takes about 60 % of a landscape screen: the field
  being typed in stays in sight and the rest scrolls, Save a swipe away. The setup's currency
  search keeps its box and two results above it. **The setup** drops its fixed height (one
  height for every step), which was more than the screen.
- **A tablet** on its side (1280 × 800) is Wide and not Short: the sidebar and the table, as a
  Windows window of that size. A Windows window lower than 520 gets the Short layout too.

## Ledger

Top to bottom, each in its own row so nothing moves between periods:

1. the heading
2. the period pills, with **+ Add entry**
3. one fixed-height row holding whichever applies: the period picker, Lifetime's span in
   words, a custom range's From and To, or the drill-down banner
4. the three cards
5. the running total
6. the filter row
7. the table

**The periods** (0.6.0, feedback-2026-11-27) are **Week, Month, Year, Lifetime and Custom**. Day
is gone (hardly used, and one pill fewer). **Week, Month and Year are the past one**, up to and
including today: the past seven days, the month from the day after the same day a month back
(on 6 December, 7 November to 6 December; on 31 March, 1 to 31 March), the past twelve months.
So early in a month the page is never nearly empty. The first day of the week no longer moves
the Ledger's Week (it still drives Analytics' week columns and the calendar).

**The heading** names the period: "Past month" (or "Past week", "Past year"), "The month up to
20 March 2025" when another last day is picked, "Everything" for Lifetime, and **"Food · Mar
2026" for a drill-down** from Analytics. The drill-down banner has **Back to Analytics** (Backspace and the mouse's side
buttons work too), and the running total is hidden there, as it is not one category's.

**The period picker** (`Controls/PeriodPicker`) picks **the period's last day** (0.6.0): the
field shows the dates ("7 Nov – 6 Dec 2026"), the calendar picks a day whatever the pill, and
it sets `AnchorDate`. It is hidden for Lifetime and Custom. **Every pill means the period up to
today**, even when it is already selected (Joshua, 2026-11-09). **A page left open overnight
moves on with the day** when the period shown ended on the day before; a period picked on
purpose stays. The
pills are `Controls/SelectionPill`, labelled through `Tr`.

**The table** binds to `EntryRow`s, not entities: each column has the value it sorts by and the
text it shows.

- **Headers sort.** Amounts are **signed and coloured**; there is no Type column.
- **Clicking a category or subcategory filters by it.**
- One-offs are a dashed, faint underline with a tooltip; an opening balance is muted and says
  it is not in the totals.
- Double-click or Enter opens a row; Delete removes it. Edit and Delete are icon buttons.
- Description gives up its width first as the window narrows, then Subcategory and Category
  shrink; **at the smallest window the description is left out** so the amount and the buttons
  stay on screen (`LedgerView.FitColumns`).
- An empty ledger says "No entries yet" with an "Add your first entry" button and, while there
  is no starting balance, "Already have savings? Saldo can start the running total from them."
  with **Add starting balance**; an empty period or filter says that instead. A starting balance
  alone leaves the Ledger empty (it is not an entry).

**Feedback on entries.** A just-added, edited or restored entry is scrolled into view and
**glows**. **Delete has no confirmation dialog**: the row fades out, and an **"Entry deleted: …
Undo"** toast stays for six seconds. Undo is the safer guard; a reflexive "Yes" protects
nothing. **An entry added or changed** (after 0.6.0) gets the same toast once its dialog closes:
"Entry added: € 12,50 · Food", "Entry changed: € 40,00 · Travel", or "3 entries added" after Save
and add another (Undo takes back every one still standing). Undo of a change puts every field
back as it was. Ctrl+Z is the toast's Undo.

**Changing the date of several entries at once** (after 0.6.0; Joshua, 2026-12-06: entries saved on
the wrong day). **Select**, at the right of the filter row, opens a **selection bar** above the
entries: "3 entries selected", **Change date…**, **Select all** (every entry shown, so the period
and the filter narrow it) and **Done**.
- **Picking**: on a wide window the table's own selection, Ctrl-click and Shift-click (and
  Ctrl+A); in select mode a plain click picks a row or puts it back, and a double-click doesn't
  open it. Picking two rows with Ctrl or Shift shows the bar without pressing Select. On a phone
  (and a short window) a tap on a card picks it in select mode: the card is washed in the accent
  and ticked. Out of select mode a tap opens the entry, as before.
- **Back** on a phone ends picking before anything else.
- **Change date…** opens a small dialog: "Change the date of 3 entries", one date (starting on
  the date they share, or today), and what they are on now. A date ahead is asked about, as in
  the entry dialog. **Only the date changes**; all of them move in one transaction or none do
  (`IEntryService.SetDatesAsync`), each with a new change time so sync carries it. No migration.
- After it: select mode ends, and a toast **"3 entries moved to 5 Dec 2026 · Undo"** stays six
  seconds, like a delete's. Undo puts each entry back on its own date.

**The filter is a dialog** (`EntryFilterWindow`), opened by the Filter button or **Ctrl+F**, which reads
"Filter · 2" when two parts are set; the filter is spelled out beside it. **Clear filters** (0.6.0,
feedback-2026-11-27) sits right beside the Filter button, as well as in the dialog, whenever
anything narrows the entries: it clears the filter (a drill-down's search included), and with
no filter left it ends a drill-down, back to the period shown before it. It holds
**words** (0.5.0: what Analytics' search carries over, matched the same way, written as “albert
heijn” in the summary), category and subcategory (with a search box), type, an amount range and
one-offs, **not dates**, which the period picker owns. The rules are `Saldo.Core.Dtos.EntryFilter` (tested): set parts
must all match, and categories and subcategories are **one choice**. It is applied in memory
after the date query, and **the Income/Expense/Left over figures follow it**. The running total
ignores it on purpose.

**The running total** is one lifetime curve cropped to the window, never restarting at zero
(`CumulativeSeries.Crop`; the whole series is read once and kept until entries change). **It is
as of today**: an entry dated ahead is listed in the table but left out of the balance until its
day, and the line stops at today. It has a
scale beside it and the period's dates under it. **The scale has two settings** (0.6.0,
feedback-2026-11-27), **From zero** and **Fitted**, chosen in the running total's options (below), and remembered on this device (`Ledger.RunningTotalScale`, not exported or synced):
**from zero** (the default, as before) always holds zero; **fitted** runs from the line's lowest
to its highest point in the period, with a tenth of that as room above and below, so a week's
changes on a large balance can be seen (zero then lies off the plot and has no line); hovering shows a point's date and balance, and
a new line under a resting pointer (another period, an entry saved) moves the readout onto it
(0.4.0; it used to stay where it was drawn). **It
folds away**, by its arrow (`Ledger.ChartCollapsed`) or by itself when the window is too short,
and shrinks before that (`LedgerView.FitChart`). **The entries come first** (0.5.0): the plot
takes only what the page has left once the table has its header and four rows, worked out from
the layout as it stands (so a filter line or a wrapped starting-balance line takes its share):
150 high when there is plenty, down to 64, and folded below that. On a 1280 × 800 window it is
about 85 high with four rows; at 700 high it folds and shows five. A wide, tall window is
unchanged. The three cards are split-flap figures; "Left
over" turns to the expense colour when negative.

**The running total's options** (0.6.1, Joshua: the card was cluttered by two lines of text and
four buttons). The card's header holds the fold arrow, the title, the closing figure and one
**⋯** button ("Starting balance, balance checks and scale"); under the title is **one line**, shown
folded too: the latest balance check ("Last balance check: € 5.230,00 on 24 November 2026 (+€ 120,00
against Saldo's count).") when there is one, else the starting balance ("Starts from € 4.000,00 on
2023-12-31 (starting balance)."), else nothing. **⋯** opens a small card beside it
(`RunningOptionsPopup`) with three parts: **Where the line starts** (the starting balance's
sentence, or "No starting balance: the line starts from zero.", and **Change starting balance…** or
**Add starting balance…**), **Balance checks** (the latest check's sentence, **Check your
balance…**, and **All balance checks** once there is one) and **Scale** (two pills, From zero and
Fitted, and a line saying what Fitted does). A button that opens a dialog closes the card; a
scale chosen leaves it open, so the line can be seen to change. The page guide's "Where it starts"
step points at **⋯**. An empty Ledger still offers **Add starting balance** beside its first entry.

**Where the running total starts.** The starting balance (CLAUDE.md → Decisions →
Shape of the data) joins the curve on its date; entries before it still count, and Income,
Expense and Left over never include it. Lifetime widens the line to its date when it lies before
the first entry; the span in words stays the entries' and says why the line starts earlier: "All
entries, from 1 January 2024 to …, after a starting balance on 31 December 2023" (0.4.0). **A
starting balance with nothing before it is where the line begins**, on any day of the period, its
first day included: it begins at the starting balance itself, and that day's entries take it to
the day's close (0.6.1; it used to rise from zero when it shared the first entry's day, which is
how Lifetime always showed it). An empty ledger with one draws it level from its date to today (a
dot when that is today), never as a ramp up from zero at the period's start (0.4.0). **A balance
check with nothing before it begins the line the same way**, at the check, with no jump up from
zero on its day (0.6.1).

**The starting balance dialog** (`StartingBalanceEditDialog`): "Saved" (an amount box saying what
was understood) and "On" (a `DateBox`, offered as the day before the first entry, or today for
an empty ledger; never after today), with a line saying entries before that date still count.
Save; and **Remove** when one exists. Saving or removing reloads every page that reads the
running total. A starting balance can't be dated after the first balance check.

**Balance checks** (0.5.0; CLAUDE.md → Decisions → Balance checks). The line under the running
total's title, and in its options: "Last balance check: € 5.230,00 on 24 November 2026
(+€ 120,00 against Saldo's count)." (or "…, as Saldo counted."), with **Check your balance…**
and **All balance checks** in the options. On a check's day **the line jumps**: it
comes in at what Saldo counted (the latest earlier check or the starting balance, plus the
entries since, that day's included) and goes straight up or down to the check, where a small
diamond (a ring in the line's colour, filled with the card's) marks it; the scale includes both
heights. The hover on that day gives the check's figure and a third line, "Balance check: +€ 120,00
(Saldo counted € 5.110,00)". Lifetime widens the line to a check before every entry, as it does
for a starting balance. **Without a starting balance, Lifetime's line begins at the first balance
check** when entries come before it (0.6.1, feedback-2026-11-27: "I want it to start at the initial
balance check"): those entries were counted from a zero that never was, so the line rose from zero
and leapt at the check. The table still lists every entry, and the span in words says so: "All
entries, from 1 January 2024 to …; the line starts at your first balance check, on 1 November
2026". **A starting balance dated after the first entry** (history entered or imported from before
the day Saldo was set up) begins Lifetime's line the same way, at that day's total (0.6.1): "…; the
line starts at your starting balance, on 26 November 2026". A starting balance on or before the
first entry is where the line begins anyway.

**The balance check dialog** (`BalanceCheckEditDialog`, "Check your balance" / "Change balance
check"): a line saying what it is ("What all your money together was on a date: every account,
as your bank shows it. …"), **On** (a `DateBox`, today for a new check; never after today, never
before the starting balance) with "Saldo counts € 5.110,00 for 24 November 2026." under it, read
afresh for every date, and, when that day has a check, "You have a check on this day already
(€ 5.000,00): saving replaces it."; then **All your money together** (an amount box saying what
was understood) with "€ 120,00 more than Saldo counts." (or "less", or "The same as Saldo
counts."). 
**Savings places** (after 0.6.0, Joshua 2026-12-22; a working name): beside the amount is the
currency picker, with the rate under it when it isn't the main currency, as in the entry dialog.
**Add another place** gives every place a name field above its amount ("Bank account, pocket,
cash…") and a × to remove it, and shows what they add up to in the main currency at the foot ("–"
while one can't be used). Every place then needs a name of its own. **A new check starts from the
last one's places**, amounts included, at the new day's rate; a changed check keeps the rates it was
saved with. With one place and no name it is the plain total it always was.

**Save** keeps the dialog open and turns it into what the check changed: "Saldo counted
€ 5.110,00 for 24 November 2026; your check says € 5.230,00 (+€ 120,00)." (plus "It replaces
your check of … on that day." when it did), and, gently, "A gap like this usually means an entry
is missing. The running total follows your check from that day on, so an entry you add later,
dated on or before it, won't be counted twice." (or "Your Ledger is complete up to that day.").
**Undo** takes it back (a replaced check comes back) and returns to the form as typed; **Done**
closes. Every page that reads the running total reloads.

**The list** (`BalanceChecksDialog`, "Balance checks"): each check, newest first: its day, its
figure, and "+€ 120,00 against Saldo's count" (or "as Saldo counted"), its places if it has any, one a line ("Wise £ 400,00 (€ 460,00)"), with
**Change** (the
dialog, on that check) and **Remove**. A removal shows "Balance check of 24 November 2026
removed." with **Undo** while the list is open (the check comes back with its identity, unless
another was saved on its day since). **Check your balance…** adds one; **Close**.

**An entry paid in another currency** (after 0.6.0, Joshua) shows its amount in the main currency
and, under it in smaller grey text, what was paid ("£ 40,00"): in the table and on a phone's cards.
Every figure and chart uses the main amount. Moving the dates of several entries at once leaves
their amounts as they are.

**The entry dialog.**

- Opens with the cursor in Amount; Esc closes it. **Enter saves; Ctrl+Enter is Save and add
  another** (0.6.0).
- **The type is two pills, − Expense and + Income** (0.6.0; a drop-down before), outlined so the
  one not chosen still reads as a choice. Locked to expense for an opening balance.
- A new entry's date is the date of the last entry added, and its category the one last used.
  Both are kept in memory only, so after a restart the date is today and **no category is
  preselected**.
- The amount box is text with a grey "0,00" hint and a line saying what was understood.
- **The currency it was paid in** (after 0.6.0, Joshua) is a small picker beside the amount
  (`CurrencyPicker IsCompact`: "£ GBP"), on the main currency each time the dialog opens. **Tab
  skips it.** With another currency, a rate row shows under the amount (`Controls/RateRow`,
  `AmountCurrencyViewModel`): "1 GBP = [1,15] EUR", filled in with the European Central Bank's rate of
  the entry's day (the last working day before it, in a weekend) and saying so, and the line under
  the amount becomes "£ 40,00 = € 46,00".
  - **The rate can be typed over** (a bank charges its own); a typed one stays when the date
    changes. A rate that has to be typed (offline with nothing kept, or a currency the bank doesn't
    publish) says why. A tiny rate is shown the other way round ("1 EUR = 19512,3 IDR").
  - Save waits for a rate on its way. **Editing anything but the amount, currency, rate or date
    leaves the converted amount to the cent.** Save and add another keeps the currency.
  - Not shown when the main currency is a symbol of the user's own: it has no rates.
- **A date in the future asks first.**
- For Investment or Pension it offers "This is an opening balance".
- **New category** and **New subcategory** open a small dialog (`NewNameWindow`). **Enter there
  is Create**, not the entry's Save (0.6.0: a dialog covered by another stops answering Enter and
  Esc, `DialogLayer`).
  **Tab skips both buttons** (`IsTabStop` false, after 0.6.0, Joshua): from the category and subcategory it goes
  straight on down to the description. They stay a click or a tap away.
- **Typing on Category or Subcategory searches the list** (after 0.6.0, Joshua;
  `Controls/TypeToSearch`). The list opens and shows only what holds every word typed, anywhere in
  the name, case and accents aside ("gro" finds Groceries, "cafe" finds Café), and the first match
  is highlighted. What was typed shows in a tip above the drop-down, or "Nothing matches “xyz”.".
  Enter or Tab takes the highlighted match (Tab then moves on, so "gro", Tab lands in the
  description); Up and Down move among the matches; Backspace takes a letter back; Esc closes the
  list and keeps the choice there was. Nothing is chosen until then. **Not on a touch screen**: a
  drop-down there never brings the keyboard up, and stays a plain list (`ShellView.Touch` switches
  it off in `Themes/Saldo.axaml`).
- **Save and add another** saves; clears amount, description and the one-off flag; keeps the
  rest; says what was added; and has **Undo** for the last one. The Ledger behind updates at
  once, and Cancel reads "Close" once something was saved.
- An entry whose category or subcategory was archived since keeps it when edited.

---

## Analytics

A pivot: categories down, a chosen granularity across, signed cash flow in the cells,
expandable to subcategories, with a `(none)` child so children always sum to the parent. Its
columns are generated in `AnalyticsView.xaml.cs`.

**It fits its window in three steps** (`Fit`):

1. every amount in full
2. else **whole money** ("-€ 1.580", or "-1 580 kr": the symbol where the user puts it, since
   0.4.0; it used to drop the symbol), with the exact amount in a tooltip on every row and on the
   totals row, and a note **above the table** saying so ("Rounded to whole €, to fit…"), in
   sight with the figures it explains. Figures sit a little closer in this form (16 px apart at
   least, against 22 in full), but whole money is wider than bare numbers were: a year by
   month needs a window about 1450 wide to fit without scrolling (1320 did in 0.3.0).
3. else (a year of weeks) a sideways scroll, with **Total moved beside the names and frozen
   there**, a scroll bar above the table as well, Shift+wheel, a touchpad's sideways swipe and,
   on a touch screen, a finger's (0.4.0). **Where that would leave fewer than two periods in
   view** (a phone), the Total is not frozen but scrolls after the last period, and the names
   narrow, a long one ending in "…".

**Coming back** (from a drill-through, or any other page) finds the page where it was: scrolled
down as far, and the periods scrolled sideways as far (0.4.0; a page's view is made anew each
time it is shown, so `AnalyticsView` keeps the two offsets).

**Columns that all fit are star-sized; columns that scroll are fixed-width.** A DataGrid stops
skipping off-screen columns as soon as one visible column is star-sized, and fifty columns built
in full took over a second.

**The year picks the scope and the grid follows.** *All years* means year columns and hides the
Group by picker; a single year shows the picker and restores the last choice. The page opens on
this year or the latest before it. **An empty ledger opens on All years** like any other, without
Group by, and the table says "Nothing recorded yet." (a year with nothing in it says "Nothing
recorded for this year."). **Week columns belong to the calendar year**: the weeks at
either end are cut at 1 January and 31 December.

**Weeks start on the first day of the week** (Settings → General, 0.5.0) and are numbered
`W01`, `W02` …: from **Monday as ISO-8601** (week 1 holds the year's first Thursday), from
**any other day as the regions that start there do** (week 1 holds 1 January). Either way a
week belongs to one year: a December stub that is already the next year's week 1 says so,
"2027 W01", and the next year opens with the rest of that week as its W01 (`Core/Weeks`).

- A **totals row** under the grid tracks the horizontal scroll.
- Expansion survives reloads.
- Headers stick to the top of the page while the rows scroll.
- **Double-clicking a value cell drills through to the Ledger**; `PivotColumn` carries its own
  `From`/`To`.

**Search** (0.5.0; open question 2: it sits with the page's other filters and narrows the whole
page). A box beside Year and Group by ("Search descriptions and categories", with a magnifier,
a × and Esc to empty it); **on a phone it takes the whole width under them**.

- **What it matches** (`Core/TextQuery`): an entry's **description, subcategory and category**,
  **ignoring case and accents** (`café` finds `Cafe`, the folding `Currencies` uses), **every word
  found**, each anywhere and as part of a word ("alb hei" finds Albert Heijn). Category and
  subcategory names count because many entries have no description at all: "groceries" or
  "netflix" is often a subcategory. Not amounts or dates: Year, Group by and the Ledger's filter
  choose those.
- **Every figure follows it**: the pivot and its totals, cash flow, both donuts and the
  per-category charts; their captions add the search ("2026, per month · “rent”"). Opening
  balances stay out, as always. The **Year list does not** follow it: it stays every year with
  entries, so it doesn't change while one types.
- **A line under the box** says what it found, "12 entries match “albert heijn” in 2026.", with
  **Show them in the Ledger**: every match over the span the page covers, in every category (a
  drill-down without a category; the Ledger's banner says "The entries your search found").
- **Nothing found**: the table says "Nothing matches “xyz” in 2026." (or without the year for All
  years), and the charts are left out rather than each saying "nothing recorded".
- **Drill-through keeps it**: a cell's (or a row total's) entries in the Ledger are exactly those
  it counted, with the search in the Ledger's filter, which Clear removes. Picking a period
  leaves the drill-down and the search it brought, as the banner says; a filter the user changed
  meanwhile stays.
- **Typing is debounced** (250 ms), and a load is numbered like any other; a space between words
  does not reload. A drill-through carries the search the figures were counted under, never a
  half-typed one. The search is kept in memory while Saldo runs, not stored.
- **Timed on `--large`** (5 115 entries, 2026-11-23, the speed test's "search" steps): a letter
  costs one frame (median 10–13 ms, slowest 20 ms); the page has caught up 310–340 ms after the
  last letter, 250 of them the debounce. The match runs in memory after the year's read: SQLite
  cannot compare without accents.

Year, Group by and the search drive every chart too: **cash flow** (the column totals as bars), **expense and
income donuts** (six slices, then "Other (n)"), and **one small bar chart per category**,
biggest first, each on its own scale. One `GetOverviewAsync` call feeds all of it; arrowing
through the Year list is debounced.

**The bar charts have a value axis** (0.5.0): gridlines at round amounts, each labelled in whole
money with the currency ("€ 2.500", "-€ 500", written the user's way), because a phone has no
hover to read a bar from. The plot runs from the first round step below the lowest bar to the
first above the highest (`SignedBarChart.Build`; `NiceStep` picks 1, 2, 2.5 or 5 × 10ⁿ, whole
numbers only), so a bar can fall a little short of the top and the zero line is always a
gridline. Cash flow asks for about four gridlines, each small per-category chart for two. The
hover tooltip stays.

---

## Emergency fund

**On a phone** the slider has the card's width, with **−** and **+** beside it for a month at a
time, and the months beside the caption above it (0.4.0).

**The months slider follows the thumb** (0.4.0): every step of a drag moves the target, the
note under it, the coverage card and the pace at once, worked out from what is already loaded
(`EmergencyFundResult.ForMonths`; the months change the target and nothing else, so no
database read). The one-offs switch changes what is counted and reads the entries again, 120 ms
after it is flipped. The two choices are saved together, 900 ms after they settle. The figure, per month and per week roll to their new values. Under the figure:

- what it is ("Enough for 6 months at € 2.657,99 a month")
- what it was worked out from: the last 12 months, or "the 9 days of entries you have so far"
- **where the number comes from**: everyday spending, one-offs, Investment & Pension, each
  counted or left out
- **month by month**: month-long slices ending today, one-offs stacked on top, the average as a
  dashed line
- **where it goes**: the five biggest categories, per month

**What you have saved**, a card between the figures and the breakdown, sets the fund against a
guess of what is saved: the Ledger's running total as of today (CLAUDE.md → Decisions → The
emergency fund). Saldo is never told a balance, so every line calls it a guess.

- **Left:** "Saved, by Saldo's count" and the figure, with the cents, so it matches the
  Ledger's running total. Under it, with a starting balance: "A guess: your starting balance of
  € 4.000,00 on 2023-12-31, plus what came in minus what went out in your Ledger. It is only as
  good as your Ledger is complete." Without one: "A guess: what came in minus what went out in
  your Ledger since 2024-01-01. Money you had before then isn't in it unless you add it as a
  starting balance.", and an **Add starting balance** link that opens the dialog. **From a
  balance check** (0.5.0) the guess is the latest check on or before today plus what came in and
  went out since, and the note says so: "A guess: your balance check of € 5.230,00 on 2026-11-24,
  plus what came in minus what went out in your Ledger since. It is only as good as your Ledger
  is complete."; the starting balance is no longer offered then. Always under it: **Not right?
  Enter what you have**, which opens the balance check dialog for today. Money the check had in
  other currencies follows **today's** rates: the figure moves once they are in, and the note adds
  "Exchange rates since then changed it by +€ 4,60." Offline it stays at the check's rates.
- **Right:** one line saying where it stands, then a bar of **one part per month of coverage**
  (6 parts for 6 months, 24 for 24), filled as far as the guess reaches, and under the bar the
  share in words ("63 % of the fund (€ 63.853,72)") and what is to go. The bar never speaks
  alone: the line above and the words below say the same. Accent fill on a `Line` track, drawn
  as one element (`Controls/FundCharts` → `CoverageBar`).
- **Layouts:** the two halves sit side by side while each has 240 px (a `CardRow` inside the
  card), and stack on a phone. What is to go sits right of the share when there is a bar; on a
  phone, and whenever there is no bar, it takes a line of its own and wraps.
- **The cases** (`FundState`):

  | Case | Line | Under it | Bar |
  |---|---|---|---|
  | Part way, a month or more | "About 15 of your 24 months covered, by Saldo's count." | "About € 23.543 to go." | yes |
  | Part way, under a month | "Not yet one month covered, by Saldo's count." | "About € 14.344 to go." | yes |
  | Reached | "Enough for your 6 months, by Saldo's count." | "About € 24.348 more than the fund needs." (when € 1 or more) | yes, full |
  | Zero or negative | "Your Ledger shows more going out than coming in." (or "as much") | "So Saldo can't guess what you have saved. Most likely what you had before your first entry is missing: add it as a starting balance." (with one: "…Most likely something is missing from your Ledger, or the starting balance is too low.") | no |
  | Saved, but no spending yet (also a starting balance with no entries) | "There is no spending yet to set it against." | | no |
  | No entries, no starting balance | "Nothing to go on yet." (no figure, no note) | "Once your Ledger has entries, or a starting balance, Saldo can guess from them what you have saved." | no |

  Months covered are rounded down; amounts to go and spare are whole, after "about".
- **Looking ahead**, under the words beside the bar, only while short of the target: "At this
  pace, about September 2027." and "An estimate: what you have saved now, plus € 1.027 left over
  in an average month of the last 12, plus 2,5 % a year. Rates and spending change." The left
  over is the fund's own look-back ("so far" with a short history). When more goes out than
  comes in, the note says "about € 500 more went out than came in" and the line "At this pace it
  isn't reached: nothing is left over in an average month." (adding "and the interest alone
  won't get there" with a rate). Over 50 years: "not within 50 years".
- **The savings rate**, under a hairline, once there is a guess: "Savings rate [ 2,5 ] % a year"
  and "At 2,5 % this earns about € 351 a year.", with "Optional: your savings account's rate
  now, for looking ahead. Enter interest you receive in the Ledger, as income." It applies as it
  is typed (400 ms) and is remembered once settled (`Savings.Rate`); empty is no rate. A rate
  outside 0–30 % is outlined and explained, and **not used anywhere until it is put right**
  (0.4.0): "At … % this earns…" is hidden, and the pace is worked out without a rate, its note
  mentioning none. What is remembered stays the last usable rate. **Saldo never adds the interest to
  what is saved.**
- It moves with the slider and the one-offs switch (the target moves; the guess does not), and
  with every change to the entries, the starting balance or a balance check.
- The subtitle says "Set against a guess of what you have saved." where it used to say "Advice,
  not a goal". The page guide has a step for the card (`fund.saved`) and one for the rate
  (`fund.rate`).

---

## Investments

- **Scope pills**: the built-ins' current names, and Both.
- **Four split-flap figures**: Paid in, Worth now, Gained, Growth so far. Each has a line saying
  what is in it: what was taken out, what is counted at cost, why there is no rate yet. A figure
  too long for its card ("Belum ada valuasi", a large amount) is drawn smaller (`FigureFit`).
- **The chart** (`Controls/GrowthChart`): paid in as a filled area, worth as the line, then the
  three futures, told apart by dash as well as weight. The value axis is in whole money, with
  the symbol where the user puts it (0.4.0); the plot starts far enough in for its widest label
  (`TimeChart`, at least 64 px). Its controls sit above it and apply live: **the years-ahead
  slider redraws the chart and the "In N years" figures on every step of a drag** (0.4.0), the
  rates and the monthly amount once typing pauses for 150 ms; the choices are saved 900 ms after
  they settle. **History only** hides the years ahead. **A rate or amount that cannot be used is outlined,
  with a line saying why**, and the chart falls back to history until it is put right.
- **"In N years, it could be worth"**: the three futures and what is paid in by then, four side
  by side, two or one to a row when narrow (`CardRow`), each drawn smaller rather than cut (0.4.0).
- **Holdings**: one row per holding, with **+ Add holding** and a link to Settings for renaming.
- **Valuations** are added and edited in a dialog like entries, with Undo toasts. A value of 0
  and a date in the future each ask first. A holding with no entries offers to book the value
  as its opening balance. **One per holding per day**: a valuation on a day that has one replaces
  it, and the toast says so ("Valuation replaced the one on that day: …", 0.4.0), with Undo
  bringing the old value back. **A value can be in another currency** (after 0.6.0), with the entry
  dialog's picker and rate; the list shows what was given under it, small and grey.

---

## Debt

Since 0.3.0. Built like Investments, between Investments and Emergency fund in the navigation.
Each debt is a **subcategory of the built-in Debt category**; the page shows them all together
or one at a time.

- **Scope pills**: All debts, then each debt by name (wrapping when there are many).
- **No debts yet**: one card with what to add, how repayments work, and **+ Add debt**. The
  figures, chart and lists are hidden until there is a debt.
- **How to repay**, on that card and above the debts: "Repay a debt in the Ledger: an expense in
  Debt, with the debt chosen. A new loan starts with a balance update, not as income; money
  borrowed later on a debt, such as a card used, is income in Debt." (0.4.0: a loan entered as
  income shows as a big income in Analytics.) The category's own name is used.
- **Four split-flap figures**:
  - **Owed now**, in the expense colour (never the income one), or in ink once nothing is owed;
    its line says which balance it comes from, or "Paid off. Nothing is owed."
  - **Repaid**, net of borrowing, since the first balance update ("1.500 repaid, 1.000 borrowed
    again, since …" when there was borrowing).
  - **Cost so far**: interest and fees. Before a second statement it says none is known yet; below
    zero it asks whether a repayment is missing from the Ledger.
  - **Paid off by**: the month of the estimate, "Not at this rate", "Paid off", or – with no
    repayment yet.
- **The chart** (`Controls/DebtChart`, on `Controls/TimeChart` like Investments' chart): what was
  owed, as a filled line in the expense colour, from the first balance update to today; then the
  estimate at the current repayment (dashed) and, for one debt, **paying more** (dotted, in the
  accent), each ending in a dot on its payoff month. A debt added today is a dot. **With the
  estimate / History only**, as on Investments, with the value axis in whole money as there.
  Hovering reads out each line.
- **The estimate's controls**, live after a 150 ms pause:
  - **Repaying per month**, prefilled from the last 12 months of repayments on that debt (or the
    months since the first), not remembered. With all debts shown it is their total, greyed:
    each debt is projected at its own repayment and rate, and the line says to choose one debt
    to try other amounts.
  - **What if you paid more a month** (one debt only), prefilled with a round quarter of the
    repayment. Under the chart: "Paying € 100,00 more a month: paid off in …", "11 months sooner,
    with € 289,04 less interest."
  - A repayment that does not cover the interest gets **no line**: "€ 30,00 a month does not
    cover the interest of € 50,19 a month, so what is owed never falls." Over 50 years: "Not paid
    off within 50 years". A debt with no rate is projected without interest, and the page says
    which.
  - An amount that cannot be read is outlined and explained, and nothing is projected.
- **Debts**: one row per debt — name, rate and when it was last updated, owed (expense colour, or
  ink with a **Paid off** tag), repaid, cost so far, and an edit button (name and rate). **+ Add
  debt** and **Rename or remove** (Settings → Categories). Above the rows, how to repay: "an
  expense in Debt, with the debt chosen".
- **Balance updates**: a table like Investments' valuations (date, debt, owed, note; edit and
  delete with Undo toasts; double-click or Enter edits, Delete removes). **+ Add balance update**
  opens a dialog: which debt, the date, what is owed, a note. Nothing owed asks first ("Save Car
  loan as paid off on that date?"), and so does a date ahead.
  - **A debt begins with its first balance update** (0.4.0). A later one dated before it is
    refused before anything is asked: "Credit card starts with its first balance update, on
    2026-11-21. Date this one on or after that day, or change the first one's date." The first one
    itself may move earlier. (Before, an earlier zero turned the borrowing since into "cost", and
    the paid-off question was asked about a day before the debt existed.)
  - **One per debt per day**: an update on a day that has one replaces it, and the toast says so
    ("Balance update replaced the one on that day: …"). Undo of a change or a delete puts the
    update back whatever its date.
- **Add debt** (dialog): a name with suggestions (Student loan, Car loan, Mortgage, Credit card:
  suggestions, not fixed; one already in use is not offered), what is owed and on which date (the
  first balance update), with a line saying a new loan starts here and is not also entered as
  income, and the yearly rate (optional, 0–30 %). Edit debt changes the name and the rate only.
  **After Add debt the page shows the new debt** (0.4.0).
- **Entries in Debt with no debt chosen** (from a ledger that had its own "Debt" category before
  0.3.0) are counted nowhere on the page. A line in the error colour says how many, naming the
  category as it is called ("2 entries in Schulden have no debt chosen…"), **with or without a
  debt** (0.4.0: it used to show only once a debt existed, so an upgraded ledger never saw it).
  **Open them in the Ledger** below it opens the Ledger on exactly those entries, whatever their
  date: a drill-through to Debt with no subcategory, headed "Debt · no debt chosen", with the
  drill-down's way back.
- **The entry dialog** in Debt: the subcategory is labelled "Which debt", is required (outlined,
  with "Choose which debt this is for. Saldo takes a payment off the debt it is made on."), and a
  line says an expense is a repayment and money borrowed is income. No opening-balance switch.

---

## Settings

Four tabs in a row of pills: **General**, **Categories**, **Data** (0.5.0) and **Help**. On a
phone the pills are a little narrower, so the four keep to one line at 360 wide in every
language. Settings starts afresh on every visit (an unsaved draft is dropped).

- **General**:
  - theme cards and the language drop-down (both apply at once); each language has its flag,
    and a line below says the translations are the computer's and asks for corrections. **The theme is this device's own** (0.6.0, Joshua:
    Light on the PC, Dark on the phone): sync doesn't share it and an export doesn't carry it.
    The language still travels.
  - **Screen** (a phone or a tablet only, 0.5.0): Portrait, Landscape or Follow the phone, applied
    at once (see "A phone on its side")
  - amounts and dates: a draft with a live preview, applied by Save. Six fields: currency,
    symbol position (with the space), decimal and thousands separators, date format, and
    **first day of the week** (0.5.0): Monday, Sunday, Saturday or Friday, every day a region
    starts its week on. The preview adds this week as the draft would have it ("This week:
    14 – 20 June 2026"). An existing ledger keeps Monday; a new one takes the day from the
    region. The first-time setup doesn't ask: it follows the region, and Settings changes it.
  - **Main currency** (after 0.6.0; "Currency" before): everything is added up in it. Saving
    another one while there are amounts asks first (`CurrencyChangeDialog`): **Convert** (every
    amount at its own day's rate, after a checked backup, what it was kept below it in grey),
    **Only change the symbol** (the numbers stay: the wrong currency was set all along) or
    **Cancel** (nothing is saved). Without every rate, nothing is converted and the page says why.
  - (the backups, Google Drive and Your data moved to **Data** in 0.5.0)
- **Data** (0.5.0, feedback-2026-11-23 item 1; `SettingsViewModel.Backups.cs`), two cards:
  - **Backups**, one card for both places. A line saying Saldo backs up by itself (on this device
    every day, to Google Drive once a day when signed in). Then:
    - **Back up to**: **Both** · **This device** · **Google Drive** (pills), shown **only while
      Google Drive is connected** with its passphrase here. Both by default; the choice is
      remembered on this device (`Backups.Destination`, never exported). Signed out, without a
      passphrase yet, or in a build without Google Drive, there is no choice and Back up now
      backs up on this device, as before 0.5.0.
    - **Back up now** (the card's main button) and **Restore a backup…**.
    - A line saying what happened: "Backed up on this device and to Google Drive.", "Backed up
      on this device.", "Backed up to Google Drive." ("Backed up." when there is no choice). The
      backup on this device is made first and stands whatever the cloud does; a place that
      failed is said in the error colour: "Not backed up to Google Drive: there is no connection.
      Try again when you are online." (or the storage is full, sign in again first, the
      passphrase was changed on another device, the details are in the log). The cloud's own
      section says it too, quietly, as the daily backup's problems are said.
    - Under a line, the two places side by side (one under the other on a phone):
      - **On this device**: "A copy on the first start of each day and before every update; the
        last ten days are kept.", when the latest was made and how many are kept, **Save a
        copy…**, and **Open the backups folder** on Windows. A phone has no folder to show:
        there it is **Share a copy…**, a fresh copy of the data (`Saldo 2026-11-21.db`) handed to
        Android's share sheet, for mail, a chat or Drive (0.4.0).
      - **Google Drive** (`CloudBackupCard`, `CloudBackupViewModel`): see "Google Drive" below.
        Sync's block sits at its foot: see "Sync between devices" below.
    - **Restore a backup…** opens one list (`RestoreBackupDialog`): this device's backups and,
      while Google Drive is connected, the cloud's, **newest first, each saying where it is**
      ("This device · Daily backup", "Google Drive"), with the date, time and size. This
      device's are listed at once; "Looking in Google Drive…" while the cloud's come. If they
      can't be listed, it says so ("The backups in Google Drive can't be listed just now. …")
      and this device's are still offered. **Choose a file…** restores a backup kept elsewhere.
      Either way what is in Saldo now is set aside as a `before-restore` backup on this device
      first, and Saldo restarts. A cloud backup made with an earlier passphrase asks for it in a
      field under the list.
  - **Your data** (0.5.0): **Import a file…** (CSV, Excel or Saldo's own export; see "Importing
    a file" below), **Export everything…** (a zip of CSV files through the save picker; on a
    phone also **Share an export…**, through the share sheet), and **Recent imports**: each
    import of the last 30 days as "22 November 2026 · bank.csv", with what it added ("120
    entries, 3 other rows, settings") and until when it can be undone, and an **Undo** that asks
    first. A line under the buttons says what was just exported, imported or undone. Import
    comes first, and the buttons sit above the list of recent imports.
- **Categories**: one line per category, with an arrow, its colour, its name, how much it is
  used ("88 entries, 11 balance updates" for Debt, "valuations" for Investment and Pension), and the one action that applies (**Archive** when it has entries, **Delete** when it has
  none; the built-ins have neither). The arrow opens the colours and the subcategories. Archived
  ones sit folded at the foot, a click from being restored. Every change says what it did.
- **Help**: Getting started, About, **Privacy policy** (opens the website's page, `Website.PrivacyPolicy`), **Open the log folder** (on a phone **Share the log**: the
  log, with the one before it first, as `Saldo log 2026-11-21.txt` through the share sheet, so it
  can go with a bug report), **Licences**, the version, **Updates**, **Keyboard shortcuts** (Ctrl+N, Ctrl+F,
  Ctrl+S, Ctrl+Z, Backspace, Esc, Ctrl+Enter; not on a phone), **Report a bug** and the Donate stub.
  - **Licences** (after 0.6.0): a dialog with three texts, picked by pills: **Saldo** (`NOTICE.md`),
    **GPL 3.0** (`LICENSE`) and **Font and libraries** (`THIRD-PARTY-NOTICES.txt`), built into the
    app. Always in English. About names the licence and points here.
  - **Report a bug** (0.6.0): a card with one button, which opens a dialog: **Title**, **What
    happened** (both needed), **Steps to make it happen again** and **What you expected**
    (optional; the three boxes of several lines start their text at the top left, as every
    such box does), a box **Add the last lines of Saldo's log** (ticked; the log holds no amounts or
    names), and a line saying what else goes along (Saldo's version, the system, the language).
    **Send** (shown once Saldo knows its relay, `ReportRelay.Address`; Joshua, 2026-12-07) files
    the issue from inside Saldo through the relay (`relay/bug-reports`), with no GitHub account;
    the line under the title says so, and that anyone can read the issue. While it goes, the
    buttons wait and "Sending…" shows. Then the dialog shows **"Thank you. Your report is issue
    #12 on GitHub."** with **See it on GitHub** and **Close**. **Offline** (or the relay busy) it
    says Saldo kept the report on this device and sends it by itself at the next start with a
    connection (or when a phone brings Saldo back), with **Close**. If the relay refuses, the
    dialog stays, says so, and offers Open on GitHub. **Open on GitHub** (the main button when
    there is no relay, beside Send otherwise) opens GitHub's New issue page on the public
    releases repository (`IssueLink.Repository`) in the browser, filled in, and closes the
    dialog; the person presses Submit there, with their own GitHub account. If the browser
    won't open, the dialog stays and gives the address. The link is kept under GitHub's length limit: the log is
    cut from its oldest line first, then the longest text.
  - **Updates** (0.5.0): a line saying what the check sends (only a request to GitHub for the
    newest version's number; Saldo never installs anything itself), the switch **Check for
    updates when Saldo starts** (on by default, remembered at once), and **Check for updates**.
    Pressed by hand it **always says what it found**, under the buttons: "Saldo is up to date.
    You have version 0.5.0.", "Saldo 0.6.0 is available. You have version 0.5.0." (with a
    **Download** button beside it), "Could not reach the internet to check. Try again when you
    are online." (no answer in time, or no route), or "Could not check for updates just now. The
    details are in the log." (an error status, text that is not a release). It ignores a
    skipped version, and works with the switch off. Settings forgets the answer when it is
    opened again.
    **Set up by the Windows installer**, Saldo updates itself: the line says so, the switch reads
    **Update Saldo automatically** (the same setting), and the check by hand downloads what it
    finds ("Downloading Saldo 0.7.0…"), then says "Saldo 0.7.0 is ready. It is installed the next
    time you start Saldo." with **Restart now**. A download that fails is said too.
    **A copy Google Play installed has no Updates card and no notice**: Play updates it.

### The update notice (0.5.0)

A small card over the page, in its bottom right corner (a phone: the page's full width, above the
bottom bar), **"Saldo 0.6.0 is available"** with "You have version 0.5.0." and three buttons:

- **Download** opens the release page in the browser and the notice goes. If no browser can be
  opened the notice stays and gives the page's address instead.
- **Later** hides it until the next start.
- **Skip this version** hides it, and that version is not announced again; a newer one is.

**Set up by the Windows installer** the new version is downloaded first, and the notice then says
**"Saldo 0.7.0 is ready"**, "It is installed the next time you start Saldo.", with **Restart now**
and **Later**. There is no skipping a version. At that next start a small progress window shows
for a moment before Saldo opens.

It is shown only on start, once the first page is up, and only when a newer version is out. With
no connection, a timeout (6 seconds), a bad answer or the switch off it shows nothing at all, and
start-up never waits for it: one line in the log, `Update check: ...`. With the switch off no
request is made. It sits above the pages and below the dialogs and the page guides, and works in
every theme, on a phone and on its side.

### Importing a file

One dialog (`ImportDialog`, `ImportViewModel`) for CSV, `.xlsx`, `.xls` and Saldo's own export,
in two steps. **Nothing is saved before Import**, and an import can be undone for 30 days.

1. **What each column holds** (a spreadsheet only; Saldo's export skips it). A **Sheet**
   drop-down when the workbook has several (Saldo opens on the one that reads as entries, the
   longest if several do); **Column names**: "No column names" or "Row 3: Date, What, …" (Saldo
   guesses the row: a title or account lines above it are fine). Then **one line per column**:
   its name, its first three values, and a drop-down: Not imported, Date, Amount (minus is an
   expense), Income amount, Expense amount, Income or expense ("Af"/"Bij", "D"/"C", "Debit"/
   "Credit"), Category, Subcategory, Description (several are joined with " · "). Giving a
   column a role another column had takes it from that one; a signed amount and separate income
   and expense columns exclude each other. Under it: "118 rows read as entries. 2 can't be
   read; the next step says why." and the first row as Saldo reads it ("1 November 2026 ·
   Albert Heijn · -€ 23,45 · Boodschappen"). Next waits until there is a date and an amount.
2. **The preview.** Lines saying what happens: "7 entries will be added.", likely duplicates
   ("1 looks like an entry Saldo already has, so it is not ticked."), "already in Saldo"
   (Saldo's own rows, by their Uid), rows that can't be imported, new categories and
   subcategories, valuations and balance updates, the starting balance, balance checks ("2
   balance checks will be added."; one on a day the ledger has a check for, or before its
   starting balance, is left out); "There is nothing new
   in that file to import." first when nothing would change. **Categories in the file**: each
   with its count and the subcategories it would make, and a drop-down: **New category**, or
   **Into "Food"** (any of the ledger's, archived ones marked). A name the ledger has is put
   there by default; rows naming no category go to **Imported**, or wherever the user puts it.
   For Saldo's export with settings that differ: **Use this file's settings too** (on when the
   ledger has no entries). Then **Rows**, filtered by **To add**, **Needs a look** (likely
   duplicates, skipped rows, remarks such as a shortened description) or **All**: a tick, the
   date and description, "Row 8 · where it goes", a status, the reason in the expense colour,
   and the signed amount. Likely duplicates can be ticked; skipped rows can't. **Import 7
   entries** (or **Import**) saves it all in one go; **Back** returns to the columns.

On a phone each column's or category's line puts its drop-down under its name, and the dialog
scrolls as a whole (the rows list keeps its own height).

### The cloud: Google Drive (0.5.0) or your own server

An encrypted copy of the data in a visible "Saldo" folder in the user's own Google Drive, once a
day. Since the Data tab it is a section of Settings → Data → Backups, beside "On this device"
(before, a card of its own on General). Its title is "Google Drive" ("Test folder, in place of
Google Drive" with `SALDO_CLOUD_FOLDER`), a line saying what it does, a status line, a quiet
line for a problem, and the buttons that fit the step. **Back up now and Restore are the
card's**, one for both places (see Settings → Data); the section has none of its own:

| Step | Status | Buttons |
|---|---|---|
| this build has no Google client | "Not connected." | **Use your own server…**, **Ask for OneDrive** |
| signed out | "Not connected." (or "You asked for this in the setup: sign in to start.") | **Sign in with Google**, **Use your own server…**, **Ask for OneDrive** |
| signing in | "Finish signing in to Google in your browser, then come back here." | Cancel |
| no passphrase here yet | "Signed in as {account}. One step left: a passphrase to lock your backups with." | **Set up the passphrase…**, Sign out |
| ready | "Signed in as {account}. Latest backup in the cloud: {date}, {time}. {n} backups kept." | Change passphrase…, Sign out (and the card's Back up to choice appears) |

- **Signing in goes straight on to the passphrase**: one flow. On Windows the browser opens
  Google's page; on Android the phone's account picker (Google Play services) appears. After a
  **new** passphrase a first backup goes up at once. After **typing the existing one** (a device
  joining a cloud that has backups) the restore list opens straight away, and this device's
  first daily backup waits a day, so its empty ledger never lands on top of the list.
- **A problem is said quietly**, in a caption under the status, never in a dialog: no connection
  ("Saldo tries again later", nothing to do), a full Drive, a sign-in Google withdrew or let
  expire (**Sign in again**), the passphrase changed on another device (**Type the new
  passphrase…**), or anything else ("The details are in the log").
- **Sign out** asks first, and says the backups in the cloud stay and the data here is not
  touched.

**Ask for OneDrive** (after 0.6.0; Joshua, 2026-12-22): OneDrive isn't built, so this counts who wants it.
A caption under the buttons says that one anonymous vote is sent. One press sends it, with no dialog
(`Core/Feedback/OneDriveVote`, to the relay's `/vote`). Then the button is gone for good, and the caption says
"You asked for OneDrive. Your vote is counted." Offline or refused, the caption says so and the
button stays. Shown only while nothing is connected, and only where Saldo knows its relay.

**Your own server** (after 0.6.0; `ServerSignInDialog`, `ServerSignInViewModel`): Nextcloud, ownCloud,
a NAS, anything with WebDAV, in place of Google Drive. **One place at a time.** While nothing is
connected the section is titled "In your own cloud"; with a server, "Your own server", and
everything else (passphrase, backups, sync, Restore, Back up to) works as with Google Drive.

- **The dialog** asks the address, user name and password. For Nextcloud the address in the
  browser is enough; Saldo finds the WebDAV folder. An http address shows at once that the password
  could be seen on the network, and http is refused outside a home network.
- **Connect tries it out** (saves, reads and removes a small file), and says what stood in the way:
  no address, no answer, wrong name or password, no WebDAV there, a folder that can't be written, full.
- **A certificate of the server's own** (usual at home) is shown by its fingerprint in a shaded box,
  with **Trust this server**; only that very certificate is accepted from then on.
- **Later problems** are quiet captions as with Google: the server can't be reached (away from home:
  nothing to do), or the password or certificate changed (**Connect again…**: the same dialog with
  the address and name filled in).

**The passphrase dialog** (`CloudPassphraseDialog`, a prototype for Joshua to try), in four modes:

- **Choose a passphrase** (the cloud has nothing of Saldo's): what it is for, then in a shaded box
  **what a lost passphrase costs** ("nobody can read your backups in the cloud: not you, and not
  Saldo. Your data on this device and its own backups are not affected."), the passphrase twice
  (hidden, with an eye to show it), "At least 10 characters…", and a box to tick, "I understand:
  if I lose this passphrase, nobody can read my backups in the cloud." **Set passphrase** is off
  until both match, have 10 characters, and the box is ticked. A problem is said under the fields
  once something is typed.
- **Type your passphrase** (the cloud has backups, from another device or from before): one field,
  **Unlock**, and **I've forgotten it**. A wrong one: "That isn't the passphrase your backups were
  made with. Check for typing errors, or choose "I've forgotten it"."
- **Set a new passphrase** (after I've forgotten it): says the backups already in the cloud can't be
  read by anyone, Saldo included, that they stay and are cleared away over time, and that new
  backups use the new one; then as Choose.
- **Change the passphrase**: every backup in the cloud is locked again with the new one ("Locking
  backup 2 of 5 again…"), and the other devices ask for it.

Making the key takes a moment on purpose ("Making the key from your passphrase…").

**Sync between devices** (0.5.0; `CloudSyncViewModel`): at the foot of the Google Drive section in
the Data tab's Backups card, below a line, once a passphrase is on the device. A heading, then:

- "Last synced: {date}, {time}." ("Syncing…" while it runs; "This device hasn't synced yet."),
  "In step with: {other devices}." in a caption, and a quiet caption for a problem: no connection
  (tries again later), signed out, full, **the passphrase changed on another device** ("nothing
  on this device changes until then"; the card's own **Type the new passphrase…** button fixes
  it), another device on a newer Saldo, the backup before the first sync failing its check, or
  anything else. A device still on an old passphrase is mentioned, never in the way.
- **Sync now**. Otherwise it runs by itself: a few seconds after start, a minute after a change,
  every 15 minutes while open, and on Android when Saldo comes back to the front.
- "{n} changes were kept aside by sync." and **See what was kept aside…** (shown while any is kept
  and not dismissed).
- **The first sync of a device that holds data, into a cloud that holds data**, asks instead of
  syncing. **Since 0.6.0 it asks over the page** (`SyncJoinDialog`, feedback-2026-11-27: in
  0.5.0 the question waited quietly in this block and was easily missed): "This device already
  holds data", what each side holds ("On this device: 120 entries, last changed …"; "In the
  cloud: 340 entries, last synced … (from DESKTOP-1)"), which changed more recently, what each
  answer means, and **Merge both** / **Use the cloud's data** / **Decide later**. No button
  answers Enter. It comes up right after the passphrase is typed, or as soon as a background
  sync finds it is needed (once a run; Decide later leaves both sides as they are, and the
  indicator and this block keep offering it: "This device and your cloud folder both hold
  data…", **Merge both** / **Use the cloud's data…**, which asks once more). Either way a
  checked `before-sync` backup is made first. A device with
  nothing on it takes the cloud's data without asking; the first device puts its own up.
- After typing the passphrase on a new device, sync runs straight away; the restore list opens
  only when there is no other device syncing there.

**The sync indicator** (0.6.0, feedback-2026-11-27), outside Settings: a small chip at the foot
of the page, over it and above a phone's bottom bar. **"Syncing…"** while a sync runs; **"Sync is
waiting for you"** while the first-sync question is unanswered (a tap asks it); **"Sync stopped"**
when it needs the user (signed out, storage full, the passphrase changed elsewhere, a newer
Saldo elsewhere, the backup before the first sync failed; a tap opens Settings → Data). No
connection stays quiet, as before. Hidden otherwise.

**Kept aside by sync** (`SyncConflictsDialog`): each clash sync settled, newest first: what it was
("An entry changed on two devices", "Two valuations of one holding on the same day", "Two
starting balances", "Two balance checks on the same day", "Two categories of the same name, merged into one", "Deleted on one device,
but in use on another: kept"), when, "Kept: …" and "Set aside: …" written out (an entry as date ·
amount · category › subcategory · description). **Put back** makes the one set aside current,
everywhere, and keeps the other in its place ("Now: …" / "Before it was put back: …", so that can
be undone too); merged categories and a kept category have only **Dismiss**. Dismissing goes to
every device.

**Restore from the cloud** (`CloudRestoreDialog`), shown straight after the passphrase is typed on
a device joining a cloud that has backups (from Settings, the card's one Restore list holds the
cloud's backups too): the backups in the cloud, newest first (date, time, size); **Restore** downloads, decrypts and checks the chosen one, sets what is in Saldo now
aside as a `before-restore` backup on this device, puts it in place and restarts Saldo. A backup
made with an earlier passphrase asks for that one in a field below the list. On a new device this
is how the data arrives: sign in, type the passphrase, restore.

---

## When the data cannot be opened

At startup, if the data is damaged or was written by a newer Saldo, the restore dialog appears
before any main window. It says what is wrong and offers three choices: restore a backup, start
with empty data, or close.

- **Damaged data**: the screen is in the device's language and the light theme, since nothing of
  the file can be read. The file is set aside as a `damaged` backup.
- **Data from a newer Saldo**: the file is whole, only too new, so its settings are read
  (read-only) and the screen is in the user's own language and theme (0.4.0). The file is set
  aside like any data replaced by a restore, as a `before-restore` backup (kept 3), not
  `damaged` (kept 2): a newer Saldo can still open it, and it must not be thrown away sooner
  for being called damaged.

## When the data cannot be updated safely

When a new version must update how the data is stored, it first makes a `before-update` backup,
opens it read-only, runs SQLite's integrity check on it and compares every table's row count
with the data in use (0.5.0). Only then does it update. If any of that fails (a full disk, a
backup folder that cannot be written, a copy that does not match), **nothing is changed** and a
question appears before any main window, in the user's own language and theme (their settings
are read, read-only):

- title **Saldo has not updated your data**; the text says the copy could not be made and
  checked, that the data is as it was, and to free some disk space or close other programs
  using Saldo's folder
- **Try again** makes a new backup and checks it again; **Close Saldo** leaves
- a copy that failed its check is deleted (it is no backup), and earlier backups are kept

A daily backup that fails is not this: Saldo starts, and Settings says the last backup failed.

---

## First run

`WelcomeWindow`, shown when `Setup.Completed` is unset:

1. language (applies live; starts from Windows), each with its flag, three to a row. **Everything
   follows at once**, the next steps and the Ledger's period pills behind the dialog included
   (0.4.0: English that arrives by binding goes through `{l:Tr}`, which follows a change of
   language). The list itself is never replaced, so picking from it is not undone by its own
   change.
2. theme (applies live): "Pick one; Saldo changes as soon as you choose." (it said "as you
   click", which a phone doesn't)
3. currency, with how amounts and dates will look (from the Windows region)
4. **"What do you have saved now?"** (optional): "Saved" and "On" (today on a new ledger), what
   was understood in the chosen currency, and a note that entries for days before that date
   count as well. Empty skips it; something unusable keeps the step with a line saying why
   (Skip setup lets it go). On Finish it becomes the **starting balance**. Run again from
   Settings, it shows the one there is; left empty, it never removes one.
5. Google Drive: "Yes, please" / "No thanks", and a note that the copy is encrypted with a
   passphrase only the user knows, chosen in Settings → Data whenever they like. "Yes" makes
   Settings say "You asked for this in the setup: sign in to start" until they do.
6. ready, with a switch for the page guides and, for a ledger with no categories of its own,
   one for the **starter categories**, created in the chosen language

Finish or "Skip setup" saves what was picked.

**Esc and a phone's Back go back a step** (`IClosableDialog.OnDismiss`). On the first step of a new
ledger's setup they do nothing: closing it there saved nothing, and the whole setup came again at
the next start. Run again from Settings, the first step closes. **The buttons are always in sight**:
a step too long for the screen scrolls between the title and the buttons
(`DialogLayer.FitsHeight`), and each step begins at its top.

**The built-in Investment, Pension and Debt are created after the setup closes**, however it closed
(× included), in the language then in use (`BuiltInCategories`, from `MainViewModel.StartAsync`).
Run again from Settings → Help, the setup renames them to the chosen language if they still
carry a name Saldo gave them.

---

## Page guides

`Guides` in Presentation, `Controls/GuideOverlay`, `Controls/Guide`. Each page explains itself
on its first visit.

- Parts are marked in XAML with `controls:Guide.Key="ledger.add"`; the steps live in
  `Guides.Pages`.
- Seen guides are stored as `Guide.Seen.<page>`; `Guide.Enabled` turns them all off.
- A guide puts the page back where it was scrolled when it ends.
- **A page with nothing on it yet waits** (0.5.0). `PageViewModel.HasGuideSubject` says whether the
  page has anything to point at, asked once its load is done (`Settled`). Analytics on an empty
  ledger has not (no entries, so no year): its guide is not shown and **not marked seen**, so it
  comes the first time the page has data, instead of dimming a blank page and explaining a table
  that is not there. Chosen over pointing only at what exists because the other two steps are
  about rows and charts: there would be nothing left to say. Asking for the guide from Settings →
  Getting started still shows it whole. **Debt** waits the same way for a first debt, and Settings
  for its General tab, which its guide explains (Getting started goes there first).
- **The card never covers what it explains** (`Presentation/Services/GuideLayout`, tested on ten
  window shapes): below the part, above it, or beside it. A part that leaves no room (a table on a
  phone) is lit only as far as the card leaves it clear, from its top where that is a fair share.
  Only what is in sight is lit, never the bottom bar. The card is 360 wide, or what a narrow phone has.
- **The light follows its part**: a window resized or a phone turned scrolls it into sight again.
- **A step whose part isn't on the page is left out**, and not counted in "2 of 5".
- **Nobody is quicker than the guide**: it waits until an open dialog is closed; only the page asked
  for last gets one; and a page changed under it closes it, not marked seen.
- **Tab stays in the guide**, as it does in a dialog.
- **On a touch screen a step speaks of a finger** (`GuideStep.TouchBody`): never hover, double-click or
  Backspace. The hints on the pages do too (`PointerOnly` and `TouchOnly`, or `WideOnly` and
  `NarrowOnly` where the list itself differs).
- **Settings → Help → Getting started** asks what to explain. Its setup line reads "Language,
  look, currency, what you have saved and Google Drive, step by step."
- **Emergency fund, "Looking ahead"**: the spotlight takes the pace line and the savings rate
  together, so the bubble sits above both instead of over the line it explains (0.4.0).
