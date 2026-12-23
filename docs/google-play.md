# Saldo on Google Play

What is decided, Joshua's steps, the forms and the listing. **Paused on 2026-12-23** until Joshua
picks it up again; nothing here holds up 1.0.0 on GitHub. Google's rules were read on 2026-12-22
and 23; its console moves things around, so if a name differs, look nearby.

## Decided, or recommended

- **A personal account** (Joshua, 2026-12-23), so Saldo first needs a closed test with
  [12 testers who stay opted in for 14 days in a row](https://support.google.com/googleplay/android-developer/answer/14151465)
  (step 12). [Everyone can see](https://support.google.com/googleplay/android-developer/answer/13628312)
  the developer's legal name, country and developer email; the full address only for an app that
  makes money on Play.
- **A risk to know:** Google reserves
  ["financial products and services"](https://support.google.com/googleplay/android-developer/answer/10788890)
  for organization accounts (its examples: banking, loans, stock trading, investment funds,
  cryptocurrency) and doesn't say whether a budget app is one. Saldo does none of those, and the
  Financial features form says so, but Google could still ask.
- **Open: trader or not.** Every account
  [must declare it](https://support.google.com/googleplay/android-developer/answer/17594752), a new one
  at once. A trader's phone number and address are public, on a personal account too, and from
  1 March 2027 to users everywhere. A hobby app is usually not a trader's; whether Saldo will ever
  earn money is undecided, and the answer is Joshua's own legal one.
- **The app id stays `app.saldo`.** Another id is another app to Android, and the data on people's
  phones would not come along. Not yet known: whether the id is free on Play. The first upload tells.
- **Play signs with Saldo's own release key**, not one Google makes. The Play version and the
  GitHub APK are then the same app: either updates over the other, the data stays, and Google
  sign-in keeps working (it knows Saldo by this key's SHA-1). **New apps get a Google-made key by default, and the
  choice [can only be changed before the first open-testing or production
  release](https://support.google.com/googleplay/android-developer/answer/9842756).**
- **A copy that Play installed never checks GitHub for updates** (`IPlatformService.StoreUpdates`):
  Play [forbids](https://support.google.com/googleplay/android-developer/answer/16559646) any other
  way of updating. The GitHub APK still checks.
- **Android's automatic backup to Google is off** (Joshua, 2026-12-23): it would put the ledger in the
  user's Google account without Saldo's passphrase. `Resources/xml/data_extraction_rules.xml`
  (Android 12 and later) and `backup_rules.xml` (9 to 11, named in `AndroidManifest.xml`). A direct
  move from phone to phone still carries the ledger, but not `Keys/` and `Cloud/`, so Google Drive is
  connected again there. The cost: someone without Saldo's own backup who loses the phone can't get
  the ledger back from Google. `website/privacy.html` ("What you enter") says so.

**Checked on 2026-12-23:** the bundle builds with no warnings, targets Android 16 (API 36) as Play
asks, and every 64-bit library is aligned for 16 KB pages. **Not tried:** any of it on a phone, and
an install over the GitHub APK.

## Joshua's steps

### A. The account

1. **[Sign up for Play Console](https://play.google.com/console/signup)** with the Google account that
   should own Saldo's listing → **Personal**. It asks for a payments profile with your legal name
   and address, a contact email, a phone number and a developer email (each confirmed with a code),
   and $25 once. The developer email is public: `saldo@joshuascomputerhulp.nl`, so that mailbox must exist.
   - **Developer name** is what people see under the app's name; it may differ from the legal name.
   - **Trader or non-trader:** see above.
2. Wait until Google has verified who you are.
3. **Find the testers**: 12 people with an Android phone and a Google account, better a few more, since
   one who leaves early doesn't count.

### B. Before the first upload

4. *Done on 2026-12-23:* the website and privacy policy are online, and Google sign-in is **In production**
   (docs/google-drive-setup.md, step 7).
5. A session runs the release gate (CLAUDE.md, tools/README.md).

### C. The app in Play Console

6. **Create app**: name `Saldo: Household Budget`, English (United States), App, Free.
   "Free" can't become paid later, which is what Saldo wants.
7. **The signing key, before anything is released.** Find **Play app signing** (under Protected with
   Play → Play Store protection → Manage Play app signing) → **Change key** → provide a copy of your own key from a
   Java keystore. Download the PEPK tool and the encryption key there and run the command Google shows in PowerShell, with
   `--keystore="$env:USERPROFILE\Documents\Saldo keys\saldo-release.keystore"` and `--alias=saldo`.
   Upload the zip it makes. **Check:** the app signing certificate's SHA-256 must start with
   `F2:A2:23:56` and end with `69:75:BA`. If it doesn't, stop: don't release with another key.
8. **Build the bundle** in an ordinary PowerShell window. It asks for the keystore's password and
   needs a few minutes:

   ```powershell
   Remove-Item -Recurse -Force D:\Programing\Projects\Saldo\src\Saldo.Android\bin\Release, D:\Programing\Projects\Saldo\src\Saldo.Android\obj\Release -ErrorAction SilentlyContinue
   $env:SALDO_KEYSTORE = "$env:USERPROFILE\Documents\Saldo keys\saldo-release.keystore"; $env:SALDO_KEY_PASSWORD = [Runtime.InteropServices.Marshal]::PtrToStringBSTR([Runtime.InteropServices.Marshal]::SecureStringToBSTR((Read-Host "Keystore password" -AsSecureString))); dotnet build D:\Programing\Projects\Saldo\src\Saldo.Android -c Release -nodeReuse:false "-p:AndroidPackageFormat=aab" "-p:AndroidSdkDirectory=C:\Users\Joshua\AppData\Local\Packages\Claude_pzs8sxrjxfjjc\LocalCache\Local\Android\Sdk"; Remove-Item Env:SALDO_KEY_PASSWORD
   ```

   It makes `src\Saldo.Android\bin\Release\net10.0-android\app.saldo-Signed.aab`. The build must say
   that Google Drive is built in and that the release key signed it. The APK for GitHub is a second build,
   as in CLAUDE.md → Packaging; the first command clears the folders between the two.
9. **Test and release → Testing → Internal testing**: add your own Gmail address as a tester,
   create a release, upload the `.aab`. If Play says `app.saldo` is taken, stop and tell a session.
10. **On your phone:** back up in Saldo first (Settings → Data → Back up now), and never uninstall.
    Open the test link and install from Play over the app you have. Your ledger must still be there,
    Google Drive must work, and Settings → Help must have no Updates card.
11. **Dashboard:** fill in the forms and the listing below, and choose the countries.
12. **The closed test:** Test and release → Testing → Closed testing. Add the testers' Google addresses,
    create a release with the same bundle, and send them the link once Google has let it through.
    - **At least 12 must stay opted in for 14 days in a row.** Someone who opts out starts again at zero.
    - Nothing says they must use Saldo every day, but Google asks afterwards how much they used it and what
      they said, and can ask for more testing. So ask each to try every page and send a remark, and
      keep the remarks and what was changed for them.
    - A tester who has the GitHub APK keeps their ledger: Play updates over it (step 7's key).
13. **Dashboard → Apply for production.** It asks about the test, the app and why it is ready. The answer
    usually takes up to seven days.
14. Send the **Production** release for review.

`ApplicationVersion` must go up with every upload; it follows from the version (`src/Version.props`). From 2027 Android asks for a registered
developer for APKs outside Play too; the
[Play account covers that](https://developer.android.com/developer-verification/guides).

## The forms

| Form | Answer |
|---|---|
| Financial features | "My app doesn't provide any financial features": Saldo holds, moves, lends and invests no money and connects to no bank |
| Privacy policy | `https://saldo.joshuascomputerhulp.nl/privacy` |
| Contact email (public) | `saldo@joshuascomputerhulp.nl` |
| Ads; government app; health app | No |
| App access | Everything works without signing in. Google Drive is optional and uses the person's own account |
| Target age | 18 and over |
| Content rating | Utility; every question No |
| Category | Finance |

**Data safety**: data is collected: yes, only when the user chooses to send a bug report or a vote
for OneDrive.

- **Other user-generated content** (what they type) and **Diagnostics** (the log's last lines):
  collected, optional, for app functionality. Not "shared": the user sends it, and the dialog says
  anyone can read it.
- **Other actions** (the vote for OneDrive, with a random number made for it): collected, optional,
  for analytics.
- Encrypted in transit: yes. Deletion can be asked for: yes, by email.
- **Not declared:** the ledger (it stays on the device; in Drive or on the user's own server it is end-to-end encrypted, which
  Google [doesn't count](https://support.google.com/googleplay/android-developer/answer/10787469)),
  and exchange rates and the update check, which send nothing about the user.

## The listing

Pictures: `store/google-play` (the icon, the feature graphic, six phone screenshots, on made-up
data). `python tools/store-graphics.py` draws the first two.

- **Name** (30 at most): `Saldo: Household Budget`
- **Short description** (80 at most): `Track income and expenses across all your bank accounts, in one ledger.`
- **Full description:**

> Saldo is an income and expense tracker for one household. You write down what comes in and what
> goes out, whichever bank it went through, and see where the money goes.
>
> • Your own categories, set against weeks, months or years
> • An emergency fund worked out from what an average month costs you
> • Investments and pensions: what you paid in against what they are worth
> • Debts: what you owe, what you repaid, and when it is paid off at this pace
> • Amounts in other currencies, turned into yours at the rate of that day
> • Import from CSV and Excel, and export of everything you entered
> • Light and dark themes, and amounts and dates written your way
>
> Your ledger stays on your device. Saldo has no account and no ads, and it doesn't connect to your
> bank. If you want a backup or a second device, it can keep encrypted files in your own Google
> Drive or on your own server, with a passphrase only you know.
>
> Saldo is free, and comes in twelve languages.
>
> The projections in Saldo are estimates from the numbers you enter, not financial advice.
