# The road to 1.0.0, and what comes after

What is decided about where Saldo goes, and what was found out along the way, so it does not
have to be worked out again. The purpose and principles are in [CLAUDE.md](../CLAUDE.md) →
"What Saldo is, and why". Started 2026-11-16 from Joshua's answers and the earlier notes in
CLAUDE.md and VISION.md.

---

## 1.0.0

**Windows and Android, with every feature Joshua will definitely use, cloud sync included**
(Joshua, 2026-11-16). **What comes after 1.0.0 is for other people**: multiple accounts, a bank
link, other platforms.

Known to be in it, beyond what 0.2.0 has:

- the Avalonia UI on Windows and Android (below)
- cloud sync (below)
- **CSV import and CSV export**. Import comes only with export, never alone (Joshua,
  2026-11-16). Saldo must never hold data it cannot give back.
- what the 0.2.0 round asked for: debt tracking, the emergency fund set against what is saved,
  a starting balance, an interest rate on savings
  ([feedback-2026-11-15.md](feedback-2026-11-15.md))
- **Indonesian**, beside English and Dutch (Joshua, 2026-11-16). **Done** the same day.
- **Nine more languages** (Joshua, 2026-12-22: about the ten that other developers translate
  into): German, French, Spanish, Italian, Brazilian Portuguese, Russian, simplified Chinese,
  Japanese and Korean. **Done.** Claude translated them, to be put right through feedback. Polish
  is the next candidate. The import's column guesses still know only English, Dutch, Indonesian,
  German and French names; in another language the user picks the columns.
- what Joshua asks for in later rounds

**The versions on the way** (Joshua, 2026-11-16; debt moved into 0.3.0 on 2026-11-18):

| Version | What it brings |
|---|---|
| **0.3.0** (finished 2026-11-18) | Wider ViewModel tests, **the Avalonia UI** for Windows and Android (below), **a starting balance**, **an interest rate on savings**, **the emergency fund set against what is saved**, and **debt tracking**. See [patch-notes-0.3.0.md](patch-notes-0.3.0.md). |
| **0.4.0** (finished 2026-11-21) | **Polish on both platforms**, and the first Android build handed out (Joshua, 2026-11-20). See [patch-notes-0.4.0.md](patch-notes-0.4.0.md). It answers [feedback-2026-11-20.md](feedback-2026-11-20.md): one font on Windows and Android, the phone layouts, what Android owes (below), and the bugs from checking 0.3.0. No new features. |
| **0.5.0** (finished 2026-11-26) | See [patch-notes-0.5.0.md](patch-notes-0.5.0.md). Also balance checks, a check for updates and a Data tab (Joshua, 2026-11-22 to 24). **Every feature left for 1.0.0**, and the first version Joshua tests with his real data. Joshua's priorities: **Google Drive** (encrypted backup, then sync), then **import and export**: CSV export of everything, and one import for CSV and Excel with a column-mapping step (Joshua, 2026-11-21). Also: first day of week, text search, and the screen's rotation as a setting. **The one-off threshold is not before 1.0.0** (Joshua, 2026-11-23). **WebDAV is not in it.** |
| **WebDAV** | **Built** (after 0.6.0; Joshua asked for it again on 2026-12-22): the user's own server beside Google Drive. |
| **0.6.0** | **Another round of testing and bug fixing.** |
| **1.0.0** | **The first public version**: open source, the Windows installer, currencies, savings places, the user's own server and twelve languages. See [patch-notes-1.0.0.md](patch-notes-1.0.0.md). |
| then | Google Play ([google-play.md](google-play.md)). |

---

## One UI: Avalonia on Windows and Android

**Decision (2026-11-16; Joshua left it to Claude, with speed as the condition):** one UI,
Avalonia, on both platforms, and WPF retired. **Done in 0.3.0.**
0.3.0 handed out only the Windows exe; **0.4.0 hands out the first Android build** (Joshua, 2026-11-20). Two UIs would mean two sets of views to keep
alike for ever, so two are only worth it if speed demands it.

