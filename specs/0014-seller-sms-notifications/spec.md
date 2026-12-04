# 0014 — Seller SMS notifications

Status: Implemented; local acceptance verification and deployment configuration tracked below.

## Goal

Send four independent VerifyLookup template messages:

1. New seller registered → admins.
2. Seller submitted information for review → admins.
3. Subscription expiry approaching → seller.
4. Subscription expired / renewal window → seller.

Templates are owner-provided and disabled until configured. No fallback to free text or simple SMS.

## Confirmed starting points (verify again before coding)

- Outbound template messages use `ISMSService.SendLookupSMS(receptor, token, token2, token3, template)`.
- `SMSService` calls Kavenegar `verify/lookup.json`; the existing OTP flows use the `Register` template.
- Store creation flows through `MarketService.AddMarket` / `AddMarketEntities`.
- SMS registration, password registration and post-session-loss resume are separate paths.
- Current coverage end is `MarketChargeInfo.EndDate`; renewal history exists.
- `WaitingForConfirmPersonalInformations` is set from store profile, introduction video and received-cheque settings (and any further paths found during implementation).
- `GetLoginPanelRoleAsync` prefers Seller over Admin for multi-role accounts and must not be used to choose admin recipients.

## Architecture: transactional outbox + two dispatch paths

### Outbox table (migration required)

`SmsNotificationOutbox`

| Column | Notes |
| --- | --- |
| Id | bigint identity |
| EventKey | nvarchar(200), unique with normalized RecipientMobile |
| Kind | enum: SellerRegistered, SellerReviewRequested, SubscriptionExpiring, SubscriptionExpired |
| RecipientUserId | FK Users, nullable? no — resolved recipients only |
| TemplateKey | configuration key, e.g. `SellerRegisteredAdmin` |
| Token1/Token2/Token3 | nvarchar, template contract values |
| Status | Pending, Sending, Sent, Failed, Skipped, Disabled |
| Attempts | int |
| NextAttemptAtUtc | datetimeoffset |
| LeaseOwner / LeaseUntilUtc | dispatcher claim |
| ProviderMessageId / ProviderStatus | acceptance record |
| LastError | sanitized, no phone/API key |
| CreatedAtUtc / SentAtUtc | datetimeoffset |

- Unique index `(EventKey, RecipientMobile)` makes enqueue idempotent per recipient.
- Rows are written in the **same transaction** as the business change (store creation / review transition). Recipients are resolved at enqueue time, but status is re-checked before sending.
- External send happens only after commit, so a provider failure can never fail registration or profile save.

### Event keys

- `SellerRegistered:{marketId}` — exactly once per store, never for historical stores (only enqueued on the creation transaction after this release flag exists).
- `SellerReviewRequested:{marketId}:{reviewCycleId}` — a new `reviewCycleId` (GUID or monotonic value) is stored on the market when it enters `WaitingForConfirmPersonalInformations`; repeated edits inside one review cycle reuse it, admin decision + resubmission creates a new one.
- `SubscriptionExpiring:{marketId}:{tehranDate}` and `SubscriptionExpired:{marketId}:{tehranDate}` — at most one reminder per store per Tehran date.

### Dispatch

- Immediate dispatcher: short-delay queued/background pump (or a hosted worker) drains `Pending` rows for registration/review events.
- Daily dispatcher: 08:00 Asia/Tehran run evaluates reminder eligibility, enqueues rows, then drains them.
- Both use the same claim: `UPDATE ... SET LeaseOwner=@owner, LeaseUntilUtc=@now+2min WHERE Status=Pending AND NextAttemptAtUtc<=@now` with `READPAST`/row locks; expired leases are reclaimable.
- Retry with bounded exponential backoff (e.g. 1m, 5m, 15m, 1h, max 5 attempts). Permanent configuration errors (missing template/feature disabled) → `Disabled`, no endless retry.
- A provider timeout after acceptance is ambiguous; the row is retried with the documented duplicate risk. No exactly-once claim for external delivery.
- One recipient failing does not affect other rows.

### Scheduler on Plesk

