# 0017 — Seller profile requirements and completion guidance

Status: Implemented and verified with browser fixtures and an isolated LocalDB persistence check. The full SMS HTTP/browser suite was not run.

## Dependency

UX-01 was not merged into `develop` when this task started. This branch is based on the verified UX-01 commit `6c6dd62920afe86d6e7807eb4e493a04dce11095` on `codex/feature/ux-01-seller-status-next-step`. UX-01 was not modified.

## Confirmed current behavior

- Initial profile form `AddPersonalInfo` requires national code, company name, work period, resume, work address, country/state/city and three images (business licence, national code, company logo). `SellerType` has no `Required` attribute.
- Edit form `ListOfPersonalInfo` requires the same text and location fields. Existing document names are preserved when no replacement file is selected; replacement images are optional.
- Initial save redirects to `AddSellerPersonalLinks`.
- `AddSellerLinksFromSeller` and both work-sample save paths call `SellerReviewTransition.ApplyAsync`, which sets `WaitingForConfirmPersonalInformations` and enqueues the admin review notification.
- `FillListOfPersonalInfoViewModel` excludes profiles whose state is `WaitingForCompleteInfoFromSeller`; it is also used by admin, site-side and test consumers.
- `StoreProfileProgress` has three equal steps: profile row, link, work sample. The old wording presented all three as required setup.

## Behavior

- Required/optional labels in both forms follow the actual server rules. Initial documents are marked required; the same documents are marked optional in edit because the existing file is preserved. `SellerType` is marked optional.
- Initial-form validation adds errors to the exact field, including a clear "select the file again" message for a missing document. Text values and country/state/city selections are preserved on failure. The edit form keeps the existing file when no replacement is selected.
- The owner store-management page shows a completion checklist from saved data:
  - required information and documents;
  - optional communication links;
  - optional work samples.
- The checklist and progress notice state that the percentage includes optional sections and is not an approval or submission indicator.
- For a saved required profile, UX-01 summary now says the required information is saved, labels links/work samples as optional, and links directly to `ListOfPersonalInfo`.
- `FillOwnerPersonalInfoViewModel` provides an owner-scoped read that includes `WaitingForCompleteInfoFromSeller` and requires `Market.UserId == userId`. The legacy `FillListOfPersonalInfoViewModel` keeps its filter for admin, site-side and test consumers.
- The management card and the saved-profile progress notice link to `ListOfPersonalInfo` with the clear label «مشاهده و ویرایش اطلاعات». A missing profile still routes to the initial form.
- A saved required profile gets a neutral "saved" header badge instead of "needs completion". The effective-expiry header behavior from UX-01 is unchanged.
- Employee access from UX-01 is preserved: no summary, checklist, rejection reason, owner cards or owner actions.

## Acceptance criteria

- AC-1: Required and optional fields are distinguishable in both forms at 360px.
- AC-2: Invalid initial submission shows field-level errors, preserves text and valid location selections, and asks for missing files again.
- AC-3: Invalid edit submission keeps the existing file and shows a field-level error for an invalid replacement.
- AC-4: A saved profile without link/work sample is shown as required information saved, with optional sections remaining; it is not presented as an incomplete required form.
- AC-5: Review or correction status is visually separate from profile completion percentage.
- AC-6: Owner and employee behavior remains separated as in UX-01.
- AC-7: Existing UX-01 shared-interface checks still pass.
- AC-8: An owner with a saved profile in `WaitingForCompleteInfoFromSeller`, with no link or work sample, can open the populated edit form from the management page. Opening it does not change state, create a notification or require optional sections. Employees receive no profile data or edit form.

## Design

- `SellerStatusSummaryFactory` distinguishes a missing required profile (`FirstLogin`) from a saved profile (`Incomplete`) and changes the saved-profile copy, next-section labels and link.
- `SellerPanel` and `_SellerNotices` present optional sections separately from required setup; `SellerPanel` supplies a saved-profile header badge and header expiry override.
- `PageOfManageSellerInformation` loads `StoreProfileProgress` for the owner only and renders a completion checklist; employees receive the neutral owner-only notice.
- `GetStoreProfileProgressAsync` now considers required text fields, location selection and document names when deciding whether the required profile is complete.
- `SellerPersonalInfoController` adds field-specific validation for initial files and replacement files. The views show required/optional pills and field validation messages.
- `FillOwnerPersonalInfoViewModel` is used only by the owner `ListOfPersonalInfo` read and the post-error refill. It checks ownership and includes the initial `WaitingForCompleteInfoFromSeller` state. Opening the form is read-only.
- The old `FillListOfPersonalInfoViewModel` and all admin/site/test consumers are unchanged, so their visible data scope does not expand.

## WF-01 findings (not changed)

1. Optional link/work-sample saves call `SellerReviewTransition.ApplyAsync` (`AddSellerLinksFromSeller`, `AddSellerWorkSample`, `AddSellerWorkSampleInModal`). Adding an optional section therefore moves the store to `WaitingForConfirmPersonalInformations` and queues an admin notification.
2. Initial save redirects to `AddSellerPersonalLinks`, so the first screen after saving is an optional section.
3. Saving the edit form still runs the existing review transition. Opening or reading the saved profile does not. Changing submission/review timing remains WF-01 scope.
4. The legacy read remains filtered for admin/site/test consumers. Owner visibility is provided by a separate owner-scoped method rather than widening those flows.

## Verification

- `dotnet build Window.sln --no-restore -m:2`: exit `0`, 0 errors.
- `dotnet build tests/SellerDashboardChecks -c Release` and `dotnet build tests/SmsLoginChecks -c Release`: exit `0`.
- `SELLER_CHECK_BROWSER_CHANNEL=msedge dotnet run --no-build --project tests/SellerDashboardChecks -c Release`: exit `0`. Covers field labels, initial validation/preservation, edit optional files, saved-profile wording and badge, completion checklist, the management «مشاهده و ویرایش اطلاعات» link to a populated form, saving without replacement, owner/employee separation, UX-01 summary consistency and 360px layout.
- `dotnet run --no-build --project tests/SmsLoginChecks -c Release -- "(localdb)\MSSQLLocalDB" db-only`: exit `0`. Real checks: owner reads the `WaitingForCompleteInfoFromSeller` profile with documents and no links/work samples; the legacy read remains filtered; employee read is null; opening the profile does not change state or create outbox rows; saving without replacement keeps document names and the existing review transition.
- `git diff --check`: exit `0`.

## Limits

- The full `SmsLoginChecks` HTTP/browser phase was not run.
- No migration, configuration, payment, review-rule or deployment change is included.
- The UI copy is Persian by requirement; English seller UI falls back to the English resource keys where present and Persian summary copy remains as in UX-01.
- Spec numbering collision from concurrent work: this branch contains `0015-seller-status-next-step` and `0015-brand-types-and-role-removal`; resolve numbering before merge.
