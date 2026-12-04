# Seller SMS notification operations

The feature is inactive until approved Kavenegar templates and private settings are supplied. No production messages were used for verification.

## Configuration

Each section under SmsNotifications uses Enabled (default false) and Template (default empty):
- SellerRegisteredAdmin: token = store id; token20 = store name (outbox Token2 is mapped by the provider adapter).
- SellerReviewRequestedAdmin: token = store id; token20 = store name (outbox Token2 is mapped by the provider adapter).
- SubscriptionExpiringSeller: token = store id; token2 = remaining calendar days (0 means today); token3 = Gregorian end date yyyy-MM-dd.
- SubscriptionExpiredSeller: token = store id; token2 = elapsed calendar days (0 means today); token3 = Gregorian end date yyyy-MM-dd.

Admin templates use token20 (100 characters, up to eight spaces); the adapter normalizes whitespace and joins additional words with ZWNJ without changing the saved store name. Never substitute the authentication Register template. The shared provider uses the existing private kavenegar:recoveryApiKey setting.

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

## Provider setup and host runner — 2026-12-01
All four matching templates were submitted in Kavenegar and are pending provider review (IDs 1598827, 1598830, 1598831, 1598833). No real SMS has been sent for this setup. The owner selected Website / Other license, and authorized up to four trial messages to a privately supplied test mobile; do not store that number in Git.

Plesk command tasks were verified with harmless diagnostics: the content root exists at C:\Inetpub\vhosts\panjerehyab.com\httpdocs, .NET 8 runtimes are installed, and the OS/task timezone is Iran Standard Time. The task working directory defaults to C:\Windows\system32, so use the absolute wrapper path. No application DB or SMS call is made by these diagnostics.

Install scripts/run-seller-notifications.ps1 and a copy of scripts/seller-notifications.example.json named notifications.json in a private sibling directory (seller-sms-ops) outside httpdocs. The wrapper reads only the existing DB/key environment variables from deployed web.config into its child process; no credential is embedded in the task or script. Keep the master Enabled switch and all template switches false until provider approval.

Plesk command: C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe
Arguments: -NoProfile -NonInteractive -File "C:\Inetpub\vhosts\panjerehyab.com\seller-sms-ops\run-seller-notifications.ps1"
Schedule: Cron style, * * * * *. The application's Tehran 08:00 gate controls daily reminders; the every-minute pump also handles immediate admin events. Keep the task itself inactive until CheckOnly has succeeded. Run the wrapper with -CheckOnly to verify readiness without any DB access or SMS.

The private master switch permits a safe disabled task invocation with no DB changes. After enabling, the wrapper prevents overlapping local runs and writes last-run.json with UTC timestamps/exit code plus overwritten private stdout/stderr logs. Do not copy these logs into Git. An exit code of zero proves the run completed, not delivery to a handset. External provider approval, an explicit test send and a scheduled invocation are still required activation evidence.