- Hosted `BackgroundService` alone is not reliable (App Pool recycle).
- Preferred: standalone runner project (console) that calls the same Application dispatcher and reminder logic; Plesk Scheduled Task invokes it every minute; daily eligibility starts at 08:00 Tehran and the task is idempotent.
- Alternative: an authenticated, rate-limited management endpoint guarded by a secret header from private configuration (never in the URL).
- Catch-up: on startup or the next run, if today's 08:00 passed and today's run has not completed, run it once for the current Tehran date; never replay older missed days.
- Deployment steps and Plesk prerequisites are a release-stage action, documented but not performed here.

## Reminder eligibility (Asia/Tehran)

Use `TimeZoneInfo.FindSystemTimeZoneById` with `Asia/Tehran` and fall back to `Iran Standard Time` on Windows. Inject `TimeProvider`; never use server local time or DayOfYear/365.

| Condition (Tehran date) | Message |
| --- | --- |
| 2 days before effective end | Expiring, 2 days |
| 1 day before | Expiring, 1 day |
| End day, end still in the future | Expiring, today |
| End day, end passed | Expired, today |
| Day 1, 2, 3 after end | Expired/renewal, N days |
| 3+ days before, day 4+ after | not eligible |

- Effective end = the end of the latest started coverage, extended through adjacent/overlapping future periods. Future periods separated by a gap do not extend current coverage. Old `CurrentAccountCharge` records must not trigger reminders.
- Evaluate expired (inactive) stores until the reminder window closes; exclude deleted stores, owners who are deleted/banned/invalid, and stores without a valid subscription record.
- Re-read coverage and owner status immediately before send; skip if renewed or no longer eligible.
- Reminders never change market/charge state.

## Recipients

Admins = users with an active `Admin` role **or** `IsAdmin`, including multi-role admin/seller accounts, not deleted, not banned, confirmed mobile, valid normalized mobile; deduplicate by normalized mobile. Re-check at send time. No eligible admin → event rows are marked `Skipped` and logged; registration/persistence succeed.

## Templates (disabled until the owner supplies names)

| Key | Purpose | Tokens (proposal) |
| --- | --- | --- |
| `SellerRegisteredAdmin` | new store | token = store id, token2 = store name (if the provider token policy allows multi-word text; otherwise use id + owner mobile masked) |
| `SellerReviewRequestedAdmin` | review request | token = store id, token2 = store name |
| `SubscriptionExpiringSeller` | expiring | token = store id, token2 = days remaining, token3 = end date |
| `SubscriptionExpiredSeller` | expired | token = store id, token2 = days past, token3 = end date |

- Owner must confirm the exact template names, token count and whether multi-word store names are accepted. Until then every feature is disabled by configuration and rows are `Disabled`.
- Never use the `Register` template. Never fall back to `SendSimpleSMS`.
- Configuration is private (existing configuration mechanism), no phone numbers or keys in Git.

## Acceptance criteria

- AC-1: Registration notification fires exactly once per store for SMS registration, password registration and resumed registration, in both orderings of store creation and mobile confirmation; refresh/retry/re-login produce no duplicates; historical stores produce none.
- AC-2: A successful transition to `WaitingForConfirmPersonalInformations` from every real path enqueues one admin notification per review cycle, after commit; failed/validation/no-change operations do not; a new cycle after admin decision notifies again.
- AC-3: Reminder runs only at 08:00 Tehran and for the exact eligibility window; edge dates (year boundary, leap year, midnight, pre/post 08:00, missing and missed days) behave as specified; renewal before/during dispatch suppresses the message.
- AC-4: Outbox rows are idempotent by event key; concurrent dispatchers do not duplicate; partial recipient failure is isolated; provider/configuration failure never breaks the business transaction.
- AC-5: No message is sent while its template/feature is unset; missing template does not fail registration or profile save.
- AC-6: Logs are structured with event ids and contain no full phone/API key/template secrets.

## Test plan

- Unit: event keys, review-cycle identity, Tehran conversion, reminder window table, effective-end selection, recipient filtering/dedup.
- Isolated LocalDB + fake SMS: registration (three flows), review paths, retry, rollback, duplicate suppression, concurrent dispatch with two contexts, lease expiry/restart, missed-day catch-up, renewal race, partial recipient failure, disabled templates, provider timeout.
- All assertions must fail the process; console messages with exit 0 are not acceptable.
- Migration script generated for review; not applied to shared databases.

## Open questions for the owner

