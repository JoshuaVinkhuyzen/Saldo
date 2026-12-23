# Saldo's bug-report relay

**Report a bug → Send** (0.6.0) turns a report into a public GitHub issue on
`JoshuaVinkhuyzen/Saldo` without leaving Saldo, and without a GitHub account. This
Cloudflare Worker sits between the app and GitHub. It holds the GitHub token, so the token is never
inside the app, where anyone could take it out of the exe or the APK. (Joshua chose this on
2026-12-07, over a token in the app and over always opening GitHub in the browser.)

- **It stores no reports.** A report goes straight on to GitHub, where it's public anyway. It logs
  only GitHub's status code when something fails. So "Saldo never runs a server that holds
  anyone's data" still holds. The one thing it keeps is the votes below, which say nothing about anyone.
- **Free.** The Workers free plan allows 100,000 requests a day.
- **Guards.** It only takes `POST /report` and `POST /vote` with a `Saldo/…` User-Agent. The title must be 200
  characters or fewer, the body 60,000 or fewer, and the whole request 64 KB or less. It allows
  at most 3 of them a minute from one address. The token can only write issues on Saldo.
  The User-Agent check keeps out stray traffic but not a determined sender. If spam ever comes,
  revoke the token (Saldo then falls back to the browser) and tighten the limits.
- **Without a connection**, Saldo keeps the report on the device (the data folder's `Reports`,
  never synced or exported) and sends it the next time it starts online, or when the phone
  brings it back to the front. A report still unsent after 30 days is dropped.
- **Until the relay exists**, or if it refuses, the dialog offers "Open on GitHub" as before.

## Votes: "Ask for OneDrive"

Settings → Data offers **Ask for OneDrive** beside Google Drive and the user's own server (Joshua,
2026-12-22). It counts how many people want it, before anyone builds it.

- **See the count**: open <https://saldo-bug-reports.saldo-ledger-app.workers.dev/votes> in a browser.
  It answers `{"onedrive":12}`. Anyone with the address can see it; it is only a number.
- **One vote per Saldo.** Saldo makes a random number the first time and always sends that one; the
  relay keeps it with the day, and the same number never counts twice. Nothing else is kept. Someone who installs
  Saldo on two devices and asks on both counts as two: telling them apart would take an account.
- **Another feature** to vote on: add its name to `FEATURES` in `src/index.js`, and deploy.
- **After a change here**, `npx.cmd wrangler deploy` from this folder, before the Saldo version that needs it.

## Setting it up (Joshua, once)

1. **Turn on Issues** in the Saldo repository if they aren't on: Settings → General → Features → Issues.
2. **Make the GitHub token.** Go to GitHub → Settings → Developer settings → Personal access tokens →
   **Fine-grained tokens** → Generate new token:
   - Name: `Saldo bug-report relay`
   - Expiration: the longest you're comfortable with (a year). Put a reminder in your calendar.
     An expired token means Send fails and Saldo offers the browser instead; nothing is lost.
   - Repository access: **Only select repositories** → `Saldo`
   - Permissions → Repository permissions → **Issues: Read and write**. Leave everything else as
     it is; Metadata: Read-only is added by itself.

   Copy the token. You'll paste it in step 4 and nowhere else.
3. **Make a free Cloudflare account** at <https://dash.cloudflare.com/sign-up>. This needs
   Node.js (<https://nodejs.org>, LTS) on the PC for `npx`.
4. **Deploy**, in PowerShell from this folder, after a `git pull` (wrangler needs this folder's
   `wrangler.toml`; without it, it says it "could not detect a directory containing static
   files"). Use `npx.cmd`: PowerShell refuses `npx` itself ("running scripts is disabled").
   The first deploy asks for a workers.dev subdomain. It is public and can't easily change, so
   choose it with care. Joshua's is `saldo-ledger-app`.

   ```powershell
   cd D:\Programing\Projects\Saldo\relay\bug-reports
   npx.cmd wrangler login                     # opens the browser once to sign in to Cloudflare
   npx.cmd wrangler deploy                    # prints the address, https://saldo-bug-reports.<subdomain>.workers.dev
   npx.cmd wrangler secret put GITHUB_TOKEN   # paste the token from step 2 when asked
   ```

5. **Try it** (this files a real issue; close it afterwards):

   ```powershell
   Invoke-RestMethod -Method Post -Uri https://saldo-bug-reports.<subdomain>.workers.dev/report -UserAgent "Saldo/test" -ContentType "application/json" -Body '{"title":"Relay test","body":"Testing the relay."}'
   ```

   (Not `curl.exe -d '{…}'`: PowerShell mangles the quotes, and the relay answers `not-json`.)

   It answers `{"number":…,"url":"https://github.com/…"}`.
6. **Give the address to a Claude session.** It goes in `ReportRelay.Address`
   (`src/Saldo.Core/Feedback/BugReportSender.cs`), and from that build on Saldo shows Send. To try
   a build against it first, set `SALDO_REPORT_URL` to the address.

## Changing it later

- **Rate limit or labels:** edit `wrangler.toml`, then `npx.cmd wrangler deploy`.
- **A new token** (expired or revoked): `npx.cmd wrangler secret put GITHUB_TOKEN`. Saldo itself
  doesn't change.
- **The repository was called Saldo-releases** until 1.0.0 and was renamed. A token follows a
  renamed repository, so it needed no change; `REPOSITORY` did, and a deploy.
- **Moving the relay** to another address means a new Saldo version with the new `ReportRelay.Address`.
  Older versions keep sending to the old address, so keep it running until they're gone.
