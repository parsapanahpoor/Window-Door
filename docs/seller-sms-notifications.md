# Seller SMS notification operations

The feature is inactive until approved Kavenegar templates and private settings are supplied. No production messages were used for verification.

## Configuration

Each section under SmsNotifications uses Enabled (default false) and Template (default empty):
- SellerRegisteredAdmin: token = store id; token20 = store name (outbox Token2 is mapped by the provider adapter).
- SellerReviewRequestedAdmin: token = store id; token20 = store name (outbox Token2 is mapped by the provider adapter).
- SubscriptionExpiringSeller: token = store id; token2 = remaining calendar days (0 means today); token3 = Solar Hijri end date yyyy/MM/dd.
- SubscriptionExpiredSeller: token = store id; token2 = elapsed calendar days (0 means today); token3 = Solar Hijri end date yyyy/MM/dd.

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

## Production activation completed — 2026-12-04
- PR #31 merged into develop; release PR #32 merged into master. Installed exact master 4049af2a8e2aa73e5bec12f2c474ff6df1bbb388 after passing CI and a clean Release build (0 errors, 1085 baseline warnings). All ten installed assembly/symbol SHA256 hashes match the manifest. Prior binaries and web.config are backed up under the private seller-sms-ops directory; no migration or secret was committed.
- The four Kavenegar templates returned Approved from the production server. The owner-authorized four synthetic trial messages all reached provider delivery status 10. Only the privately designated trial mobile was used; no test account/store or production subscription was altered.
- Enabled all four template configurations for web enqueue and independent runner. IIS WorkerEnabled stays false because Plesk task 156 provides the independent minute pump. Task uses Cron style * * * * *, Iran Standard Time, a private PowerShell wrapper and process-only inherited IIS DB/key settings; no key appears in task arguments.
- Preflight passed under the host's unchanged RemoteSigned policy. Manual runner completed exit 0. Automatic runs were observed at 2026-12-04T19:31:03Z and 19:32:03Z, both exit 0. The independent job and Tehran wall-time interpretation are verified on the host. Daily reminders are gated by application logic until 08:00 Tehran; the next actual morning delivery is not claimed to have been observed in this evening session.
- Hosted outbox contains 33 final Disabled historical admin rows (15 registration, 18 review; created Nov 30–Dec 2). They were retained and not replayed. No pending/sending/failed rows were observed at completion. Existing real business events after activation use the enabled templates; no synthetic business event was inserted into the hosted DB.
- HTTPS root/Login/register/serviceworker returned 200, anonymous Seller redirected to Login, and web.config/appsettings remained publicly 404. Scheduled runtime status and provider delivery were checked separately. Operational task is active; private last-run.json/stdout/stderr remain outside httpdocs and Git.
