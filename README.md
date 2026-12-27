# WorksheetPack

[Specification](specs/WorksheetPack.md) · [Scenarios](specs/acceptance.feature) · [Cost gates](specs/AWS.md) · [Builds](https://github.com/lingabalaji-tech/WorksheetPack/actions)

This development build includes a mixed maths builder, on-device practice and saved packs, Class 2–5 exercises, guest and adult access, server-authorized printable pages, an account inbox and an MFA-protected usage report. Billing accepts Razorpay Test Mode only. No live payments or AWS resources are configured.

## Windows checkout

From the existing worksheet-pack folder, clone once into a separate directory to preserve the pilot.

```powershell
git clone --branch main --single-branch https://github.com/lingabalaji-tech/WorksheetPack.git production
Set-Location production
```

For later updates run `./tools/Sync-WorksheetPack.ps1 -Root ..` inside that checkout. The script checks origin, branch and folder state and fast-forwards only. Keep the original pilot, local owner key, SQLite data and drafts outside this repository.

## Run locally

Use a patched .NET 10 SDK, Node 24, and a new SQL Server development database. Never point the setup script at the pilot or an existing production schema.

1. Run `dotnet build src/Api` and `dotnet run --project tests`. For the relational suite, create an empty solution once with `dotnet new sln -n WorksheetPack --format sln`, then run `dotnet test tests/Integration`. It defaults to SQLite. Set WP_TEST_LOCALDB to 1 only for an isolated Windows test runner with SQL Server LocalDB. Each test creates a new database on that instance.
2. Supply ConnectionStrings__WorksheetPack via local environment or user secrets. Generate the fresh Identity and billing schema with `dotnet src/Api/bin/Debug/net10.0/Api.dll --schema`. Capture stdout to a UTF-8 SQL file outside the repository. Inspect it and apply it once to the new database, along with database/001_plans.sql. Use a separate application login limited to required reads and writes. Do not grant the running service DDL privileges.
3. Start the API with `dotnet run --project src/Api --environment Development --urls http://127.0.0.1:5080`. Without a connection string, only recipe review and liveness work. For shared environments use HTTPS, persist protected data-protection keys across restarts and use a trusted ingress.
4. In src/Web run `npm install` and `npm start`. The Angular dev server proxies API traffic to port 5080. Run `npm run build` to produce dist/studio/browser. For single-origin hosting copy that directory's contents into src/Api/wwwroot before publishing.
5. Review a pack, open Workbooks & account and unlock the daily free copy. Reprinting the same recipe and seed costs no extra credit. Guest and signed-in balances are separate.

## Administrator access

Register an adult account, sign in and use Account security to enroll an authenticator. Store the recovery codes offline. An authorized operator must independently verify the account holder and exact account ID before running `dotnet run --project src/Api -- --grant-admin ACCOUNT_GUID` against the intended database. Never grant access based on an unverified email. Sign in again with MFA. The activity report includes checkout status, distinct buyers and exports by plan over a selected IST date range.

## Test checkout

Keep billing disabled unless the merchant test account and HTTPS endpoint are ready. Store BILLING_MODE=razorpay_test, RZP_KEY_ID, RZP_KEY_SECRET, RZP_WEBHOOK_SECRET and RZP_PLAN_ID in server-only configuration. Use an isolated test database. Map the provider plan to INR 4900 paise monthly at interval one. Register /api/v1/webhooks/razorpay in Test Mode for payment_link.paid, payment_link.cancelled, payment_link.expired, subscription.charged, subscription.cancelled and subscription.completed.

After a test payment, refresh status. Verify one entitlement and inbox event against provider delivery logs. Recheck cancellation, a second billing cycle and delayed or repeated deliveries. If an order remains creating after a timeout, reconcile its reference with the provider before further attempts. Never grant access from a redirect or edit credits to simulate a verified payment.

## Release gaps

This is not a live release. Outstanding work includes real provider sandbox evidence, automatic reconciliation and refund handling, versioned schema upgrades, verified email and recovery operations, optional email delivery, full pilot generator parity and saved-pack migration, server-side teacher booklet enforcement, broader admin reports, browser and print validation, dependency locks, monitoring, restore drills and explicit cost and merchant approval. The older pilot references in the spec refer to the original local workspace.