**The one reason to keep WPF for Windows is speed** (Joshua's concern). So the move starts with
a measurement, not a rewrite:

1. Build the heaviest screens first in Avalonia: the Analytics pivot (a year of weeks, all
   categories expanded) and the Ledger with a few thousand entries.
2. Time them against WPF the way [tools/ui-testing.md](../tools/ui-testing.md) → "Measuring
   speed" describes: a `Stopwatch` to the log, in a fresh process.
3. If Avalonia is about as fast or faster, go on with Avalonia alone. If it is clearly slower
   on Windows and cannot be made fast (a drawn pivot rather than a DataGrid is the likely fix
   either way; see known problem 7), keep WPF for Windows and Avalonia for Android. Both draw
   the same `Saldo.Presentation`, so this costs views, not logic.

### The speed test: results (2026-11-16)

Measured with the built-in speed test ([tools/ui-testing.md](../tools/ui-testing.md) →
"Measuring speed"): Release builds, a fresh process per run, nothing attached, 5,049 entries
(`seed.cs --large`), a 1320×820 window. Three runs of each, interleaved; the figures are
medians in milliseconds, **total / UI** (UI = from the page's data changing to the window having
caught up, which includes up to one frame of waiting).

| Step | WPF (DataGrid pivot) | Avalonia, drawn pivot | Avalonia, DataGrid pivot |
|---|---|---|---|
| Start: process start to the Ledger drawn | 2,427 | 3,160 | 3,151 |
| Ledger: Lifetime, all 5,049 entries | 337 / 77 | 273 / 14 | 274 / 15 |
| Ledger: back to This month | 67 / 63 | 29 / 25 | 26 / 21 |
| Ledger: scroll one screen (median / slowest) | 15 / 42 | 17 / 33 | 17 / 28 |
| Analytics: first visit | 864 / 510 | 550 / 135 | 1,180 / 743 |
| Analytics: Group by weeks (53 columns) | 611 / 416 | 286 / 98 | 915 / 727 |
| Analytics: open every category (64 rows × 53 weeks) | 814 | 32 | 2,005 |
| Analytics: change year, weeks, all open | 939 / 746 | 282 / 88 | 1,452 / 1,263 |
| Analytics: Group by months, all open | 809 / 610 | 277 / 83 | 1,185 / 1,017 |
| Analytics: scroll the page one screen (median / slowest) | 6 / 83 | 17 / 50 | 17 / 50 |

What it says:

- **Like for like, Avalonia's DataGrid is slower than WPF's**: the pivot as a DataGrid takes
  about 1.5× as long on every change, and opening every category 2.5×.
- **Drawn, the Avalonia pivot is about three times faster than WPF's DataGrid** on every change
  of year or grouping (about 90 ms of UI work against 600–750), and opening every category is
  instant. The drawn pivot is `Saldo.UI/Controls/PivotTable`; it fixes known problem 7 on the
  Avalonia side.
- **The Ledger is as fast or faster** in Avalonia, with the same DataGrid control kind on both
  sides (virtualised rows). Scrolling is a frame either way; the 17 ms against 6 ms on a scroll
  step is how each UI waits for its frame, not work.
- **Starting is about 0.7 s slower** (3.2 s against 2.4 s), both as plain JIT-compiled builds.
  ReadyToRun, which the single-file exe can use, is the usual cure for both. **Tried on
  2026-11-17 (below): it puts Avalonia ahead.**
- Not drawn for the comparison: WPF with a drawn pivot. It would very likely be fast too, but
  the point of the test was whether Avalonia can be made as fast as WPF is today, and it can.

**Decided by Joshua on 2026-11-16, on these numbers: Avalonia only.** Avalonia takes Windows
too, and WPF is retired once every page is drawn in Avalonia (milestone 5, after Joshua's yes).

**WPF retired, 2026-11-17** (Joshua: "Yes, retire WPF"). `Saldo.App` is gone; the exe comes
from `Saldo.Desktop`. The published single-file exe, timed from start to the Ledger drawn on
the same 5,049 entries:

| Build | Size | Start |
|---|---|---|
| WPF 0.2.0 (compressed) | 69 MB | 2.4 s |
| Avalonia, compressed | 50 MB | 3.5 s |
| **Avalonia, compressed, ReadyToRun** (chosen) | **71 MB** | **1.7 s** |

ReadyToRun halves the start for 21 MB more, and starts faster than WPF did. The graphics
libraries' native debug symbols (about 100 MB) are left out of the publish.

**What carries over untouched:** `Saldo.Core`, `Saldo.Presentation`, the tests, the charts'
data. The views, controls and themes are redrawn.

**The layout becomes adaptive:**

- a wide window keeps the sidebar and several columns
- a middle width gets an icon rail
- a phone gets bottom navigation, one page at a time
- the Ledger's table becomes a list of cards on a phone, and the summary cards stack
- targets are sized for fingers

**Android, 2026-11-17: it runs.** `Saldo.Android` builds (Release: a 40 MB APK, trimmed) and
runs on an Android 15 emulator: the first-time setup, the page guides, a live theme switch,
adding an entry (saved, and still there after a restart), the Ledger as cards, Analytics, the
Emergency fund and Back. **EF Core works under the trimmer** for migrating, reading and
writing. The data lives in the app's own storage (`files/Saldo`). Decided later: 0.4.0, not 0.3.0,
hands out an Android build.

**The font: Open Sans everywhere**, shipped with the app (Joshua, 2026-11-21; Manrope from
2026-11-17 until then).

**Owed on Android** (struck: done in 0.4.0, on the emulator; see
[feedback-2026-11-20.md](feedback-2026-11-20.md)):

- ~~the keyboard covers a dialog's lower half; the dialog should move up or scroll~~: dialogs
  stop above the keyboard and scroll, and open with it down (A-H2)
- ~~Settings offers "Open the backups folder" and "Open the log folder", which a phone cannot
  do: share the files instead~~: **Share a copy…** and **Share the log**, through the share sheet
  (A-M1)
- ~~backups in and out go through the system's file picker (`PlatformFiles`), not yet tried on
  a device with files on it; restoring, and the restart after it, not yet tried~~: tried on the
  emulator on 2026-11-20 and working; the `.db.db` name is fixed (A-L2)
- ~~texts that say "computer" or "Windows" (the first-time setup)~~: they say "device" (A-L6)
- ~~an app icon of Saldo's own, and the status bar's colour in the dark themes~~: an adaptive
  icon, the sidebar's S badge (Joshua, 2026-11-21); the status bar was right, the navigation bar now follows the theme too (A-L7)
- ~~a custom range's two date fields do not fit a 360 dp phone; the Investments holdings and the
  Debts tables squeeze~~: the range shares the phone's width, and holdings, debts, valuations and
  balance updates are cards on a phone (the phone layouts, 0.4.0; with the Ledger scrolling as
  one, the pivot's swipe and the fund's − and +)
- timing on a **real phone**. On the emulator (2026-11-21), full AOT took the first frame from
  4.9 s to 2.5 s and the Ledger from about 5.8 s to 3.5 s, for a 69 MB APK instead of 42 MB. An
  EF compiled model was not tried: it would have to be made again after every change to the
  model, and start-up hardly depends on the data
- not yet seen: a share of a `.db` reaching another app (the emulator has none that takes one;
  the log reached Messaging), and the share sheet, keyboard and icon on a real phone
- landscape: **locked to portrait in 0.4.0** (A-H3); a rotation setting and a landscape layout
  are for 0.5.0

**Android work already known** (from the 0.1.0 code review):

- ~~backups in and out through the share sheet~~ (0.4.0)
- an EF compiled model, for start-up time (not tried; see above)
- ~~EF Core under the trimmer (unchecked)~~: works (2026-11-17), with full AOT too (0.4.0)
- the pinned SQLite native library already ships Android builds

**No iPhone.** Apple's developer programme is a yearly fee, and Saldo is to cost little or
nothing to run (Joshua, 2026-11-16). Linux and macOS come after 1.0.0, if at all; Avalonia
makes them possible, not owed.

---

## Cloud sync — in 1.0.0

**Where the data lives:** in storage the **user** owns, **never on a server Saldo runs**. That
keeps the running cost at zero and means Joshua never holds anyone's financial data.

- **Google Drive** first (Joshua, 2026-11-16).
- **Their own server** as well, for users who have one (Joshua, 2026-11-16). **WebDAV** is the
  likely single answer: Nextcloud, ownCloud, Synology and most home NAS boxes speak it, and so
  do several hosted services. OneDrive and Dropbox could follow behind the same interface.
  **OneDrive is not built for now** (Joshua, 2026-12-22): Settings → Data has **Ask for OneDrive**, and the
  relay counts the votes, one per Saldo (`relay/bug-reports/README.md`, "Votes").
  **WebDAV comes after 0.5.0, but must be in before 1.0.0** (Joshua, 2026-11-21). 0.5.0 builds
  Google Drive behind the storage interface so that WebDAV needs nothing else changed.
- So sync is written against **one small storage interface** (list, read, write, delete a file),
  with Google Drive and WebDAV as its first two implementations.

**What Google Drive takes:**

- a Google Cloud project with an OAuth consent screen
- a "desktop app" OAuth client signing in through the browser (PKCE, loopback redirect), and an
  Android client for the phone
- the `drive.file` or `drive.appdata` scope, so Saldo sees only its own files. This avoids
  Google's heavier security review.
- `Google.Apis.Drive.v3` and `Google.Apis.Auth`
- the refresh token kept with DPAPI on Windows, and the Keystore on Android

Free to run.

**Backup to the cloud before sync.** Uploading an encrypted `VACUUM INTO` snapshot on close or
daily, with Restore, was estimated at two to three days. The restore half already exists. It is
a useful first step, and the upload and sign-in code is the same that sync needs.

**Built in 0.5.0: the encrypted backup to Google Drive** (`Saldo.Core/Cloud`). What sync builds on:

- **The storage interface** `ICloudStorage`: list, read, write (replace whole or not at all),
  delete, in one folder, plain file names. Nothing of Drive's is in it. Behind it:
  `GoogleDriveStorage` (REST over `HttpClient`, source-generated JSON, `drive.file`, a visible
  "Saldo" folder at the top of My Drive, resumable uploads, deletes go to Drive's bin) and
  `FolderCloudStorage` (`SALDO_CLOUD_FOLDER`, for tests and UI checks; a missing folder is "no
  connection"). **`CloudStorageContractTests` is what WebDAV must pass**: one subclass, and it
  slots in with nothing else changed (a `WebDavConnector` beside `GoogleDriveConnector`, and its
  sign-in: a server address, a user name and an app password in the `SecretStore`).
- **Sign-in** (`IGoogleAuthorizer`): Windows through the system browser, loopback redirect and
  PKCE (`GoogleLoopbackAuthorizer`, a plain socket; the refresh token kept with DPAPI); Android
  from the phone's accounts through Google Play services' authorization client
  (`PlayServicesAuthorizer`; no refresh token at all, Play services holds the permission).
- **Not Google's .NET library** (`Google.Apis.Drive.v3`): it brings Newtonsoft.Json and
  reflection, which trimming and Android's full AOT handle badly, for the five calls Saldo makes.
- **The OAuth client** is built in from a gitignored `src/GoogleOAuth.props` (or
  `SALDO_GOOGLE_CLIENT_ID`/`_SECRET`); a build without it has no Google Drive.
  [google-drive-setup.md](google-drive-setup.md) is Joshua's click-by-click guide to the Google
  Cloud project, the consent screen, both clients and publishing.
- **When it runs:** a minute after start, then hourly, each time only if 20 hours have passed since
  the last (`CloudBackupTimer`), and on Back up now. Not on close: Android ends an app without
  saying so, and Windows would wait on the upload. An unchanged ledger is not sent again (a hash of
  the snapshot). A failure never touches local data: it is logged and said quietly in Settings;
  without a connection it tries again the next hour.
- **What is kept:** the newest 10 backups, and the newest of each of the last 12 months.
- **Restore** downloads, decrypts and checks, then hands over to the local restore (the current
  data set aside first, a restart after). On a new device this is how the data arrives.
- **Device state** (who is signed in, the last backup) is `Cloud/state.json` in the data folder, not
  the database: a restore must not bring back another moment's link to the cloud.

**Built after 0.6.0: the user's own server** (`Saldo.Core/Cloud/WebDav`), for backup and sync alike.
The files and their format are exactly Google Drive's, so nothing in the sync format changed.

- **One place at a time.** `CloudBackupService` takes a list of connectors; `CloudState.Connector`
  says which is in use. A device on Google Drive stays there until its user connects a server.
- **Finding the folder** (`ServerAddress`): the address as typed, then Nextcloud's and ownCloud's
  paths from it. The user's folder gets a "Saldo" folder.
- **Whole or not at all**: a PUT to `<name>.partial`, then a MOVE. Leftovers go after a day.
- **Not the server** (a hotel's page, another device with that address elsewhere) is "no
  connection", never an empty folder.
- **Security**: https, or http only to an address that can only be at home; Basic and Digest; no
  redirects followed with the password; a self-made certificate only by the fingerprint the user
  trusted. Address, name and password are one secret in `Keys/` (`cloud-server`).
- **`SocketsHttpHandler` on Android too**: Android's own handler refuses PROPFIND, MKCOL and MOVE.
  Android 17 asks a permission for the local network once an app targets it: to do when
  `Saldo.Android` moves past API 36.
- **Tried on** Nextcloud 32 and Apache's mod_dav (Basic, Digest, its own certificate, and behind an
  https proxy), 2026-12-22. Not on a real NAS or from a phone yet.

**Built in 0.5.0: sync between devices** (`Saldo.Core/Cloud/Sync`; a prototype of the rules
for Joshua to try). It sits on the backup's pieces: the same `ICloudStorage`, passphrase,
`CloudCipher` and sign-in, nothing of Drive's, and the backup stays beside it. Data-safety rule
5, **sync never loses a change**, is what it is built around.

- **What travels: each device's whole ledger, in one file of its own.** `Saldo sync <device id>
  <counter>.saldo`: JSON (`SyncFileData`, format `saldo-sync` version 1), gzip, then
  `CloudCipher`. Every row with a Uid (entries with their bin flag, categories, subcategories,
  valuations and balance updates, the starting balance, balance checks), every removal (from `DeletedRecord`),
  the carried settings (`SaldoExport.SettingIsCarried`; the formats as **one** item, so they come
  as a set), and the conflicts the device knows. Never import batches, device-only settings or
  `Keys/`. References travel as the Uids they point at, times as ticks, amounts plain.
  - **Why the whole state and not a log of changes.** It is the snapshot and the log at once: a
    device offline for a month, or a new one, reads one file per other device and has
    everything, with nothing to replay and nothing to compact. Joshua's PC with 922 seeded
    entries made a **44 kB** file. A log becomes worth it only at tens of thousands of rows.
  - **Each device writes only its own file**, so two never write the same one. Its counter is in
    the name, so an unchanged file is known from one listing (a slow listing costs one call), and
    the older file goes once the new one is up.
  - **An interrupted upload**: the storage writes whole or not at all (the folder through a
    `.partial`, Drive through a resumable upload), and AES-GCM's last-chunk flag shows a cut
    file as damaged, which is left out that round. Everything sync writes here is in one
    transaction and committed **before** the upload, so a failed upload just goes up next time.
- **Which version is newer: version vectors, not clocks.** Each row carries, per device, the last
  of that device's changes it knows (`VersionVector`). A version made after seeing another always
  replaces it, however wrong a phone's clock is. **What changed here** is found by comparing every
  row with a hash of what it was at the last sync (`SyncRow`), so any path is seen: a service, an
  import, its undo, a direct SQL update. (A hybrid logical clock was the alternative; vectors
  were chosen because they also tell *whether* two changes clash, which a clock cannot, and that
  is what decides whether something is kept aside.)
- **The conflict rule (row by row, the later change wins, the other is kept).** Two versions
  neither of which saw the other: the one with the later change time wins, ties by a hash so
  every device picks the same, and the loser is kept whole in `SyncConflicts`, **which travel
  too**, so each device lists every conflict, one found on two devices is one (its id comes from
  what clashed), and Put back or Dismiss on one goes to all. A removal against an edit is the same
  rule. Two versions that hold the same (only the time differs) are no conflict.
  - **Put back** writes the version set aside as a change made now, so it wins everywhere, and
    keeps the one it replaced in the conflict, so that can be undone too.
- **Rows that clash by rule, not by Uid** (`SyncMerge.ApplyRules`, the same on every device):
  - **two categories of one name** (ignoring case), or two subcategories of one name under one
    category, or two with one role: **merged into one**, the built-in or the oldest kept;
    everything in the other moves over (entries, valuations, subcategories, which may merge in
    turn); its name and colour are noted (Dismiss only).
  - **two valuations or balance updates of one holding on one day**, **two balance checks on
    one day** (0.5.0), and **two starting balances**: the later is kept, the other set aside
    (Put back swaps them). Balance checks travel as table `BalanceChecks` (Date, Amount,
    CreatedUtc, ModifiedUtc); the file stays format version 1, since no released Saldo syncs.
  - **a category or subcategory removed on one device while another put something in it**: it is
    kept (noted, nothing to put back). An entry in the bin goes with what it was in, as a delete
    here does.
- **The first sync on a device** makes a **checked `before-sync` backup** first
  (`BackupService.BackUpCheckedAsync`, the update gate's check). A device with no data (no entry,
  valuation, subcategory, starting balance or balance check) takes the cloud's; the first device puts its own up;
  a device with data meeting a cloud with data **asks**: **Merge both** (by Uid, with the rules
  above) or **Use the cloud's data** (this device's rows, settings and import batches replaced;
  nothing of it goes up). Joshua's case, a PC with real data and then a new phone, never asks.
- **Who a device is.** A device id, kept in the database (`SyncState`) and, bound to the
  device, in `Keys/`. A database that is not the one this device last synced joins again under a
  new id, through the same first sync: another device's database (a restored cloud backup), a
  data folder copied to another computer, another account, or **a database restored from a
  backup** (its own file in the cloud is ahead of it; its old file goes once it has joined).
- **The passphrase.** The check file is read first: a key that no longer fits (a wrong one, or
  changed on another device) stops sync before anything here changes, and the card asks for the
  new one. A device's file locked with an older passphrase is left out, quietly, until that
  device is given the new one. A file from a newer Saldo (format or cipher) stops sync with
  "update Saldo here".
- **When it runs** (`CloudSyncTimer`): a few seconds after start, a minute after a change here,
  every 15 minutes while open, on Android when Saldo comes back to the front, and on **Sync now**.
  Never in the way: a failure is a quiet caption, no connection waits for the next time. What it
  brings in reloads the pages, and a theme, language or format chosen elsewhere applies at once.
- **Tested** with two (or three) data folders sharing a `FolderCloudStorage`: conflicting edits
  and a removal against an edit both ways, put back, the three rule clashes, a month offline
  against three hundred changes, a wrong and a changed passphrase, an upload cut off, a damaged
  file, joining with data (ask, merge, replace), a restored database, an import and its undo, and
  every golden ledger carried to a new device; **after each, both devices hold the same ledger
  value for value** (`UidView`, over `DatabaseInventory`; device-only: the integer ids, the sync
  tables, import batches, removal notes, rotation, setup and guides).
- **Left for later:** "make the cloud match this device" (to roll every device back to a backup;
  today a restored database merges or takes the cloud's), forgetting a device that is gone for good
  (its file stays, harmless), and a log of changes if ledgers ever grow very large.

### Encryption — decided: everything synced is encrypted first

**Decided by Joshua on 2026-11-16.** Every file Saldo puts in cloud storage, whether a backup
or sync data, is encrypted on the device before upload, with a key only the user's passphrase
gives. This holds for Google Drive and the user's own server alike. Why:

- **Google can read what is stored on Google Drive.** So can anyone who gets into the user's
  Google account, anything else that account has granted access to, and anyone with a legal
  claim on it. A file of every income and expense for years is about as personal as data gets.
- **Saldo turned down a bank link partly for privacy.** Uploading the same data readable would
  undo that.
- **It is cheap here.** Sync merges on the devices, so the storage only ever needs to hold files
  it does not understand. Encrypting a file before upload and decrypting it after download is
  a small layer, and it works the same on Google Drive and WebDAV.
- **The cost is a passphrase.** The user sets one on the first device and types it once on
  each new device. **Lose it and the cloud copy cannot be read**, by anyone. The local data and
  local backups are not affected. That has to be said plainly when it is set up.
- For someone syncing to their own server it matters less, but the same code path keeps it
  simple.

How: a key derived from the passphrase (Argon2id, or PBKDF2 with many rounds),
AES-GCM per file, and the key kept on each device (DPAPI / Keystore) so the passphrase is not
asked again.

**Built in 0.5.0** (`CloudKey`, `CloudCipher`, `CloudBackupService`):

- **PBKDF2-HMAC-SHA256, 600 000 iterations** (OWASP's figure), not Argon2id: PBKDF2 is in .NET
  itself (no package, nothing native per Android ABI, nothing for full AOT to trip over).
  Argon2id resists graphics cards better but needs a third-party package. The key is derived once
  per device, so the cost is one pause; the count is in every header, so it can be raised later.
  A passphrase needs 10 characters.
- **The file format** (`SALDOENC`, version 1): a header with the key derivation, its iterations,
  the salt, a **key check** (an HMAC of the key, so a wrong passphrase is recognised as such and
  never taken for a damaged file) and the file's own salt; then **AES-GCM in 256 kB chunks**,
  each with its own nonce and a last-chunk flag (age's STREAM), all bound to the header. Each
  file has a key of its own (HKDF from the passphrase's key and the file's salt). A cut, a
  reordered chunk or a changed header byte is "damaged"; a newer version or key derivation says
  so. `AesGcm` works in the Release APK on the emulator (checked 2026-11-22).
- **One passphrase at a time.** A small `Saldo passphrase check.saldo` in the folder holds proof
  of the current one: a new device checks what is typed against it, and a device whose passphrase
  was changed elsewhere stops backing up with the old one and asks for the new one.
- **Changing it** locks every backup in the cloud again with the new one. **Forgetting it** sets a
  new one; the old backups stay, unreadable (one can still be opened with the old passphrase if it
  comes back to mind), and are pruned in time.
- **On the device:** the key and the sign-in in `Keys/` in the data folder, locked with DPAPI
  (Windows, the current user) or a Keystore AES key (Android). Never in the database, the log or
  the state file.

---

## A direct bank link (PSD2) — after 1.0.0, maybe never

**Always optional** if it comes (Joshua, 2026-11-16). Manual entry and CSV import stay
first-class. It may come with a 2.0.0 once there are users who want it, or never if it is too
hard.

**What it would take** (structural facts; prices and terms not checked):

- **Banks only hand account data to licensed parties.** In the EU that is an account
  information service provider registered with the national supervisor (De Nederlandsche Bank
  in the Netherlands), with insurance and compliance duties. That is out of reach for one
  person.
- **The alternative is an aggregator** that holds the licence: GoCardless Bank Account Data,
  Enable Banking, Tink, Salt Edge and others. Their terms change; free tiers for personal use
  have come and gone.
- **An aggregator's credentials cannot ship inside an open-source app.** Anyone could copy
  them. So it needs a small server in between, which means a running cost and a place where
  bank data passes through Joshua's hands. Both go against the principles.
- **Consent expires.** The user re-authorises each bank every 90 to 180 days.
- **The bank's transactions still need categories.** That means rules ("Albert Heijn" →
  Groceries) and a way to match imported rows against ones typed by hand.

**The cheap version of most of this is CSV import.** Every Dutch bank exports transactions as
CSV, and many as CAMT.053. Rules for categories and duplicate matching are needed for that too,
so they are worth building with CSV import, and would serve a bank link later.

---

## Multiple accounts — after 1.0.0

May be argued for after 1.0.0. **Until then, develop as if there will never be accounts:** no
design bends towards them. If they come, big changes are accepted then (Joshua, 2026-11-16).
The starting balance, the saved-money guess and debt tracking are built without accounts in
mind, even though accounts might later replace parts of them.

---

## Open source

**Saldo will be open source, free for anyone to use and change**, with **credit to Joshua kept**
by anyone who uses the code, and **a plain statement that it was built with Claude Code**
(Joshua, 2026-11-16).

**The licence: GPL 3.0** (Joshua, 2026-12-22; Apache-2.0 and MIT were the alternatives). Anyone may
use, change and sell Saldo, but whoever hands out a changed version must share its code under the
same licence and keep Joshua's copyright notice. Joshua owns the code, so he can still sell it, put it
in a store, or license it another way as well. Version 3 only: "or later" can be added
afterwards, but never taken back.

- **`LICENSE`** is the GPL's text, **`NOTICE.md`** says whose Saldo is, that it was built with
  Claude Code, and holds the additional permission below; **`THIRD-PARTY-NOTICES.txt`** (written by
  `tools/notices.py`) has the font and every library with its licence. All three are built into the
  app: Settings → Help → Licences.
- **What was checked** (2026-12-22; Windows and Android, Velopack and the exchange rates included):
  - **Open Sans** (SIL Open Font License 1.1) may ship with a GPL app, and its cut-down files may
    keep the name (it reserves none), as long as its licence text goes along.
  - **The libraries** are MIT, Apache-2.0 or BSD, and SQLite is public domain: all fit the GPL 3.0.
  - **Three parts don't fit by themselves**, being under their makers' own terms: **Google Play
    services** (sign-in on Android), **Microsoft's .NET runtime inside the Windows exe**, and
    **Adobe's DNG SDK** inside Skia. The GPL lets the owner allow such parts (section 7), and
    `NOTICE.md` does. **Any new library outside MIT, Apache-2.0 and BSD needs the same check.**
  - The way without Google's library would be signing in through the browser on Android, as on
    Windows. F-Droid would ask for it; Google Play and GitHub don't.
  - **The European Central Bank's rates** are data, not code: free to reuse with the bank named as
    the source. If Saldo is ever sold, buyers must be told the rates are free on its website.
- **Whoever gets a GPL build may expect the code.** So publish the source no later than the first
  release that shows this licence.
- **Outside contributions** come in under the GPL and stay their writer's: after that, licensing
  Saldo another way needs their agreement.

**How it went public** (1.0.0; Joshua, 2026-12-23):

- **The history was checked and cleaned on 2026-11-16.** No database, backup, log, key or
  secret was ever committed. A personal e-mail address on the early commits was replaced by
  the GitHub noreply address, and a real business name in the seed data by "Freelance work".
  Both were rewritten through the whole history, and `main` was force-pushed. **Checked again on
  2026-12-23**, with gitleaks and by hand: the whole history, every pull request and the logs of GitHub
  Actions held no password, key or token. Notes on Joshua's own investments in a feedback file were
  taken out; the old history still has them, one more reason it stays private.
- **The public repository starts fresh, at the 1.0.0 release, without this history** (Joshua,
  2026-11-16). **Saldo-releases was renamed Saldo** and got
  1.0.0's code, so its downloads, its bug reports and the older versions' check for updates carried on
  (GitHub sends the old name on to the new one: **never make another repository called
  Saldo-releases**). The development history is in the private `OLD--Saldo-History`. (That also settles a GitHub detail: it can
  keep commits from before a rewrite reachable by their id, and those never become public.)
- Joshua's full name on commits is fine; personal e-mail addresses are not. Commits use the
  GitHub noreply address.
- GitHub shows the licence by itself from `LICENSE`.
- The Claude Code statement is in the README, `NOTICE.md` and About.

A public repo also settles the bug-report route below.

---

## Getting it to people, and money

**Costs, per platform:**

- **Microsoft Store**: free for individual developers.
- **Google Play**: a one-off registration fee.
- **Apple**: a yearly fee, hence no iPhone.
- **Code signing for a Windows exe outside the Store**: also costs money (a certificate, or a
  monthly signing service), unless SignPath Foundation accepts Saldo. The Store signs for free.

Without signing, SmartScreen warns on first start ("More info" → "Run anyway").

**Updates:**

- For Windows alone, Velopack (GitHub Releases, delta updates) is the light start. The
  alternatives are an MSIX with an App Installer file, or winget.
- Phones update through a store; a sideloaded APK does not update itself. So with Android the
  one-solution answer is **the two stores**, each updating its own app. Saldo's "Check for
  updates" just reads one shared version file (a GitHub release or a small JSON) and points to
  the right store.
- Until then, Velopack, giving way to the Store later.

**Decided for 0.5.0 (Joshua, 2026-11-22): downloads from GitHub, and a check for updates.**

- **No store for now.** Google Play costs a one-off registration fee, and a new personal account
  must first run a closed test with at least 12 testers for 14 days. So the **Windows zip and
  the APK both come from a GitHub Release**, in a **public repository for releases only**
  (no code; this repository stays private). Joshua creates it.
- **Saldo checks for updates on start**, when there is a connection, by reading the latest
  release from that repository. No connection or any error: silent, a line in the log. A newer
  version shows a notice with Download (the release page) and Later. Settings → Help → Check for
  updates does the same on demand and says what it found. A switch turns the check on start off
  (on by default).
- **Built (0.5.0):** `Saldo.Core/Updates` (`UpdateSource`, `UpdateChecker`, `ReleaseVersion`),
  `UpdatesViewModel` (the notice and Help's card), `IPlatformService.OpenUrl`, and Android's
  INTERNET permission. The repository is the one constant `UpdateSource.Repository`
  (`JoshuaVinkhuyzen/Saldo` since 1.0.0). `SALDO_UPDATE_URL` points the
  check at a stand-in (`tools/update-stand-in.py`). Choices: the notice also offers **Skip this
  version**; the check is made at every start, not at most once a day (one small request;
  GitHub allows 60 an hour per address). How to publish a release: `tools/README.md`.
- **Saldo doesn't install updates itself** in 0.5.0. **Since 2026-12-22 it does on Windows**: an
  installer with a Start menu entry, updating itself from the same releases (Joshua; Velopack;
  CLAUDE.md → Packaging). Still open: the SmartScreen warning on the unsigned installer
  ("Signing the Windows installer", below).
- **To watch before 1.0.0: Android developer verification.** Google is to require apps on
  certified Android devices to come from registered developers, even when installed from a file:
  in Brazil, Indonesia, Singapore and Thailand from 30 September 2026 (for apps from
  participating stores, by Google's wording), everywhere from 2027. A free "limited
  distribution" account for hobbyists covers up to 20 devices; a full account needs ID and the
  one-off fee. Sources disagreed on the details (2026-11-22): check Google's own pages then.

**Signing the Windows installer** (looked into 2026-12-23). **Left for now** (Joshua, 2026-12-23): the
warning stays, and SignPath Foundation is tried once Saldo has more users. What was found:

- **Signing alone doesn't remove the SmartScreen warning at once.** Windows then names the publisher,
  but [still warns](https://learn.microsoft.com/windows/apps/package-and-deploy/smartscreen-reputation)
  until the certificate or the file has built up a reputation: by Microsoft's words several weeks and
  hundreds of installs. The dearer EV certificates no longer skip this.
- **The Microsoft Store is the one free way with
  [no warning](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options)**,
  as an MSIX package, which the Store signs. (An exe or MSI in the Store must be signed by its maker.)
  An individual's account is free and asks for an ID and a selfie.
  - The ledger can stay in `%LOCALAPPDATA%\Saldo`: a package can
    [turn off its private AppData](https://learn.microsoft.com/en-us/windows/msix/desktop/flexible-virtualization)
    (`unvirtualizedResources`, Windows 10 1903 or later). Not tried, and not known whether the Store
    accepts it for Saldo.
  - A Store copy must be updated by the Store, not by Velopack. The GitHub installer would stay
    beside it, with its warning.
- **[SignPath Foundation](https://signpath.org/terms)** signs open source for free, with its own name as
  the publisher. It asks for "a certain verifiable reputation", and has turned down
  [another project](https://github.com/AdamSellin/EasyTab/pull/64) as "too new and not visible enough
  yet", welcoming a later try. Saldo is too new for a good chance; apply once it has users to show.
  What it would take then:
  - **the release built on GitHub Actions**, on GitHub's own machines, not on Joshua's PC. The Google
    client goes in as repository secrets (`SALDO_GOOGLE_CLIENT_ID`, `SALDO_GOOGLE_CLIENT_SECRET`),
    which `GoogleOAuth.targets` already reads
  - Joshua approving each signing, and two-step sign-in on GitHub and SignPath
  - a "Code signing policy" on the website and the download page, with who does what. **Not before
    being accepted**: it says SignPath signs Saldo
  - **to ask them**: every part must be open source, system libraries aside, and .NET's Windows
    runtime and Adobe's DNG SDK (inside Skia) have licences of their own (NOTICE.md)
  - signing both the program's files and, after packing, `Saldo-Setup.exe`, with the update package
    made from the signed files
- **Paid**: about $150 to $300 a year for a certificate, and it still warns at first. Microsoft's own
  signing service takes individuals only in the US and Canada.

**Bug reports — direction chosen.** A "Report a bug" button opens a **prefilled GitHub issue**
(app version, Windows build, steps; nothing is sent until the user submits it). **Built for
0.6.0** (2026-12-06): Settings → Help → Report a bug, on the public
repository (`Core/Feedback/IssueLink.Repository`; Saldo-releases until 1.0.0). No token in the app. **Sending from inside the app**
(Joshua, 2026-12-07): through a tiny Cloudflare Worker of Joshua's, `relay/bug-reports`, which
holds a fine-grained token (Issues only, this repository only), stores nothing, and rate-limits;
chosen over a token in the app (anyone could take it out and spam or edit issues as Joshua).
Offline, the report waits on the device (`Reports/`) and goes later; without a relay, or when it
refuses, the browser route stays. The e-mail fallback is
not built yet: it needs an address Joshua chooses. A prefilled
e-mail is the fallback for people without a GitHub account. **Automatic crash reporting is an
explicit opt-in** (off by default, for example Sentry, with no personal data or amounts in the
report). The log (`Logs\saldo.log`, no amounts or names) is what either route attaches.

**Donations — still open** (Joshua, 2026-11-16). Saldo is never sold. Options:

- A Stripe Payment Link with "let customers choose what to pay": no server, opens in the
  browser. Check Stripe's terms on donations for a non-charity; "supporting free software" is
  the usual framing.
- Ko-fi, Buy Me a Coffee, GitHub Sponsors or Liberapay: simpler.
