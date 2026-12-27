# WorksheetPack · Product and engineering specification

**Revision 1 · 27 December 2026 · India · INR · Proposed for implementation**

An adult should be able to build a printable week of practice in two minutes, pay for a workbook or subscription, and see exactly what was unlocked. An administrator should be able to reconcile purchases against usage without seeing a child's work.

[Interactive builder concept](Subject-Studio.html) · [Acceptance scenarios](acceptance.feature) · [AWS and cost gates](AWS.md)

## 1. Scope and decisions

The [pilot](../pilot/README.md), [generator](../pilot/public/math.js), [configuration rules](../pilot/config.js) and [pricing experiment](../Sumkit-Pricing-Spec.md) define regression behaviour. This revision replaces the earlier hosting and implementation choices for the new application. Keep the pilot and hosted Sumkit available until cutover. Never import simulated balances into paid accounts.

Select **A · Subject studio** from the [design review](../WorksheetPack-UX.html#studio). The expandable panels below extend that design. The review's non-maths samples illustrate future subjects. Release Maths first. Enable another subject only with reviewed exercises, grading, print tests and class coverage. Pack library and Week planner stay outside the first release.

| Capability | Free | Weekly Workbook | Monthly Plus |
| --- | --- | --- | --- |
| Price | ₹0 | ₹19 once | ₹49 per billing month |
| New exports | 1 standard day per IST date | 1 full pack per purchase, unused credit retained | 10 full packs per confirmed cycle, no rollover |
| Days × questions | 1 × up to 10 | 1, 3, 5 or 7 × up to 20 | Same as Weekly |
| Answers | Optional | Optional | Optional and separate teacher booklet |
| Heading | Standard | Custom | Custom |
| Local saved packs | 1 | 1 | 10 while active |

Every plan includes practice, preview and the daily free allowance. Weekly describes the workbook length. It never renews. Only Plus renews. Use the pilot's 12-cycle limit in Test Mode. Before live checkout, configure and disclose the approved mandate length, renewal date, amount, taxes if applicable and cancellation policy.

## 2. Builder and account journeys

**UX01 · Expandable Subject studio.** Keep the illustrated subject cards, purple controls and Your pack summary from A. Choose class, then expand Maths. Each topic has its own independently expandable section with a count badge, sample question and relevant controls. Multiple sections can stay open. Collapsing a section preserves its settings and count. Zero removes it from the recipe. Opening a section never adds questions. Show active topics even when closed. Restore the last draft after login, checkout, refresh or navigation.

**UX02 · Layout.** Use a sticky summary on desktop with editable counts, a 20-question meter, total, days, difficulty, answer options, Save and Preview. On phones show a compact bottom summary opening the same controls. Keep actions reachable at 320 px and 200% zoom. Use native disclosure buttons with expanded state, visible focus, keyboard steppers, accessible labels, live totals and focus restoration. Provide inline validation and recovery without clearing inputs.

**GEN01 · Content.** Classes 2–5 support mental maths, arithmetic including operations and tables, fractions, rupees, time and maths stories including mini stories. Classes 1 and 6 support arithmetic. Preserve Easy, Medium and Hard, appropriate topic limits and focus choices. Require 1–20 questions per day. Every selected day uses the same recipe with fresh deterministic questions. Persist generator version, seed and normalized settings. Shuffle changes only the seed. Page navigation never changes questions. Grade locally with feedback and retry.

**EXP01 · Export.** Offer a standard first day capped at ten by round-robin across active topics. Explain reductions before consent. Preserve the paid draft. For full export name the allowance, using Plus before Weekly. Require explicit Weekly consent if Plus runs out. Offer student-only, appended keys or an active-Plus teacher copy. Print A4 worksheets before keys. Explain that opening print counts even if cancelled. Allow repeat exports without a second debit for the same account, export class and pack. Recheck teacher access each time. Existing local saves remain readable after downgrade.

**EXP02 · Delivery.** Validate the recipe and prepare a renderable document before committing a debit. Store a durable entitlement so retries after response loss can regenerate the identical version. Require that entitlement at the premium download endpoint. Generate standard pages on the server from seed and recipe, add private headings locally. Keep preview and grading in the browser. Share versioned golden fixtures between TypeScript and C# to verify identical questions, layout order and keys. Browser previews remain copyable.

**ACC01 · Sign-in.** Guests can practise and use free export via a random HttpOnly, Secure, SameSite cookie with a 90-day lifetime. Store a digest. Keep guest history separate. Use ASP.NET Core Identity for adult accounts, verified email for email delivery, recovery codes and MFA for administrators. Preserve anonymous practice if account services fail. Require sign-in before payment. Provide Plans, purchase history, active period, remaining credits, next renewal, cancel renewal, support and notification preferences. Clearly distinguish pending, failed, cancelled and confirmed purchases.

## 3. Checkout and subscriptions

| ID | Required behaviour |
| --- | --- |
| PAY01 | Use Razorpay hosted checkout. Resolve a server-owned plan version from the plan code. Store INR in integer paise. Never receive card details or UPI credentials. Keep demo, test and live in separate databases, keys and callback configurations. Fail closed when configuration is missing or mismatched. |
| PAY02 | Reserve one open checkout per adult and plan. Reuse the same pending URL. Weekly uses a ₹19 non-partial Payment Link with internal reference. Plus verifies the provider plan is ₹49 INR monthly, interval one, quantity one. Open an allowlisted HTTPS provider link and keep the draft. On ambiguous timeout reconcile the original reference before retry. |
| PAY03 | Verify the signature on the exact raw webhook bytes with the environment's webhook secret. Bind the stored order, provider object, payment ID, captured state, amount, currency, paid reference or subscription plan and period. Persist valid events durably before acknowledging. A redirect, client callback or mandate authorisation cannot grant credits. |
| PAY04 | On payment_link.paid grant one Weekly credit. On subscription.charged replace Plus allowance with ten for the provider period. Duplicate payments and periods are idempotent. Older events cannot restore an old balance. On subscription.cancelled or subscription.completed stop renewal and preserve paid access through the confirmed end. Reconcile conflicting events against provider state. |
| PAY05 | Schedule cancellation at cycle end. Show requested until provider confirmation. Failed renewal grants nothing and does not shorten existing access. Expired links can be replaced after verification. Surface mismatches, overdue pending orders, failed deliveries and disputes for admin reconciliation. |
| PAY06 | On verified full refund revoke unspent benefits from that payment. Retain consumed history and flag consumed or partial refunds and disputes for review under the published policy. Never silently debit another purchase. Record settlement, fees and refunds separately. |

Use [Payment Links](https://razorpay.com/docs/api/payments/payment-links/create-standard/), [subscription creation](https://razorpay.com/docs/api/payments/subscriptions/create-subscription/), [cycle-end cancellation](https://razorpay.com/docs/api/payments/subscriptions/cancel-subscription/) and [webhook validation](https://razorpay.com/docs/webhooks/validate-test/). Run real Test Mode cases before considering live approval.

## 4. Administration and notifications

**ADM01 · Dashboard.** Server-enforce administrator access. Default to the last 30 IST dates. Filter by date, plan, status and QA exclusion. Label each environment and isolate its reports. Show distinct visitors, exporting users, checkout starters, paid users, active Plus accounts at period end, renewals, scheduled cancellations, lapses, failures, refunds and unmatched events. Separate guest IDs from accounts. Count one person per distinct account in the overall funnel, even across plans.

**ADM02 · Drill-down.** Show pseudonymous account, plan version, status, cycle dates, grants, consumed and remaining credits, unique free and full exports, repeat downloads and last activity. Show conversion as distinct confirmed buyers divided by distinct starters in the selected checkout cohort. Show no data for zero denominator. Count repeat users on at least two IST dates. Report captured, refunded and settled INR separately. Only live settled recurring receipts count as recurring receipts. Provide paged results, audited CSV export with formula escaping and safe provider reconciliation retries. No manual payment confirmation.

**ADM03 · Plans.** Admins inspect current and historic pricing, quotas and subscriber counts. New price versions require provider mapping, effective date, review and an audit trail. Retiring an offer blocks new purchases and preserves existing purchases and mandates. No automatic price changes for existing subscriptions.

**NTF01 · Delivery.** Enable an in-app inbox by default. Email is optional, initially disabled globally, and requires a verified adult address and preference. Trigger on activation, renewal, payment failure, cancellation scheduled, expiry, refund or plan change. Include plan, effective date in IST, allowance change, next billing date if known and a link to Plans. Example — “Monthly Plus renewed. You have 10 workbooks available until 27 January. Manage renewal in Plans.”

**NTF02 · Reliability.** Commit a notification outbox row with the state change. Deduplicate by account, business transition, period or payment and channel. Track unread and read status per recipient. Retry transient delivery failures with backoff, surface exhausted retries and suppress bounced recipients. Recheck preference before sending. Delivery failure never reverses access. Separate mandatory provider receipts from optional notifications.

## 5. Implementation contract

Use a supported stable [Angular](https://angular.dev/reference/releases) release with strict TypeScript, standalone components and reactive forms. Pin the chosen version and lockfile at scaffold. Use ASP.NET Core on .NET 10, EF Core 10 and SQL Server. Serve the Angular build and API from one origin. Start with one application and a durable SQL-backed background worker for reconciliation and notifications.

| API under /api/v1 | Contract |
| --- | --- |
| GET /me, GET /plans | Session, capabilities, balances, cycle timestamps and published offers |
| POST /exports/check, POST /exports, GET /exports/{id}/document | Quote without debit, authorize atomically, retrieve owned document |
| POST /checkouts, GET /checkouts/{id}, GET /payments | Idempotency key and plan code, owner-only status and history |
| POST /subscriptions/{id}/cancel | Idempotent cycle-end request |
| POST /webhooks/razorpay | Bounded raw payload, signature authentication, no browser session |
| GET /notifications, PATCH /notifications/{id}, PUT /preferences | Paged inbox, read state and channel opt-in |
| GET /admin/metrics, /admin/usage, /admin/plans, /admin/reconciliation | Filtered, paged, audited reads |
| POST /admin/plans, POST /admin/reconciliation/{id}/retry | Version proposal or verified re-fetch, role and audit required |

Use UTC datetimeoffset timestamps, ISO 8601 API dates and IST reporting boundaries. Return safe Problem Details with correlation ID. Use 400 for invalid input, 401 for sign-in, 403 for forbidden, 404 for inaccessible records, 402 for exhausted allowance, 409 for stale quote, 429 for throttling and 503 for unavailable provider configuration.

**SQL01 · Integrity.** Use migrations and foreign keys. Persist Accounts, GuestSessions, PlanVersions, Checkouts, Payments, Subscriptions, BillingPeriods, Grants, Exports, UsageEvents, WebhookInbox, NotificationOutbox, Notifications, Preferences and AdminAudit. Enforce unique provider event and payment IDs, subscription plus period end, grant source, account plus idempotency key, and account plus export class plus fingerprint. Use filtered unique indexes for open orders, free IST date per principal and grant plus slot. In a short serializable transaction check repeat entitlement, lock eligible allowance, reserve a slot and insert export. Retry deadlocks safely. Never hold database locks over provider calls.

Fingerprint canonical active skill settings, grade, difficulty, count, days, seed and generator version. Exclude heading, keys, filename, format and preview page. Use a separate free fingerprint from the normalized day-one recipe. Keep the original version available for repeats.

**SEC01 · Privacy and operations.** Derive ownership and roles from trusted sessions. Apply same-origin checks and antiforgery tokens to browser mutations. Rate limit login, checkout and exports. Encrypt transport, backups and persisted secrets. Exclude answers, child identifiers, headings, scores, credentials, hosted URLs and raw provider bodies from telemetry. Log state transitions, correlation IDs and delivery outcomes. Alert on payment mismatches, queue backlog and failed backups. Approve retention, recovery targets, support, privacy, deletion and refund policies before live use.

## 6. Delivery order and release evidence

1. Freeze pilot fixtures and run [acceptance scenarios](acceptance.feature) against the Angular builder. Verify keyboard and mobile usability, printed A4 output and local save compatibility. Offer local JSON transfer when the origin changes. Validate imports and never import entitlements.
2. Add .NET identity, SQL Server migrations, quota races, document recovery and role isolation. Run integration tests against SQL Server with a controlled clock.
3. Implement Razorpay Test Mode, admin reconciliation and the inbox. Retain redacted evidence for an actual test payment, second billing cycle and cancellation. Mocks only cover automated regression.
4. Apply [cost gates](AWS.md), restore a backup, rehearse rollback and verify the public callback before cutover. Enable live purchases only after explicit approval, merchant activation and policy review. Roll back by disabling new checkout, retaining callback ingestion and restoring the prior compatible build. Preserve all financial records.

This document specifies future behaviour. The current pilot remains a loopback simulator.
