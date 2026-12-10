# 0018 — WF-01 explicit seller store submission

Status: Implemented and verified with Edge browser fixtures, isolated LocalDB and the fake SMS queue. The full `SmsLoginChecks` HTTP/browser phase was not run.

## Dependency

The reviewed UX-02 commit `3ceecefb309e58a66fc287e11728236e6b12c0e1` was not merged into `develop` when this task started. This branch is based on that commit from `codex/feature/ux-02-seller-profile-requirements`.

## Current behavior before this change

- `UpdateSellerPersonalInfoFromSellerPanel`, link saves, work-sample saves, video edits and received-cheque edits called `SellerReviewTransition.ApplyAsync`, which set `WaitingForConfirmPersonalInformations`, created/reused a cycle and queued the admin review notification.
- Initial profile save redirected to `AddSellerPersonalLinks`, making an optional section the next screen.
- There was no dedicated submission endpoint or confirmed submission time. `MarketPersonalInfo.CreateDate` could not represent the submission event.

## User interface

- The owner profile page is a three-step wizard. All three titles and required/optional labels are visible; the current step is marked.
- Steps:
  1. اطلاعات و مدارک — next, final submit.
  2. لینک‌های ارتباطی — previous, next, final submit.
  3. نمونه‌کارها — previous, final submit.
- Previous/next only toggle the client-side sections. Text values and selected files remain in the DOM; the test covers preserved text and document selection.
- A fixed action bar remains available while scrolling. It is placed above the mobile navigation and page padding keeps the end of the form clear.
- Final submission opens the modal with the required title and text. Cancel closes it with no request. Confirm disables repeated clicks and posts the form.
- Missing required data returns the seller to step one with field-level errors. A service failure returns a clear error and the form remains retryable.
- Existing link/work-sample add/remove actions stay in their sections. Successful modal saves refresh only that section instead of reloading the page, preserving unsaved info-form input.

## Server behavior

- `UpdateSellerPersonalInfoFromSellerPanel` accepts `submitForReview`. Required profile validation remains in the controller; links and work samples are optional.
- Saving a `WaitingForCompleteInfoFromSeller` or `Rejected` profile without `submitForReview` persists fields/documents and does not change review state, create a cycle or queue a notification.
- `SellerReviewTransition.ApplyAsync` now no-ops for those two states unless explicitly forced. This prevents link, work-sample, video and cheque paths from auto-submitting a draft or correction.
- Explicit submission:
  - acquires an `UPDLOCK` on the market row inside a serializable transaction;
  - treats an already-waiting cycle as an idempotent success;
  - saves the latest profile fields/documents and transitions both profile and market to `WaitingForConfirmPersonalInformations` atomically;
  - starts a new cycle after rejection, stores `ReviewSubmittedAtUtc`, and enqueues the existing admin review notification.
- Two concurrent submissions in the same cycle produce one cycle, one submission time and one notification set. Repeated submission in the same cycle leaves the cycle/time unchanged.
- The owner check remains server-side. An employee cannot read the owner profile or submit it.
- After success, the server state is `WaitingForConfirmPersonalInformations`; the UX-01 dashboard/management summary shows the review message and the actual submission time after reload.
- The registration notification path is unchanged.
- Active-store re-review policy remains WF-04 scope; the existing Active edit transition was not redesigned.

## Review follow-up — new seller and submission scope

- `ListOfPersonalInfo` now opens the three-step wizard for an owner with no profile, using an empty draft model. The primary management/summary action routes there. All step titles, required document labels and the action bar are visible.
- The final submit button is shown only when the profile is absent or in `WaitingForCompleteInfoFromSeller`/`Rejected`. Pending, active and approved stores receive a neutral action-bar note instead.
- The controller validates all three documents on the first submission. The service creates the profile, saves the documents, transitions state, stores the cycle/time and queues the notification in one transaction. Links and work samples are not required. A failed submission rolls back the profile and files.
- Server-side submission scope:
  - pending state returns idempotent success with the existing cycle/time;
  - active and approved states return `SubmissionNotAllowed` and create no cycle, time or outbox row;
  - initial draft and rejected states are allowed.
