# WorksheetPack

[Specification](specs/WorksheetPack.md) · [Scenarios](specs/acceptance.feature) · [Cost gates](specs/AWS.md) · [Builds](https://github.com/lingabalaji-tech/WorksheetPack/actions)

This development build includes a mixed maths builder, on-device practice, guest and account saves, Class 2–5 exercises, guest and adult access, server-authorized printable pages, an account inbox and an MFA-protected usage report. Razorpay Test and Live modes are supported. The local launchers disable real payments.

## Windows checkout

From the existing worksheet-pack folder, clone once into a separate directory to preserve the pilot.

```powershell
git clone --branch main --single-branch https://github.com/lingabalaji-tech/WorksheetPack.git production
Set-Location production
```

For later updates run `./tools/Sync-WorksheetPack.ps1 -Root ..` inside that checkout. The script checks origin, branch and folder state and fast-forwards only. Keep the original pilot, local owner key, SQLite data and drafts outside this repository.

## Run locally

Use a patched .NET 10 SDK, Node 24.15 or newer in the 24.x line, and a new SQL Server development database. Never point the setup script at the pilot or an existing production schema.

1. Run `dotnet restore tests/Integration --locked-mode`, `dotnet build src/Api --no-restore`, `dotnet run --project tests` and `dotnet test tests/Integration --no-restore`. It defaults to SQLite. Set WP_TEST_LOCALDB to 1 only for an isolated Windows test runner with SQL Server LocalDB. Each test creates a new database on that instance.
2. Supply ConnectionStrings__WorksheetPack via local environment or user secrets. Generate the fresh Identity and billing schema with `dotnet src/Api/bin/Debug/net10.0/Api.dll --schema`. Capture stdout to a UTF-8 SQL file outside the repository. Inspect it and apply it once to the new database, with QUOTED_IDENTIFIER ON, followed by database/001_plans.sql. For existing databases run database/002_browser_sessions.sql before upgrading the app. Use a separate application login limited to required reads and writes. Do not grant the running service DDL privileges.
3. Start the API with `dotnet run --project src/Api --environment Development --urls http://127.0.0.1:5080`. Without a connection string, only recipe review and liveness work. For shared environments use HTTPS, persist protected data-protection keys across restarts and use a trusted ingress.
4. In src/Web run `npm ci --ignore-scripts` and `npm start`. The Angular dev server proxies API traffic to port 5080. Run `npm run build` to produce dist/studio/browser.
5. Review a pack, open Workbooks & account and unlock the daily free copy. Reprinting the same recipe and seed costs no extra credit. Guest and signed-in balances are separate.

## Saved packs and local demo

Apply database/003_saved_packs.sql to existing databases before this upgrade. Fresh generated schemas already include SavedPacks. Sign-in selects an account-owned SQL library. Guests have a separate browser library. Signing in never automatically uploads guest saves. A save stores only the selected recipe and seed. Private headings, answers and the current builder draft remain on the device. Saving never uses a download. Free and Weekly allow one save. Active Plus allows ten. After downgrade existing saves remain readable and removable.

On the configured Windows workstation use tools/Start-LocalSqlApp.ps1 for port 5081 and tools/Start-LocalSqlApp.ps1 -Demo for port 5082. The demo requires Development, local_demo billing mode, a separate WorksheetPackDemo database and the limited wp_demo login on loopback. Its secrets use a separate Windows-protected credential file. No provider checkout or money is involved. Use only synthetic demo credentials.

Choose Upgrade, sign in or register in the demo, choose a plan and confirm. Weekly adds one credit. Plus grants ten for a month and keeps unused Weekly credits. Switching to Weekly ends demo Plus. Switching to Free clears demo credits. Existing unlocked documents remain available. Use node tests/demo.mjs with CHROME_BIN set to exercise the isolated demo with two browser profiles. This creates synthetic demo account and download data.

## Browser sessions

WorksheetPack uses ASP.NET Core Identity and an HttpOnly application cookie. BrowserSessions stores a per-login ID, owner, idle deadline and absolute deadline in SQL Server. No passwords, cookie contents or antiforgery tokens are stored in this table. Existing login cookies issued before this upgrade require a new sign-in. Guest access and browser-local worksheets remain separate.

The Angular service reads /api/v1/session on startup. Its interceptor sends the in-memory antiforgery token on API mutations. Login, MFA, recovery and logout refresh the session. A changed login invalidates earlier request tokens. Angular never automatically repeats a failed purchase or export. Tabs exchange change notifications and fetch their own session state.

Signed-in sessions expire after five idle minutes or eight hours total. Trusted activity can renew through POST /api/v1/session/renew after 30 seconds. Renewal updates an existing active row only. Logout deletes the row. Subsequent logins clear expired rows. For multiple instances share the SQL database and protected ASP.NET Core data-protection keys. The local app uses development HTTP on loopback. Use HTTPS in deployment.

For browser verification against an isolated local development database with the app on port 5081, set CHROME_BIN and run node tests/session.mjs with playwright-core installed. Each run registers one synthetic example.invalid user. The test checks two tabs, reload, idle behaviour, activity renewal and logout. The relational suite uses SQLite by default. Set WP_TEST_DOCKER_PASSWORD only in the test process to use the dedicated SQL Server container on 127.0.0.1 port 14339. Each test uses its own temporary database.

## Administrator access

Register an adult account, sign in and use Account security to enroll an authenticator. Store the recovery codes offline. An authorized operator must independently verify the account holder and exact account ID before running `dotnet run --project src/Api -- --grant-admin ACCOUNT_GUID` against the intended database. Never grant access based on an unverified email. Sign in again with MFA. The activity report includes checkout status, distinct buyers and exports by plan over a selected IST date range.

## Test checkout

Keep billing disabled unless the merchant test account and HTTPS endpoint are ready. Store BILLING_MODE=razorpay_test, RZP_KEY_ID, RZP_KEY_SECRET, RZP_WEBHOOK_SECRET and RZP_PLAN_ID in server-only configuration. Use an isolated test database. Map the provider plan to INR 4900 paise monthly at interval one. Register /api/v1/webhooks/razorpay in Test Mode for payment_link.paid, payment_link.cancelled, payment_link.expired, subscription.charged, subscription.cancelled and subscription.completed.

After a test payment, refresh status. Verify one entitlement and inbox event against provider delivery logs. Recheck cancellation, a second billing cycle and delayed or repeated deliveries. If an order remains creating after a timeout, reconcile its reference with the provider before further attempts. Never grant access from a redirect or edit credits to simulate a verified payment.

## Live Razorpay configuration

Live mode is opt-in. Keep development, demo, test and live keys, databases, hostnames and webhooks separate. Use a production HTTPS origin with an allowlisted host. Kestrel must see HTTPS. If using a proxy, terminate TLS again at Kestrel or configure forwarding only from trusted proxies. Suppress OAuth query strings in ingress logs.

1. Use a dedicated SQL Server database named `WorksheetPackLive` with the application schema and plan catalog. Set `ConnectionStrings__WorksheetPack` and run in Production.
2. Configure server secrets `BILLING_MODE=razorpay_live`, `RZP_ACCOUNT_ID` (acc_…), `RZP_KEY_ID` (rzp_live_…), `RZP_KEY_SECRET`, `RZP_WEBHOOK_SECRET` (distinct from the API secret) and `RZP_PLAN_ID` (live INR 4900 paise monthly, interval 1). Leave `RZP_LIVE_CHECKOUT=false` during setup.
3. In the live merchant dashboard configure the HTTPS webhook path and six events listed under Test checkout. The handler checks the signature on the original bytes, the merchant account, the order references, the captured amount and currency. Use different webhook secrets for each mode.
4. Verify provider test evidence, merchant activation, renewal terms, refund process and release approval before setting `RZP_LIVE_CHECKOUT=true` and restarting. Weekly is ₹19 once. Plus is ₹49 monthly for up to 12 charges. Refresh status after payment. A hosted link alone grants no credits.
5. To pause new orders set `RZP_LIVE_CHECKOUT=false` and restart. Keep the remaining settings for callbacks and cancellation. Existing links and recurring mandates remain valid. Reconcile timeouts, refunds, disputes and out-of-order events in the provider dashboard.

## Single-origin release rehearsal

Run from the checkout root after restoring the locked dependencies above. Use a fresh output folder for every release to avoid mixing assets from different builds.

```powershell
npm.cmd --prefix src/Web run build
dotnet publish src/Api -c Release --no-restore -o artifacts
New-Item -ItemType Directory -Force artifacts/wwwroot
Copy-Item src/Web/dist/studio/browser/* artifacts/wwwroot -Recurse
Set-Location artifacts
dotnet Api.dll --urls http://127.0.0.1:5081
```

Check /health/live for process availability. /health/ready returns 503 until the downloads table is readable and a published free plan is available. Verify billing separately. Export checks and unlocks share a limit of 60 requests per minute per client IP per process. Validate trusted proxy forwarding and shared network traffic before deployment.

The browser requests /api/v1/exports/{id}/teacher before each separate answer print. This requires a signed-in owner, an unlocked full pack and current Plus access, even when no credits remain. It does not spend another credit. Ordinary answer keys remain accessible, so a user can still select individual pages in the system print dialog.

## Release gaps

This is not a live release. Outstanding work includes real provider sandbox evidence, automatic reconciliation and refund handling, versioned schema upgrades, verified email and recovery operations, optional email delivery, full pilot generator parity and saved-pack migration, broader admin reports, physical print and accessibility validation, monitoring, restore drills and explicit cost and merchant approval. The older pilot references in the spec refer to the original local workspace.

## Google and Facebook sign-in

Use HTTPS for the main application and register the exact public origin with each provider. Configure the server through a secret store or environment variables. Never put credentials in Angular, SQL, the repository or browser storage.

| Provider | Server settings | Redirect path on your HTTPS origin |
| --- | --- | --- |
| Google | Authentication__Google__ClientId and Authentication__Google__ClientSecret | /signin-google |
| Facebook | Authentication__Facebook__AppId and Authentication__Facebook__AppSecret | /signin-facebook |

Create a Web application OAuth client with the exact redirect URI https://your-host/signin-google. For local development use https://localhost:7081/signin-google, a trusted localhost certificate and the published app. Run `./tools/Start-LocalSqlApp.ps1 -Https` with the Google settings in the process environment and visit https://localhost:7081/#signin. Google must return a verified email. Use a separate development OAuth client.

Restart after configuration. The local HTTP launchers leave these buttons disabled. The isolated demo always disables external providers. Before release test first sign-in, returning sign-in, denial, missing email and collision with a password account using separate test identities. A matching email alone cannot link accounts. Verify the final destination is Plans for Upgrade and My profile for normal sign-in.

See [Microsoft Google setup](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/social/google-logins?view=aspnetcore-10.0) and [Microsoft Facebook setup](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/social/facebook-logins?view=aspnetcore-10.0).
