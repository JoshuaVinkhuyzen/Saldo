# Saldo 1.0.0

23 December 2026 · follows 0.6.0 (6 December 2026)

**Windows:** download `Saldo-Setup.exe`. **Android:** download `Saldo-1.0.0.apk`. The other files are for
Saldo's own updates.

The first public version. Saldo is free, and its code is open for anyone to read, use and change
under the GPL 3.0.

## Updating from 0.5.0 or 0.6.0

1. **Make a backup first**, on each device: Settings → Data → Back up now.
2. **Update your PC and your phone on the same day.** A device on an older version stops syncing until
   it is updated too. Nothing is lost while it waits.
3. **Windows:** run `Saldo-Setup.exe`. It finds the ledger you have. After that you can delete the old
   `Saldo.exe`. Windows warns about an unknown app: "More info", then "Run anyway".
4. **Android:** open the APK and install it over the old app. Never uninstall first: that removes the
   app's data.

## New

- **An installer for Windows.** Saldo is in the Start menu and installs new versions by itself.
- **Entries in any of 30 currencies**, converted at that day's rate from the European Central Bank, with
  the original amount kept below it. You can also change your main currency.
- **Savings places.** A balance check can be split over a bank account, a pocket or cash, each in its own
  currency.
- **Backup and sync through your own server** (Nextcloud, ownCloud and most NAS boxes, over WebDAV)
  instead of Google Drive. Google sign-in is now open to everyone.
- **Nine more languages**: German, French, Spanish, Italian, Brazilian Portuguese, Russian, Chinese,
  Japanese and Korean. All of them are translated by AI, so please report what reads badly.
- **Change the date of several entries at once** with Select in the Ledger.
- **Ask for OneDrive** in Settings → Data counts how many people want it.

## Better

- **Undo** after adding or changing an entry, and **Ctrl+Z** for whatever Undo is on screen.
- **Ctrl+S** syncs now.
- **Typing on Category or Subcategory** searches the list, and Tab skips the New buttons.
- **The running total** has one button for its options, and Lifetime no longer starts with a spike.
- **On a phone**, sliders and charts follow your finger, and search boxes stay above the keyboard.
- **The page guides** no longer point at the wrong place or at charts that aren't there.
- **Settings → Help** has the licences and the privacy policy.

## What happens to your data

- The first start adds a few empty columns, for the original currency of an amount and for savings places.
  **No stored amount, date or name changes**: ledgers made by every version since 0.1.0 are compared value
  by value after the update in Saldo's tests.
- Saldo makes and checks a backup before it updates the ledger. If that backup fails, it changes nothing.
- An older Saldo can't open a ledger once 1.0.0 has updated it.

- **Android: Saldo is no longer part of the phone's automatic backup to Google**, because that copy was
  not locked with your passphrase. If you relied on it, set up sync or a backup in Settings → Data.
  Otherwise a lost phone means a lost ledger.

## Known limits

- The Windows installer isn't signed yet, hence the warning.
- Saldo isn't in Google Play yet.