1. Exact Kavenegar template names and their token contracts, and whether store names may be sent as tokens.
2. Plesk Scheduled Task availability and the preferred invocation (standalone runner vs authenticated endpoint).
3. Confirm `MarketChargeInfo.EndDate` kind (local vs UTC) and the authoritative "effective current coverage" rule.
4. Approval for the added market review-cycle column/outbox table.

## Verification

Outbox infrastructure implemented in this change; event hooks and reminders are the next stage.

- Added `SmsNotificationOutbox` + enums, EF configuration with unique `(RecipientMobile, EventKey)` and
  a `(Status, NextAttemptAtUtc)` index, and migration `20261125132913_AddSmsNotificationOutbox`
  (applied only to the isolated LocalDB).
- `ISmsNotificationQueue.EnqueueAsync` joins the caller's unit of work, normalizes the mobile, checks
  both the database and the change tracker for duplicates, and writes a `Disabled` row when the kind is
  disabled or its template is empty. No commit or send occurs inside enqueue.
- `DispatchAsync` claims with an atomic conditional update and lease, recovers expired leases, skips
  rows delivered before, re-checks settings, retries with bounded backoff, records a per-row result and
  clears claims. Each row is saved independently. Delivery exactly-once is not claimed.
- Dispatch hardening: each row is claimed immediately before its own send with all eligibility
  conditions re-checked in the conditional update; results are written only when the worker still owns
  the claim and the row is `Sending`, and the affected-row count is checked. Dispatch runs on a
  dedicated DbContext from a new scope, so unsaved caller rows are untouched. Hooks verify the target
  `EventKey`; each test cleans its own row.
- Long send: the existing SMS client bounds a provider call with its 15-second HTTP timeout, which is
  shorter than the 2-minute lease, so a second worker cannot claim a row during a normal send. A held
  provider call keeps its lease; a concurrent dispatcher returns zero. If a process stalls beyond the
  lease, another worker may take over; the old worker's late result is discarded because the conditional
  update no longer matches its claim token. `ISMSService` has no cancellation token, so cancelling the
  awaited call does not cancel the external request; a timeout remains ambiguous and the row may be
  retried (at-least-once).
- Tests pass: caller unsaved-change isolation, claim-time eligibility change, deleted row, lease lost
  before send, late result while the provider call is held (new claim/state/result/retry time preserved),
  a long send blocking a second worker, and a claim changed in `BeforeSend` that suppresses the provider
  call entirely. The suite exits 0.
- The dispatcher re-reads `IsDelete`, `Status = Sending`, `ClaimToken` and a live lease immediately
  before the provider call. This narrows the race window; it cannot remove the gap between the check and
  the external request, so at-least-once remains the documented delivery contract.
- Seller registration notification implemented: a one-time `Market.SellerRegistrationNotifiedAtUtc`
  flag, `SellerRegistrationNotifier` (store + confirmed owner, Admin role or `IsAdmin`, valid/confirmed
  recipients, normalized-mobile dedupe, excluded duplicates filtered), `RecipientUserId` on the outbox
  and a dispatch-time recipient re-check that marks banned/removed/changed-mobile rows `Skipped`. Hooks
  run inside the store-creation, password-registration and mobile-confirmation units of work; no SMS is
  sent during registration. Migration `20261129123509_AddSellerRegistrationNotificationState` applied
  only to the isolated LocalDB.
- Registration tests pass: event creation, no event before confirmation, one-time generation,
  multi-role admin inclusion, admin filtering, dispatch of the eligible recipients (two sends, banned
  recipient `Skipped`) and final-state verification through a fresh DbContext. The fake SMS now has an
  independent `SellerRegisteredAdmin-Test` template contract (numeric store id plus store name) while
  the `Register` OTP validation is unchanged; final states are read with a fresh context rather than a
  stale tracked one. Not yet implemented: transactional atomicity of `ActiveUserMobile`, a historical-store
  baseline, and the remaining role/rollback/concurrency tests.
- Review-request hooks, the review-cycle column, subscription reminders, the runner/scheduler and
  template activation remain later stages.
- Not implemented yet: registration/review event hooks, subscription reminder eligibility and the
  standalone runner/scheduler. Template names remain empty and disabled by default; no real SMS was
  sent.

