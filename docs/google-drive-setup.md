# Google Drive for Saldo: setting up the Google side

Saldo 0.5.0 backs up to the user's own Google Drive, encrypted on the device first
(docs/plans.md, "Cloud sync" and "Encryption"). For that, Google needs to know Saldo: a
**Google Cloud project** with an **OAuth consent screen** and two **OAuth clients**, one for
Windows and one for Android. Joshua makes these once, himself, with his own Google account. It
costs nothing. **A Claude session never does this, and never signs in to a real Google account.**

Until it is done, a build of Saldo says "Google Drive isn't set up in this build of Saldo", and
the whole flow can still be tried with the test folder (`SALDO_CLOUD_FOLDER`, see the end).

Google's console changes its menus now and then. The steps below are as of November 2026; if a
name differs, look for the same thing nearby.

---

## 1. The project

1. Go to <https://console.cloud.google.com/> and sign in with the Google account that should own
   Saldo's project (Joshua's own).
2. In the project picker at the top, choose **New project**.
3. **Project name:** `Saldo`. Leave the organisation as "No organisation". **Create**.
4. Make sure the new project is selected in the picker before every step below.

No billing account is needed: the Drive API is free at Saldo's scale.

## 2. Turn on the Drive API

1. Menu → **APIs & Services** → **Library**.
2. Search for **Google Drive API**, open it, and press **Enable**.

## 3. The consent screen (what users see when they sign in)

1. Menu → **APIs & Services** → **OAuth consent screen** (it opens the **Google Auth Platform**).
   Press **Get started** if asked.
2. **App information:**
   - **App name:** `Saldo`
   - **User support email:** Joshua's address
3. **Audience:** **External** (anyone with a Google account, not only an organisation).
4. **Contact information:** Joshua's address. Agree to the user data policy. **Create**.
5. **Data access** (in the menu on the left) → **Add or remove scopes**:
   - find **`.../auth/drive.file`**, described as "See, edit, create, and delete only the specific
     Google Drive files you use with this app", and tick it
   - **Update**, then **Save**
   - Google lists it under **non-sensitive scopes**. That is why there is no security review: Saldo
     sees only the files it made itself, never the rest of the Drive. Add no other scope.
6. **Branding** (optional for now): leave the **logo empty**. A logo makes Google check the brand
   first; step 7 fills in the rest of this page.
7. **Audience** → **Test users** → **Add users**: Joshua's own Gmail address and those of the
   friends who test 0.5.0. Only test users can sign in while the app is in Testing.

## 4. The Windows client ("Desktop app")

1. Google Auth Platform → **Clients** → **Create client**.
2. **Application type:** **Desktop app**. **Name:** `Saldo for Windows`. **Create**.
3. A window shows the **Client ID** (`….apps.googleusercontent.com`) and the **Client secret**
   (`GOCSPX-…`). Download the JSON or copy both. They go in Saldo in step 6. Keep the JSON
   in `Documents\Saldo keys`, **not in the repository folder**: git doesn't ignore it there.

Windows signs in through the browser: Saldo opens Google's page, the user picks an account and
allows Saldo its files, and Google sends the browser back to a port Saldo listens on at
`127.0.0.1` (the loopback redirect, with PKCE). A Desktop client allows that redirect by itself;
there is nothing to fill in for it.

The "secret" of a desktop client is **not a secret**: anyone can read it out of a program, and
Google says so for installed apps. The safety of the sign-in rests on PKCE and on the user
consenting on Google's own page. It is still kept out of git until Joshua decides how the public
repository carries it (step 6).

## 5. The Android client(s)

Android signs in from the phone's own Google accounts (Google Play services), not the browser.
Google recognises Saldo by its **package name** and the **SHA-1 fingerprint of the key the APK is
signed with**, so an Android client has nothing to copy into Saldo; it only has to exist. **One
client per signing key.**

