# Seller SMS notification operations

The feature is inactive until approved Kavenegar templates and private settings are supplied. No production messages were used for verification.

## Configuration

Each section under SmsNotifications uses Enabled (default false) and Template (default empty):
- SellerRegisteredAdmin: token = store id; token2 = store name.
- SellerReviewRequestedAdmin: token = store id; token2 = store name.
- SubscriptionExpiringSeller: token = store id; token2 = remaining calendar days (0 means today); token3 = Gregorian end date yyyy-MM-dd.
- SubscriptionExpiredSeller: token = store id; token2 = elapsed calendar days (0 means today); token3 = Gregorian end date yyyy-MM-dd.

Confirm whether the approved templates accept spaces in token2 before enabling the admin templates. Never substitute the authentication Register template. The shared provider uses the existing private kavenegar:recoveryApiKey setting.

SmsNotifications:WorkerEnabled defaults to false. Set it true for a one-minute in-process pump while IIS is running. Enabled messages use the durable outbox, per-row leases, conditional result writes and bounded retry. Disabled rows remain final and do not become historical sends after enabling a template.

## Scheduled runner

From the deployed application's content directory, with the same private connection/key settings as the web process:

    dotnet Window.Web.dll --notifications-once=true

This runs one catch-up/reminder pass and up to 100 ready outbox sends, then exits. An exception produces a nonzero process exit. The command creates no public management endpoint and does not apply migrations.

Use a provider-approved Plesk command task every minute (or an equivalent independent runner). The reminder pass does nothing before 08:00 Tehran and only evaluates the current Tehran date. Repeated executions are idempotent per store/date. Immediate messages are drained by each invocation; keep the task running throughout the day. A missed invocation is recovered by the next invocation that day. Older missed dates are not replayed.

IIS environment variables from web.config are not automatically inherited by scheduled tasks. Configure the task's private environment using hosting-supported secret storage or a restricted wrapper outside httpdocs. Do not place credentials in the task URL, Git, or chat. Confirm .NET execution permission, task working directory, process identity and access to the same database before installation. Shared-host task capabilities and actual timing remain deployment prerequisites.

## Subscription dates

Existing charge creation stores DateTime.Now and chains renewals from the previous EndDate. Persisted unspecified dates are interpreted as Tehran wall time; explicit UTC values are converted. Confirm the host's historical date convention before enabling subscription templates. No historical timestamps are rewritten.

Coverage starts from periods that have already begun and extends through adjacent/overlapping future periods. A future renewal separated by a gap does not suppress expiry of the current period. CurrentAccountCharge flags do not select an obsolete expiry.

Messages apply on dates 2/1 days before expiry, expiry day, and days 1/2/3 after expiry. On expiry day the actual end time selects the expiring/expired template. Inactive expired stores are included. Before sending, owner eligibility and current coverage are rechecked. Renewed or previous-date reminders are skipped. Reminders never alter subscriptions or store states.

## Release checks

Review existing notification migrations and generate an idempotent SQL script. Back up privately and obtain authorization before shared-database changes. Keep templates and worker disabled until configuration is confirmed. Verify the task initially with disabled templates; enabling live notifications is a separate operational step.

Acceptance by Kavenegar is recorded as Sent and does not prove handset delivery. A provider timeout can follow acceptance, so retry may duplicate external delivery. Lease/result fencing prevents an old worker from overwriting a newer worker's state, but cannot guarantee exactly-once delivery across a crash or network partition.