## Registration completion � 2026-11-29
- Baseline migration `20261129235233_BaselineSellerRegistrationNotifications` marks pre-existing stores
  with `SellerRegistrationNotifiedAtUtc` so later login/confirmation cannot generate historical events;
  the marker is explicitly not evidence of delivery.
- `ActiveUserMobile` wraps confirmation, the one-time flag and outbox rows in one transaction; the
  notifier claims the flag with a conditional update so concurrent writers produce one event. A
  rollback test proves confirmation and outbox rows disappear together. `VerifyAsync` and store
  creation already run inside transactions.
- Tests pass: baseline store generates nothing, two independent writers produce one event and one row
  per normalized mobile, no eligible admin records the event without rows and without regenerating,
  and rollback leaves the mobile unconfirmed with no outbox row.

## Admin role eligibility and real activation rollback — 2026-11-29
- Recipient selection and the dispatch re-check now require both `UserRole` and `Role` to be
  non-deleted, or `IsAdmin`. Tests create a user with a deleted Admin role and a user with a deleted
  Admin assignment; neither receives the registration message.
- `ActiveUserMobile` is exercised through the real service with a `SaveChangesInterceptor` that throws
  when an outbox row is added. The failure leaves the mobile unconfirmed, the one-time marker null and
  no outbox row; the retry succeeds and produces one row per recipient without duplicates.

## Dispatch role-removal test — 2026-11-29
- A registration message is queued for an eligible admin, then the Admin `UserRole` is deleted before
  dispatch. The row becomes `Skipped` and no provider call is made. A second recipient with
  `IsAdmin = true` and a deleted Admin role still receives exactly one message, confirming that `IsAdmin`
  eligibility is independent of role state.
- Not implemented: the review-request (`SellerReviewRequestedAdmin`) event, review-cycle column, its
  hooks in the seller information paths and the corresponding tests.

## Review-request first slice — 2026-11-30
- Added `Market.ReviewCycleId` and migration `20261130003506_AddSellerReviewCycle`. The migration
  assigns a baseline cycle to every existing store so historical waiting stores do not notify on the
  first edit; a new cycle starts after an admin decision or when the store was not already waiting.
- Extracted `AdminRecipients` and added `SellerReviewNotifier` (key
  `SellerReviewRequested:{marketId}:{cycle:N}`, one row per eligible admin/mobile, disabled template by
  default). The registration notifier now uses the shared recipient logic.
- `UpdateSellerPersonalInfoFromSellerPanel` detects an actual change, sets the waiting state and a new
  cycle only on first entry, and commits profile, state, cycle and outbox rows in one transaction. A
  no-change submission returns success without an event. Video/cheque paths are not changed yet.
- Tests pass: first cycle creates one row per admin, a repeated call in the same cycle creates no
  duplicate, and a new cycle creates a new set of rows. Not yet tested: the real controller update path
  (first/second edit, admin decision, no-change), injected outbox failure during this update, disabled
  template dispatch, and the video/cheque paths.

## Real profile-update path tests — 2026-11-30
- The tests now call `UpdateSellerPersonalInfoFromSellerPanel` with a real active store and persisted
  market/personal-info rows. They verify with a fresh DbContext: the changed field is stored, both states
  move to review, a cycle is created, one outbox row exists per eligible admin, and no SMS is sent during
  the request. A second edit in the same cycle stores the change without changing the cycle or row count.
- A location fixture is inserted because the isolated `EnsureCreated` database has no states.
- The final suite run ended non-zero in the Edge registration UI check with Playwright
  `TimeoutException: 30000ms exceeded` immediately after `GET /login/password`. The same timeout was seen
  in an earlier run; it is repeatable and not yet root-caused. The DB/outbox and registration checks
  before it passed.

## DB-only verification mode — 2026-11-30
- `tests/SmsLoginChecks` prints `MODE: full` by default and `MODE: db-only` when the second argument is
  `db-only`; the latter skips HTTP and browser checks and still fails with a non-zero exit code on any
  assertion. `dotnet run --project tests/SmsLoginChecks -c Release -- "(localdb)\MSSQLLocalDB" db-only`
  passed the DB/outbox/registration checks. This mode is not a substitute for the full suite.
- Still not implemented in tests: the real admin-decision cycle restart, normalized no-change submission,
  injected outbox failure through `UpdateSellerPersonalInfoFromSellerPanel`, disabled-template review
  dispatch, and the historical-waiting-store migration scenario. The first/second real-edit tests from
  900cf0a remain.

