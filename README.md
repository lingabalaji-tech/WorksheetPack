# WorksheetPack

[Product spec](specs/WorksheetPack.md) · [Scenarios](specs/acceptance.feature) · [AWS cost gates](specs/AWS.md) · [Design preview](specs/Subject-Studio.html)

The first implementation supports a mixed maths draft for Classes 2–5, local draft recovery, server-side recipe validation, a free-copy allocation preview and SQL-backed plan display. Checkout is disabled. There is no authentication, document delivery, paid ledger, admin console or notification service yet. Never deploy this preview for real purchases.

## Local development

Use .NET 10 SDK and Node 24. Run commands from the repository root unless specified.

1. Run `dotnet run --project tests` to check the recipe rules.
2. Optionally apply `database/001_plans.sql` in a new local SQL Server development database. Set `ConnectionStrings__WorksheetPack` through local environment configuration using a read-only application login. Keep credentials outside Git. Without it the plans route returns 503 and the recipe API still works.
3. Start the API with `dotnet run --project src/Api --urls http://127.0.0.1:5080`.
4. From `src/Web`, run `npm install` then `npm start`. Open the loopback URL printed by Angular. The dev server proxies API calls to 5080. Use `npm run build` for a production bundle.
5. Review the initial 56-question pack, change counts, refresh, and check the one-day breakdown. For a single-origin local build, copy the contents of `src/Web/dist/studio/browser` into `src/Api/wwwroot` before starting the API.

The pilot and legacy review references in the product spec refer to the original workspace. Those files and any pilot records are excluded from this repository. No AWS resources are required.
