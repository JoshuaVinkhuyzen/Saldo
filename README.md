# Saldo

Saldo is a free income and expense tracker for one household, for Windows and Android. You write down
what comes in and what goes out, whichever bank it went through, and Saldo shows where the money goes.

- **Your own categories**, set against weeks, months or years.
- **An emergency fund** worked out by a stated rule: an average month of yours, times the months you
  want covered.
- **Investments, pensions and debts**: what you paid in against what they are worth, and when a debt
  is paid off at this pace.
- **Any currency**: an amount paid abroad is converted at that day's rate.
- **Export and import**: everything you entered as CSV, and CSV or Excel files back in.
- **Twelve languages**, translated by AI. If a text is wrong, please say so.

## Download

Take the newest from [Releases](https://github.com/JoshuaVinkhuyzen/Saldo/releases/latest):

- **Windows**: `Saldo-Setup.exe`. It needs no administrator rights and keeps itself up to date. It isn't
  signed yet, so Windows warns the first time: "More info", then "Run anyway".
- **Android** (9 or newer): `Saldo-<version>.apk`. Open it on the phone and allow installing from this
  source. A new version installs over the old one and keeps your data.

## Your data

Your ledger stays on your device. There is no account and there are no advertisements. If you want a
backup or the same ledger on two devices, Saldo can use your own Google Drive or your own WebDAV server
(Nextcloud, for example), and encrypts everything first with a passphrase only you know. The
[privacy policy](https://saldo.joshuascomputerhulp.nl/privacy) says exactly what is sent and when.

## Something wrong, or an idea?

In Saldo: Settings → Help → Report a bug. Or [open an issue](https://github.com/JoshuaVinkhuyzen/Saldo/issues).
Issues are public, so leave out amounts and names.

## Building it

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```
dotnet tool restore
dotnet test
dotnet run --project src/Saldo.Desktop
```

A build of your own has no Google Drive: that takes a Google client of your own
([docs/google-drive-setup.md](docs/google-drive-setup.md)). To try things without touching your real
ledger, set `SALDO_DATA_DIR` to an empty folder. How everything fits together is in
[CLAUDE.md](CLAUDE.md), and what each page does in [docs/screens.md](docs/screens.md).

## Licence

Saldo was made by Joshua van Saarloos Vinkhuyzen and **built with [Claude Code](https://claude.com/claude-code)**.
It is free software under the [GNU General Public License, version 3](LICENSE): use it, change it and
share it, but keep the credit, and share the code of any version you hand out. See
[NOTICE.md](NOTICE.md) and [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
