# AWS migration and cost controls

**Current authorization · ₹0 incremental setup spend.** No AWS resources, paid accounts, merchant onboarding, domains or email sends are required for specification or local development. Treat an unknown cost as a stop condition. No account eligibility or credit balance has been verified.

## Deployment decision

Build and validate locally using Angular, .NET 10 and SQL Server Developer for non-production development under its [license terms](https://www.microsoft.com/en-us/sql-server/sql-server-downloads). Use Razorpay Test Mode and a local email sink. Keep the current pilot intact.

For an AWS rehearsal, first verify account plan, region, permitted services, credit expiry and remaining credit in Billing. Prefer Mumbai subject to availability and approval. A temporary free-plan rehearsal is conditional on the entire configuration being covered. If it cannot be verified, stay local. Do not upgrade an account, join Organizations, provision paid resources or enable live payments to complete a rehearsal.

The [AWS Free account plan](https://docs.aws.amazon.com/awsaccountbilling/latest/aboutv2/free-tier-plans.html) ends at six months or credit exhaustion, whichever occurs first. Some account actions trigger paid-plan conversion. A time-limited sandbox cannot guarantee continuous production service at ₹0.

## Proposed production topology, pending cost approval

Browser and Razorpay → HTTPS load balancer → ASP.NET Core 10 application serving Angular and the API on Linux EC2 → private Amazon RDS for SQL Server. Restrict DB access to the application security group. Use IAM roles, encrypted configuration, durable shared identity keys, backups and limited log retention. Run the outbox and reconciliation worker in the application with SQL leases. Use in-app delivery first. Add SES only after approval.

Evaluate at least two application instances across availability zones and a supported Multi-AZ SQL Server configuration before promising high availability. Price redundancy separately. Validate outbound connectivity to Razorpay, public webhook reachability, TLS, restore time, database sizing and monitoring. Never expose SQL Server to the public internet.

| Change | Cost exposure to flag before setup |
| --- | --- |
| Compute and networking | [EC2](https://aws.amazon.com/ec2/pricing/on-demand/), EBS, [load balancer](https://aws.amazon.com/elasticloadbalancing/pricing/), public IPv4, [NAT](https://aws.amazon.com/vpc/pricing/), egress and cross-zone traffic can accrue even with few users. |
| Database | [RDS for SQL Server](https://aws.amazon.com/rds/sqlserver/pricing/) depends on edition, instance time, storage, backup retention and availability. Express does not eliminate hosting charges. |
| Operations | Estimate logs, metrics, alarms, snapshots, secret storage, DNS, domain registration, taxes and any support plan. Include retained resources after shutdown. |
| Email | [Amazon SES](https://aws.amazon.com/ses/pricing/) can bill for messages, data and extras. Verify sender, sandbox restrictions and recipient preferences before enabling. |
| Payments | [Razorpay pricing](https://razorpay.com/pricing/) and [merchant terms overview](https://razorpay.com/blog/?p=26027) describe standard domestic fees of 2% plus applicable GST. Verify subscription fees, possible onboarding charges, promotional expiry and actual merchant terms before activation. |

## Stop and notify procedure

1. Before applying infrastructure, produce a [calculator estimate](https://calculator.aws/) for idle, expected and peak monthly usage. Include region, quantities, one-time charges, INR conversion date, tax assumptions, gross charges before credits, credits applied, expiry and expected post-credit bill.
2. When any item is paid, uncertain, changing price or nearing credit expiry, pause and send the owner the item, reason, first charge date, monthly range, cheaper alternative and teardown plan. Record approval with a ceiling and expiry before changing the ₹0 limit.
3. For any approved rehearsal, configure available billing alerts, daily credit checks and explicit teardown deadlines before expiry. [AWS Budgets](https://docs.aws.amazon.com/cost-management/latest/userguide/budgets-managing-costs.html) can lag usage. Alerts cannot guarantee a hard spending cap. An estimate or alarm never authorizes overspend.
4. Inventory all resources by environment. Before ending a rehearsal, export and verify recovery data, stop test renewals and remove only authorized temporary resources. Check retained snapshots, storage, IPs, logs and final billed usage. Never auto-delete production financial records or interrupt paid service as a budget action.

**Acceptance** — With an unknown plan, exhausted credits, a nonzero estimate or newly enabled chargeable service, deployment stays blocked and an owner decision is required. No AWS monitoring or alerts are currently configured.
