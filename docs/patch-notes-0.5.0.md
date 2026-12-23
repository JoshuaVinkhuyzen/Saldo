# Saldo 0.5.0 — patch notes

26 November 2026 · follows 0.4.0 (21 November 2026)

0.5.0 brings **every feature left for 1.0.0**, and it is **the first version Joshua uses with his
real data**. So it also brings the safety net for that: every earlier version's data is tested to
come through each update value for value, and an update never runs without a checked backup.

**Updating from 0.4.0 (or earlier):** put the new `Saldo.exe` in place of the old one, or install
the new APK over the old app. Read **What happens to your data** below first.

---

## Sync between your devices

- **Sign in with the same Google account and passphrase on your PC and your phone**, and Saldo
  keeps them in step by itself: shortly after start, a minute after a change, every quarter of
  an hour, and when the phone app comes back to the front. **Sync now** does it at once.
- **Nothing is lost.** If the same thing was changed on both devices, the later change is kept
  and the other is set aside under Settings → Data, where you can put it back.
- **Joining.** A new device with nothing on it takes your data. A device that already has data
  asks whether to merge both or use the cloud's. Saldo makes a checked backup first.
- **Encrypted**, like the backup: Google sees only files it can't read.

## Back up to your own Google Drive

- **Settings → Data → Google Drive**: sign in with your Google account (in the browser on
  Windows, from the phone's accounts on Android). Saldo puts a copy of your data in a "Saldo"
  folder in your Drive once a day.
- **Encrypted before it leaves your device**, with a passphrase only you know. Google can't read
  it, and nor can anyone else. **Lose the passphrase and the cloud copy can't be read**; your
  data on the device is not affected.
- **Restore from the cloud** on a new phone or PC: sign in, type your passphrase, choose a
  backup.
- **Change the passphrase** whenever you like. Forgotten it? Set a new one; older cloud backups
  stay unreadable.
- **Quiet when offline**: a backup that can't go up waits and tries again later.

## A Data tab in Settings

- Settings has a **Data** tab: the backups on this device and in Google Drive in one place, with
  export and import beside them.
- **One Back up now** goes to both places, or to this device or Google Drive only. Your choice is
  remembered.
- **One Restore** lists every backup, on this device and in Google Drive, newest first, each
  marked with where it is.

## Export and import

- **Export everything**: Settings → Data saves all of Saldo's data as CSV files in one zip, to
  keep or to open elsewhere. On a phone it can also be shared.
- **Import from your bank or your own spreadsheet**: CSV and Excel files (`.xlsx`, `.xls`).
  Saldo guesses what each column holds, and you correct it.
- **See before you import**: what will come in, rows that look like entries you already have
  (left unticked), rows that can't be read and why, and where each category goes.
- **Bring back a Saldo export**: only what is new is added, and your settings come along only if
  you choose.
- **Undo an import for 30 days**: Undo removes what it added, but keeps anything you have changed
  or used since.

## Balance checks

- **Tell Saldo what all your money together is on a date**: "Check your balance…" in the Ledger,
  or "Not right? Enter what you have" on the Emergency fund.
- From that day the running total follows your figure. Saldo says how far its own count was off,
  since a gap usually means an entry was forgotten. An entry you add later, dated before the
  check, is never counted twice.
- The Ledger's line jumps on a check's day, marked with a diamond. **All balance checks** lists
  them, to change or remove.
- A check is neither income nor expense: it moves only the running total and "what you have
  saved".

## Text search in Analytics

- **Type a shop, a word or a category** beside Year and Group by, and the table, the totals and
  every chart count only what matches. Case and accents don't matter.
- **From a search to the entries**: "Show them in the Ledger" lists every match, and a
  double-clicked cell shows exactly the entries behind it.
- **The Ledger's filter takes words** too.

## A check for updates

- Saldo checks, when it starts, whether a newer version is out, and says so with a small notice
  (Download, Later, Skip this version). Without a connection it says nothing.
- **Settings → Help → Updates**: a switch to turn the check on start off, and a Check for updates
  button that says what it found. The only thing sent is a request for the newest version's
  number.
- Saldo doesn't install the update itself: Download opens the release page, where the Windows zip
  and the Android APK are.

## Smaller new things

- **First day of the week** is a setting in Settings → General: Monday, Sunday, Saturday or
  Friday. The Ledger's week, Analytics' week columns and the calendar follow it. Existing ledgers
  keep Monday; a new one starts from the device's region.
- **The screen can turn** (Android): Settings → General → Screen: Portrait (as before),
  Landscape, or Follow the phone. **Landscape works**: every page fits down the side, the Ledger
  shows its entries, and turning the phone keeps the page and what you were typing.
- **Ctrl+N** adds an entry from any page; **Ctrl+F** opens the Ledger's filter. Settings → Help
  lists the shortcuts.
- **Settings has a cogwheel** in place of the sun.
- **Cash flow and the per-category charts have a value axis**, with the currency on every amount,
  so a phone can read them without hovering.
- **A new database takes its currency from the device's home location**: a Dutch user on an
  English Windows is offered euros.

## Fixed

- The Analytics guide waits until there is data, instead of greying an empty page.
- The Emergency fund's one-offs switch no longer overprints the months on a window about 750 wide.
- The Ledger's table keeps at least four rows on a short window: the chart shrinks and folds.
- On a phone, Import a file comes before the list of recent imports.

## What happens to your data

- **Before the update, Saldo makes a backup and checks it**: the copy must open, pass SQLite's own
  integrity check and hold every row. **Only then does it update.** If the copy can't be made or
  doesn't check out (a full disk, say), Saldo changes nothing and tells you: try again, or close
  Saldo. Your data stays as it was.
- **What the update changes**: it adds tables for import's undo, for sync's own bookkeeping and
  for balance checks. **Nothing you entered is changed.** A ledger from 0.1.0 also loses its
  "Uncategorized" category if nothing ever used it, as 0.2.0 already did.
- **Tested**: every earlier version's data (0.1.0 to 0.4.0) comes through the update value for
  value, and so did a copy of Joshua's own data, from 0.1.0's shape: every table, row and figure
  the same.
- **If anything looks wrong**: Settings → Data → Restore a backup. The backup made just before
  the update is marked "before update". Restoring it puts your data back exactly as it was; to
  use it with the old Saldo, put the old `Saldo.exe` back too.
- **Before a device's first sync** Saldo makes another checked backup, marked "before sync".

## Not done yet

- **A real Android phone** hasn't been tried, only the emulator, so Google sign-in on Android is
  untried.
- **Google Drive's app is still in Google's "Testing"**: only people Joshua adds can sign in, and
  they sign in again once a week. Publishing it needs Joshua's website for a privacy policy.
- **Sync's rules are a first version**, for review: try them before trusting them with changes
  on both devices at once.
- **WebDAV** (your own server) comes after 0.5.0, before 1.0.0.
- The four small animations from 0.2.0, and the Analytics table's cells for screen readers.
