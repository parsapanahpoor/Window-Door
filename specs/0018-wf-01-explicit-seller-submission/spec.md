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

## Data and migration

- Added nullable `Market.ReviewSubmittedAtUtc` (`datetime2`) and migration `20261206125912_AddSellerReviewSubmittedAt`.
- The migration was applied only to disposable LocalDB test databases. The generated idempotent SQL is in ignored `artifacts/wf-01-review-submitted-at.sql`.
- No migration was applied to a shared or operational database.

## Acceptance evidence

- `dotnet build Window.sln --no-restore -m:2`: exit `0`, 0 errors (final incremental build 39.73s wall time).
- `SellerDashboardChecks` build 13.19s; Edge run 65.29s, exit `0`.
  - Three steps and action buttons at desktop/360px; sticky bar above mobile navigation; text and selected file preserved across steps.
  - Final modal opens from all steps, cancel creates no request, confirm submits.
  - Invalid required data returns step one with a field error.
  - Missing optional sections do not block opening the wizard or submission.
  - Saving without replacement preserves the existing document preview.
  - Employee profile access remains forbidden.
- `SmsLoginChecks` build 9.36s; `db-only` LocalDB run 40.42s, exit `0`.
  - Draft save and optional link/work-sample saves create no cycle/outbox rows.
  - Explicit submission stores state, cycle and submission time and queues the admin review.
  - Repeated submission is idempotent; two concurrent submissions produce one cycle and one notification set.
  - Resubmission after rejection creates a new cycle.
  - Employee submission does not succeed.
  - The migration upgrade suite still passes.
- `git diff --check`: exit `0`.

## Open items

- Full `SmsLoginChecks` HTTP/browser phase was not run; the DB-only mode was used.
- Spec numbering collision from concurrent work remains: `0015-seller-status-next-step` and `0015-brand-types-and-role-removal` coexist. Resolve numbering before merge.
- Active-store re-review policy remains for WF-04.