## Real-path no-change and rollback tests — 2026-11-30
- No-change: after the second real edit, the exact saved values are submitted again through
  `UpdateSellerPersonalInfoFromSellerPanel`. A fresh DbContext shows the profile, both review states,
  `ReviewCycleId` and the outbox count unchanged.
- Injected failure: a `SaveChangesInterceptor` throws while an outbox row is inserted during the real
  edit. A fresh context shows the profile value, both states, the cycle and outbox rolled back; removing
  the interceptor and repeating the call succeeds, sets the waiting state/cycle and creates one row per
  recipient. The file-replacement rollback scenario remains open.
- Runner: `db-only` prints only DB/outbox/registration success; the final HTTP/browser success line is
  printed only in full mode. An unknown mode prints a clear error and exits non-zero (exit 2).

## Admin decision and new cycle — 2026-11-30
- Uses the real `ChangeMarketStateFromAdminPanel` for both approval and rejection, then a real seller
  edit. Tests pass: the post-approval edit is stored back in review with a new `ReviewCycleId`, the
  previous cycle's rows are preserved and the new cycle has one row per eligible recipient; the
  post-rejection edit creates another new cycle. A second edit in the new cycle is not asserted here.
- Disabled-template review flow through the real edit remains unimplemented in tests.

## Disabled review template through the real edit — 2026-11-30
- The fake provider now has an independent `SellerReviewRequestedAdmin-Test` contract (numeric store
  id plus store name); `SellerRegisteredAdmin-Test` and the OTP `Register` contract are unchanged.
- With `Enabled=false`, a real profile edit saves, both states move to review, a cycle is created and
  that cycle's rows are `Disabled`; no SMS is sent during the save. Dispatching with the enabled
  configuration leaves those rows `Disabled` (the dispatch call may process other pending cycles).
- After the real admin approval and a new edit with the enabled template, the new cycle's rows are
  `Pending` and are the only ones dispatched; the old disabled rows stay unsent and the admin receives
  exactly one additional message. A further edit in the new cycle reuses it without extra rows.
- `Enabled=true` with an empty template also creates final unsent rows. The earlier global
  `DispatchAsync == 0` assertion was wrong because the dispatcher also processes other pending cycles;
  the corrected assertion checks the disabled cycle's rows directly.

## Seller image storage testability and failure cleanup — 2026-11-30
- `FilePaths.SellerInfoPathServer` and `SellerInfoPathThumbServer` honor `WINDOW_SELLER_INFO_PATH` and
  `WINDOW_SELLER_INFO_THUMB_PATH`, falling back to the existing production paths. This lets a test use
  an isolated temporary directory without touching project or customer images.
- `UpdateSellerPersonalInfoFromSellerPanel` now catches any exception after writing images, rolls back
  the transaction, removes only the files created by that attempt, returns `Faild` for known I/O/DB/image
  errors, and rethrows unexpected errors after cleanup so the original cause is not hidden.
- The full file scenario (old files untouched, new files and thumbnails removed, DB references unchanged
  after an injected outbox failure, then a successful retry pointing at the new file) is **not yet
  covered by a test**.

## File rollback test attempt — 2026-11-30
- The file scenario was attempted with an isolated temporary image/thumbnail directory, a valid 1x1
  PNG, a previous image recorded in the profile, and the outbox `SaveChangesInterceptor`.
- It failed at the first assertion: `UpdateSellerPersonalInfoFromSellerPanel` returned without throwing
  the injected outbox exception (the test reported "The injected outbox failure must be surfaced for
  the file scenario"). The likely cause is an earlier return on the image path (validation or image
  processing) before the outbox save, but it was not diagnosed.
- The test-side changes were reverted to keep the suite green; the environment override and
  failure-cleanup code from 6f12f96 remain. The file rollback/retry scenario is still open.

## Real image rollback and retry — 2026-11-30
- The test uses an isolated temporary image/thumbnail directory (environment paths set before FilePaths
  is first used; previous values restored and the folder removed in finally) and a conventional 320x240
  PNG generated at runtime.