- `ReviewSubmittedAtUtc` is written only when `force`/explicit submission starts a new cycle. Automatic cycles store `null`; a previous cycle's timestamp is never displayed for a new automatic cycle.
- Submission eligibility is derived from the owned `Market` row inside the transaction, before any profile row or file is written. This applies even when no profile exists. Active and approved stores are rejected with no profile, cycle, time or notification.
- GET button visibility and the re-rendered form after an error both use the market-derived seller state, so they agree with the service.
- For existing profiles in states where explicit submission is blocked but normal editing is still allowed, the information step shows a visible «ذخیرهٔ تغییرات» action. It submits with `submitForReview=false` and does not open the final-submission modal. Active-store re-review policy remains WF-04.
- Edge covers a no-profile owner entering the wizard, three steps, required document labels, cancel from the confirmation modal on every step, and the normal save action for an active/approved store. LocalDB covers the real initial submission, active/approved rejection with and without a profile, automatic-cycle null timestamp and repeated submission.

## Early-review regression check — 2026-12-07

- The reviewed reference is `ff86164291fe1e79a887085678f3188235d69c89`.
- No remote release branch or PR ref contained that commit. `master` (`04bc9fc...`) and `develop` (`4966a02...`) do not contain spec 0018 or the transition guard, so a merged/squash release candidate SHA could not be confirmed.
- On the reference branch, focused LocalDB tests with the real fake SMS queue were run for `WaitingForCompleteInfoFromSeller` and `Rejected`:
  - normal draft save;
  - link save;
  - modal work-sample save;
  - the shared video/cheque transition (`UpdateSellerStateAfterEditPersonalInfo`).
  - All left state, `ReviewCycleId`, `ReviewSubmittedAtUtc` and `SellerReviewRequestedAdmin` outbox rows unchanged.
- Edge request tracking confirmed that step navigation and confirmation cancel issue no POST to `UpdateSellerPersonlInfo`.
- The reported early-entry behavior did not reproduce on the reviewed reference. No product logic was changed speculatively; explicit submission, idempotency, concurrent submission and rejection-resubmission tests still pass.
- The focused branch `codex/fix/wf-01-early-review` starts from `ff86164` and contains only regression tests/spec evidence. On that branch: solution build 7.39s; SellerDashboardChecks build 12.95s and Edge 65.60s; SmsLoginChecks build 9.26s and `db-only` 47.28s; `git diff --check` passed.
- If the actual release candidate later proves different, rerun these tests on that exact SHA before release.

## Data and migration

- Added nullable `Market.ReviewSubmittedAtUtc` (`datetime2`) and migration `20261206125912_AddSellerReviewSubmittedAt`.
- The migration was applied only to disposable LocalDB test databases. The generated idempotent SQL is in ignored `artifacts/wf-01-review-submitted-at.sql`.
- No migration was applied to a shared or operational database.

## Acceptance evidence

- `dotnet build Window.sln --no-restore -m:2`: exit `0`, 0 errors (final incremental build 22.66s wall time).
- `SellerDashboardChecks` build 52.57s; Edge run 155.98s, exit `0`.
  - Three steps and action buttons at desktop/360px; sticky bar above mobile navigation; text and selected file preserved across steps.
  - Final modal opens from all steps, cancel creates no request, confirm submits.
  - Invalid required data returns step one with a field error.
  - Missing optional sections do not block opening the wizard or submission.
  - Saving without replacement preserves the existing document preview.
  - Employee profile access remains forbidden.
- `SmsLoginChecks` build 22.66s; `db-only` LocalDB run 171.10s, exit `0`.
  - Draft save and optional link/work-sample saves create no cycle/outbox rows.
  - First submission with no existing profile creates the profile without links/work samples, stores fields/documents, state, cycle/time and queues the admin review.
  - Active and approved stores return `SubmissionNotAllowed` with no cycle, time or outbox row, including when no profile exists.
  - Explicit submission stores state, cycle and submission time; automatic cycles store no explicit time; repeated submission is idempotent.
  - Two concurrent submissions produce one cycle and one notification set.
  - Resubmission after rejection creates a new cycle.
  - Employee submission does not succeed.
  - The migration upgrade suite still passes.
- `git diff --check`: exit `0`.

## Open items

- Full `SmsLoginChecks` HTTP/browser phase was not run; the DB-only mode was used.
- Spec numbering collision from concurrent work remains: `0019-seller-status-next-step` and `0015-brand-types-and-role-removal` coexist. Resolve numbering before merge.
- Active-store re-review policy remains for WF-04.

## Existing profile save confirmation
Where ordinary save is available, expose it on every wizard step. Cancel sends no POST. Confirm uses the existing profile form and ordinary-save intent. Links and samples retain their own actions. Verify all three steps and the confirmed POST with SellerDashboardChecks.