The commands below are for **PowerShell** (Windows Terminal's default). Command Prompt's
`%USERPROFILE%` and a quoted program path without `&` don't work there.

1. Find the SHA-1 of the **release key**. If it isn't made yet, Joshua makes it himself
   (CLAUDE.md → Packaging): first the folder, then the key, which asks for a password (twice),
   a name and a country code, and "Is this correct?" (`yes`):

   ```powershell
   New-Item -ItemType Directory -Force "$env:USERPROFILE\Documents\Saldo keys"
   ```

   ```powershell
   & "C:\Program Files\Zulu\zulu-21\bin\keytool.exe" -genkeypair -v -storetype PKCS12 -keystore "$env:USERPROFILE\Documents\Saldo keys\saldo-release.keystore" -alias saldo -keyalg RSA -keysize 4096 -validity 36500
   ```

   Keep the password, and a copy of the file somewhere else. Then read its fingerprint:

   ```powershell
   & "C:\Program Files\Zulu\zulu-21\bin\keytool.exe" -list -v -keystore "$env:USERPROFILE\Documents\Saldo keys\saldo-release.keystore" -alias saldo
   ```

   It asks for the keystore's password, then prints a line **`SHA1: AB:CD:…`**.
2. Google Auth Platform → **Clients** → **Create client** → **Android**:
   - **Name:** `Saldo for Android (release key)`
   - **Package name:** `app.saldo`
   - **SHA-1 certificate fingerprint:** the `SHA1` line from step 1
   - **Create**
3. The same again for the **debug key**, which signs the APKs used on the emulator:

   ```powershell
   & "C:\Program Files\Zulu\zulu-21\bin\keytool.exe" -list -v -keystore "$env:LOCALAPPDATA\Xamarin\Mono for Android\debug.keystore" -alias androiddebugkey -storepass android -keypass android
   ```

   Name it `Saldo for Android (debug key)`. (The emulator Saldo is tried on, `SaldoTest`, has no
   Google Play services; signing in on Android needs a real phone, or an emulator image "with
   Google APIs".)

If `app.saldo` ever changes (a store may decide another id), the Android clients must be made
again with the new package name.

## 6. Where the ids go

The Windows client's id and secret are **built into Saldo**, never read from the repository:

1. Copy `src/GoogleOAuth.props.example` to **`src/GoogleOAuth.props`** (gitignored).
2. Fill in `SaldoGoogleClientId` and `SaldoGoogleClientSecret` from step 4.
3. Build. A Release build says **"Saldo: Google Drive is built in (client ….apps.googleusercontent.com)."**
   Without the file it says there is no Google Drive in that build.

On a build machine the same two values can come from the environment instead:
`SALDO_GOOGLE_CLIENT_ID` and `SALDO_GOOGLE_CLIENT_SECRET`.

The Android build uses the same file: it needs no id of its own, but Saldo offers Google Drive on
a phone only when the project exists, and the Windows client's id is how a build knows that.

**`GoogleOAuth.props` stays gitignored**, and the released installer and APK are built with it on
Joshua's PC. Joshua had chosen (2026-11-23) to commit the Desktop client at 1.0.0, as many open-source
desktop apps do, but GitHub's push protection refuses a push that holds a Google client (2026-12-23).
A build without the file works, without Google Drive.

The downloaded client JSONs live in `Documents\Saldo keys` beside the release key, never in the
repository folder.

## 7. From "Testing" to "In production"

**Done: Joshua published it on 2026-12-23, and Google says In production.** The pages (`website/`)
are at `https://saldo.joshuascomputerhulp.nl` (Cloudflare Pages project `saldo`,
`saldo-37h.pages.dev`), with the public email `saldo@joshuascomputerhulp.nl`. The domain was already
verified in Search Console, so no TXT record was needed. The logo is left out: with one, Google asks
for verification. **Not yet tried: a sign-in with an account that was never a test user.** The steps
below stay for changing the pages, or for doing it again.

While the app is in **Testing**, only the listed **test users** (at most 100) can sign in, and a
sign-in **lasts seven days**. **In production**, anyone with a Google account can sign in, and
the seven days no longer apply.

**What Google checks** (its pages read again on 2026-12-23):

- **No review of the Drive access.** `drive.file` is
  [non-sensitive](https://developers.google.com/workspace/drive/api/guides/api-specific-auth), and
  with only such scopes verification is
  ["not mandatory"](https://support.google.com/cloud/answer/9110914). The "unverified app" warning and
  its cap of 100 users are for
  [sensitive and restricted scopes](https://support.google.com/cloud/answer/15549945) only. Adding any
  other Drive scope would change this.
- **A home page and a privacy policy are required** before **Publish app** works, both on
  [a domain Joshua owns and has verified](https://support.google.com/cloud/answer/13807376). A free
  `github.io`, `pages.dev` or `workers.dev` address is not one:
  [others were refused](https://discuss.google.dev/t/google-oauth-domain-not-found-for-verified-github-pages-domain/404025)
  with "Domain not found". A subdomain of a domain Joshua already has is fine and costs nothing.
- **Brand verification is optional.** Without it Google's sign-in page shows the domain instead of
  the name "Saldo". It is free and usually takes minutes (part C).

### A. A session prepares the pages

1. *Done on 2026-12-23:* the email is in `website/privacy.html`. Check both pages against what the
   released Saldo does.
2. *Done on 2026-12-23:* `Website.Address` in `src/Saldo.Core/Website.cs`. Settings → Help
   shows **Privacy policy**, which Google asks for
   ("[prominently displayed in your app interface](https://support.google.com/cloud/answer/13806988)").

**Whenever Saldo starts to use the internet for something new**, or the Android backup changes,
the policy changes with it.

### B. Joshua puts the pages online (Cloudflare Pages, free)

Cloudflare already runs the bug-report relay, so there is no new account. Cloudflare now points
new sites to Workers, but a Worker only takes a custom domain
[whose DNS is at Cloudflare](https://developers.cloudflare.com/workers/configuration/routing/custom-domains/);
Pages takes [a subdomain with one DNS record](https://developers.cloudflare.com/pages/configuration/custom-domains/),
wherever the domain is. (GitHub Pages would need a public repository or a paid plan.)

1. In PowerShell, after a `git pull`:

   ```powershell
   cd D:\Programing\Projects\Saldo
   npx.cmd wrangler login
   npx.cmd wrangler pages project create saldo --production-branch main
   npx.cmd wrangler pages deploy website --project-name saldo --branch main
   ```

   The second command prints the site's address, `https://<something>.pages.dev`. Open it and look.
2. In the [Cloudflare dashboard](https://dash.cloudflare.com/): **Workers & Pages** → **saldo** →
   **Custom domains** → **Set up a custom domain** → type
   `saldo.joshuascomputerhulp.nl` → **Continue**. Do this before step 3, or the address gives an error.
3. Where the domain's DNS is managed, add a record: type **CNAME**, name `saldo`, value
   `<something>.pages.dev`. Leave every other record alone (they carry the website and email).
   While there, add part C's **TXT** record too, since Google can take a while to see it.
4. Wait until Cloudflare says **Active**, then open the address and its `/privacy`. If it stays
   stuck, look for **CAA** records on the domain: they can keep Cloudflare from making the
   certificate, and then need a line that allows it.

To change the pages later, run only the `pages deploy` line again.

### C. Joshua publishes the sign-in

Use the Google account that owns the Saldo project everywhere here.

1. **[Google Search Console](https://search.google.com/search-console)** → **Add property** →
   **Domain** → the main domain without the subdomain (`joshuascomputerhulp.nl`, not `saldo.joshuascomputerhulp.nl`). It
   gives a **TXT** record; add it at the same DNS as above, with the name empty or `@`, then press
   **Verify**. It can take
   [up to two or three days](https://support.google.com/webmasters/answer/9008080) to be seen; if it
   fails, try again later. Keep the record, or the verification is lost.
2. **[Branding](https://console.cloud.google.com/auth/branding)**, with the project **Saldo**
   selected at the top:
   - **Authorized domains:** add `joshuascomputerhulp.nl` first
   - **Application home page:** `https://saldo.joshuascomputerhulp.nl`
   - **Application privacy policy link:** `https://saldo.joshuascomputerhulp.nl/privacy`
   - **App name** `Saldo` and the support email stay; the logo stays empty for now
   - **Save**
3. **[Data access](https://console.cloud.google.com/auth/scopes)**: check that `drive.file` is the
   only Drive scope and that nothing is under sensitive or restricted.
4. **[Audience](https://console.cloud.google.com/auth/audience)** → **Publish app** → **Confirm**.
   It then says **In production**.
5. **Optional: Branding → Verify Branding**, then **Publish branding** within seven days once it is
   approved. The sign-in page then says "Saldo". If it finds something, step 4 still stands.

**After it:** no new build of Saldo is needed; the sign-in uses the same clients. Test users sign
in once more, since a sign-in made during Testing still ends after its seven days. Check it with a
Google account that was never a test user.

## 8. What a real sign-in still needs to be tried

**Windows: tried by Joshua on 2026-11-23, everything below worked**
([feedback-2026-11-23.md](feedback-2026-11-23.md)). Android is still to be tried.

No session has signed in to a real Google account; everything was tried against the test folder
and against fakes of Google's endpoints. Once steps 1–7 are done, Joshua tries:

- **Windows:** Settings → Data → Google Drive → **Sign in with Google**. The browser opens on
  Google's page; after allowing, it says "Saldo is signed in to Google Drive. You can close this
  tab". Back in Saldo the passphrase dialog appears. Then:
  - a visible **Saldo** folder in My Drive, with `Saldo passphrase check.saldo` and
    `Saldo backup <date> UTC.saldo`
  - **Back up now**, **Restore from the cloud…** (Saldo restarts on the restored data)
  - close and start Saldo again: still signed in, no browser
  - <https://myaccount.google.com/permissions>: Saldo listed with access to "only the files it
    made"; removing it there makes Settings ask to sign in again at the next backup
- **Android (a real phone with Google Play services, the APK signed with the release key):**
  **Sign in with Google** shows the phone's account picker and asks to allow Saldo its Drive
  files; then the same as on Windows. On a second device, sign in and type the passphrase: the
  backups made on the first are there to restore.
- **Sign out** in Settings, and check the Saldo folder and its files stay in Drive.

## Trying it without Google: the test folder

Set **`SALDO_CLOUD_FOLDER`** to a folder: Saldo then puts its "cloud" files in a `Saldo` folder
inside it, and every step (passphrase, backup, restore, a wrong passphrase, a second device) works
as with Drive. A folder that is not there stands for "no connection". Use it with
`SALDO_DATA_DIR`, as every test run does (tools/ui-testing.md).

On Android the folder is built in, since an app can't be given environment variables:

```
dotnet build src/Saldo.Android -c Release -p:SaldoTestCloudFolder=/storage/emulated/0/Android/data/app.saldo/files/TestCloud
```

That APK backs up to the app's own external folder, which `adb shell` can look into and remove
(no connection). Never hand such an APK out.