- A baseline call with the interceptor off proves the image passes the real upload path. The failure
  call uses a `FailOutboxSaveInterceptor` with an `Executed` flag: the interceptor provably ran, the
  unexpected exception is surfaced (or `Faild` if the contract changes to handle it), and the fresh
  database shows the previous image name, unchanged values/states, no cycle and no outbox row.
- The previous image/thumbnail remain readable, and no new image/thumbnail survives. Removing the
  interceptor and retrying succeeds: the database points at the new image, both files exist, the old
  image is removed only after commit, and one review row per recipient exists.

## Exact image failure contract — 2026-11-30
- The image test now requires the injected `InvalidOperationException` to be rethrown (the current
  contract for unexpected errors) while keeping the `Executed` proof, rollback and retry assertions.
  A separate known-error/Faild scenario is not asserted.
- The real pre-notification-schema migration test (historical active and waiting stores, applying the
  registration/review migrations, baseline markers, no historical outbox, confirmation/login/page-view
  silence, historical-cycle edit, admin decision plus fresh cycle, and a new post-upgrade store) is not
  implemented yet.

## Real migration upgrade test — 2026-11-30
- Start point: `20261123040330_AddInquiryItemRequestKey`, the last migration before
  `20261125132913_AddSmsNotificationOutbox` (verified from the migration folder, not guessed).
- A disposable LocalDB database is created and migrated to that version with `IMigrator` (not
  EnsureCreated). Two owners, two stores (active and waiting for review) and their profile rows are
  inserted through SQL matching the old schema; `IsBan`, `BanForTicket` and `WalletBalance` are required
  columns at that version.
- The remaining migrations are applied through EF. Assertions pass: both stores and names survive, the
  registration marker and review-cycle baseline are set, no historical outbox row exists, and the four
  expected migration ids are recorded. The dedicated database is deleted in `finally`.
- Post-upgrade behaviour (login/confirmation/page-view silence, historical-cycle edit, admin decision,
  new store) is not yet covered.

## Post-upgrade historical re-confirmation — 2026-11-30
- After the real migration upgrade, calling `ActiveUserMobile` again for the historical active store
  (with its stored activation code) creates no `SellerRegisteredAdmin` outbox row; the baseline marker
  suppresses it.
- Still open: historical waiting-store page view/no-change and edit-in-baseline-cycle silence, admin
  decision plus a new cycle on the upgraded database, and a brand-new store after upgrade through the
  real registration/confirmation paths.

## Post-upgrade historical waiting store — 2026-11-30
- On the real upgraded database, a minimal country/state/city set and an `IsAdmin` recipient are added.
  The historical waiting store's no-change save and a real edit inside the baseline cycle both keep the
  baseline `ReviewCycleId` and create no outbox rows (documented historical-cycle policy).
- The real `ChangeMarketStateFromAdminPanel` approval moves the store out of review; a following real
  edit starts a new cycle, returns both states to review and creates exactly one row for the one
  eligible admin, under the new cycle key.
- Not yet covered: a brand-new store registered and confirmed after the upgrade.

## New store after upgrade — 2026-11-30
- On the migrated disposable database with the existing eligible admin, `RegisterUserAsync` creates an
  unconfirmed seller account, market and ownership link without a registration notification.
  `ActiveUserMobile` confirms the number, records the one-time marker and creates exactly one pending
  `SellerRegistered:{marketId}` row for the admin without sending it in the request. Repeating the
  confirmation creates no second row, and historical stores gain none.

## Shared review transition for video and cheque edits — 2026-11-30
- `SellerPersonalInfoController` (video paths) and `SellerChequeInfoController` already call
  `SellerService.UpdateSellerStateAfterEditPersonalInfo`. That shared method now runs in a transaction,
  starts a new `ReviewCycleId` only when the store was not already waiting, sets both review states and
  enqueues `SellerReviewRequestedAdmin` through the shared notifier; an open cycle is reused without a
  second message, and no SMS is sent inside the request.
- Not yet covered by tests for this shared method: first/second edit, admin restart, disabled template,
  injected outbox failure and retry, and cross-section cycle reuse with the profile path.

## Completion follow-up — 2026-11-30
- Cheque writes and video edits own serializable transactions covering their data, shared SellerReviewTransition, cycle and outbox. Controllers no longer save first and transition afterward. Unchanged writes do not reopen review. Links and work samples use the same transition in their transaction.
- Video image replacement retains the previous image until commit and removes only the newly created image on rollback. Existing video attachments are retained to avoid deleting a file referenced elsewhere. Video image paths can be overridden in isolated tests.
- SubscriptionReminderService evaluates Tehran calendar days at/after 08:00, ignores obsolete current-charge flags, extends contiguous renewals, and deduplicates per store/date across recipient changes. Dispatch rechecks owner, coverage, date, type and end date before sending.
- WorkerEnabled defaults false. The web-host command --notifications-once=true provides a separately scheduled one-pass runner; the optional hosted pump runs once per minute while IIS is alive. External scheduler installation and the historical Tehran wall-time convention must be checked before live enablement. See docs/seller-sms-notifications.md.
- Added real cheque/video save and rollback tests, cross-section cycle reuse, video image rollback/retry, daily idempotency, renewal recheck, expiry/day/year/leap boundaries, pre-08:00 exclusion and standalone runner checks on disposable SQL with disabled live templates.
- Full SQL/HTTP/Edge checks passed on this Windows system. The previously reported browser timeout has not reproduced here; navigation/capture progress is now printed for future diagnosis. No timeout increase or browser-test removal was used.
- The pending outbox migrations and model explicitly target dbo. Real upgrade checks passed with this deployment correction. The generated SQL is available under ignored artifacts/migrations/seller-sms-notifications.sql for release review.

## Kavenegar activation token contract — 2026-12-01
- AC: configured admin notification templates carry the store name as token20, never token2; ordinary authentication and subscription token2/token3 contracts remain unchanged.
- Kavenegar permits at most 100 characters and eight spaces in token20. Normalize whitespace, preserve up to nine words with spaces, join additional words with Persian ZWNJ, and cap the display-only value at 100 characters. Persisted store names are not changed.
- Design: keep ISMSService and outbox schema stable; map the configured admin-template names at the HTTP adapter boundary. An unconfigured template or Register must not opt in.
- Evidence: offline HTTP transport asserts the encoded form, both admin templates, whitespace/long-name limits and unchanged Register/subscription requests. No production SMS is needed for this regression.
- Created templates in the owner's Chrome account: SellerRegisteredAdmin (1598827), SellerReviewRequestedAdmin (1598830), SubscriptionExpiringSeller (1598831), SubscriptionExpiredSeller (1598833). All four were submitted and pending provider review. Website source with Other license was used per owner instruction. Runtime activation waits for approval and independent host runner verification.

## Production activation completed — 2026-12-04
- PR #31 merged into develop; release PR #32 merged into master. Installed exact master 4049af2a8e2aa73e5bec12f2c474ff6df1bbb388 after passing CI and a clean Release build (0 errors, 1085 baseline warnings). All ten installed assembly/symbol SHA256 hashes match the manifest. Prior binaries and web.config are backed up under the private seller-sms-ops directory; no migration or secret was committed.
- The four Kavenegar templates returned Approved from the production server. The owner-authorized four synthetic trial messages all reached provider delivery status 10. Only the privately designated trial mobile was used; no test account/store or production subscription was altered.
- Enabled all four template configurations for web enqueue and independent runner. IIS WorkerEnabled stays false because Plesk task 156 provides the independent minute pump. Task uses Cron style * * * * *, Iran Standard Time, a private PowerShell wrapper and process-only inherited IIS DB/key settings; no key appears in task arguments.
- Preflight passed under the host's unchanged RemoteSigned policy. Manual runner completed exit 0. Automatic runs were observed at 2026-12-04T19:31:03Z and 19:32:03Z, both exit 0. The independent job and Tehran wall-time interpretation are verified on the host. Daily reminders are gated by application logic until 08:00 Tehran; the next actual morning delivery is not claimed to have been observed in this evening session.
- Hosted outbox contains 33 final Disabled historical admin rows (15 registration, 18 review; created Nov 30–Dec 2). They were retained and not replayed. No pending/sending/failed rows were observed at completion. Existing real business events after activation use the enabled templates; no synthetic business event was inserted into the hosted DB.
- HTTPS root/Login/register/serviceworker returned 200, anonymous Seller redirected to Login, and web.config/appsettings remained publicly 404. Scheduled runtime status and provider delivery were checked separately. Operational task is active; private last-run.json/stdout/stderr remain outside httpdocs and Git.
