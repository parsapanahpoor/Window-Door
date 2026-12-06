# 0015 — Seller status and next-step summary

Status: Verified with isolated browser fixtures. Database-backed summary queries were not exercised in this session.

## Problem

The seller dashboard and the store management page expose different guidance for the same server state. The management page depends on `welcome=1`, always offers a charge card, and contains legacy text that implies payment after approval. The dashboard has a fee-pending notice without a link to the existing charge-information page. Neither page consistently states whose turn it is or what the next action is.

## Scope

In scope: a shared, server-derived summary rendered in the main content of:

- `/Seller` (seller dashboard)
- `/Seller/SellerPersonalInfo/PageOfManageSellerInformation` (owner store management)

Out of scope: registration, admin review, tariffs, payment, activation, renewal, SMS, panel permissions and data-model changes. Existing routes are reused.

## Current behavior verified in code

- `Home/Index.cshtml` renders activity metrics only for active accounts and has no status summary.
- `PageOfManageSellerInformation.cshtml` shows owner guidance only when `welcome=1`, plus a rejected-note widget and a generic charge paragraph.
- `SellerPanel.Create` maps `AcceptedPersonalInformation` and `WaitingForPyedFromSeller` to a fee-pending notice without a charge-information link.
- `GetSellersInfosState`, `GetStoreProfileProgressAsync`, `HasMarketStateForPayAccountCharge` and `CheckUserCharge` already contain the authoritative state and eligibility rules.
- `MarketPersonalInfo` and `Market` have no reliable "submitted for review at" timestamp.

## Expected behavior

| Server condition | Owner-facing result | Action |
| --- | --- | --- |
| Incomplete store, no saved profile | Mobile is confirmed and the panel is available; documents and activation follow | `ManagePersonalInfoLink` |
| Incomplete store with saved profile | Seller's turn; required information is saved and optional profile sections remain (refined by spec 0017) | `ManagePersonalInfoLink` |
| `WaitingForConfirmPersonalInformations` | Exact review message; no payment or resend action; no submission time without valid data | None |
| `Rejected` | Show the stored admin reason if present | `ManagePersonalInfoLink` |
| `AcceptedPersonalInformation` / `WaitingForPyedFromSeller` and payment allowed | Verified; open charge conditions, not payment | `MarketChargeInformation` |
| Approved but payment not allowed | Do not present payment as the next step | Support tickets |
| `ActiveMarketAccount` | Active status and valid end date when present | `FilterShopProducts` |
| `DisAcctiveMarketAccount` | Inactive status; renewal only when allowed | `MarketChargeInformation` or support |
| Unknown or incomplete data | Neutral message; no guessed date, state or payment eligibility | Support tickets |

Ownership is resolved on the server. Employees do not receive the owner summary, rejection reason or owner actions. The summary is independent of `welcome=1` and survives reloads.

## Design

- `SellerStatusSummary` and `SellerStatusKind` (Domain view model) carry the stable status, title, message, optional next-step name, link, end date and rejection reason.
- `SellerStatusSummaryFactory` maps server inputs to the status rules. It has no persistence dependency and is directly testable.
- `ISellerService.GetSellerStatusSummaryAsync(userId)` reads the owner market, profile progress, rejection reason, latest charge end date and payment eligibility. It returns `null` for employees because the query requires `Market.UserId == userId`.
- Both controllers place the summary in `ViewData`; both views render the shared `_SellerStatusSummary` partial in the main content.
- The management action now rejects non-owners with `403`, matching the existing owner-only profile action.
- The dashboard now calls `CheckUserCharge` for owners so an expired active record is normalized consistently with the management page.
- Legacy seller-panel notices were made non-contradictory: the approved notice no longer claims a fee is immediately payable, and the inactive notice points to store status instead of recharge.
- The old `welcome=1` block, duplicate rejected widget and generic charge paragraph were removed from the management page.

## Acceptance criteria

- AC-1: Dashboard and management page show the same status, responsible party and next action for the same server data.
- AC-2: The summary appears after reload and without `welcome=1`.
- AC-3: Incomplete, in-review, rejected, approved-with-payment, approved-without-payment, active, inactive and unknown states render the expected message and action.
- AC-4: The charge-information action targets `MarketChargeInformation`, never `BankPay`; opening it does not start a financial operation.
- AC-5: Review state shows no payment or resend action. Rejection reason is shown only for a rejected store.
- AC-6: Active records with or without an end date render without error or guessed dates.
- AC-7: Employees retain base access to the store management page but receive no owner summary, rejection reason, owner cards or owner actions.
- AC-8: The primary status and action are visible at 360px without opening a menu.

## Review follow-up — read-only summary and employee access

- The dashboard no longer calls `CheckUserCharge`. Opening the dashboard performs no writes to `Market`, `MarketPersonalInfo` or `MarketChargeInfo`.
- The shared factory applies the effective-expiry rule from the latest valid charge end date. An active or incomplete store whose period has ended renders as inactive on both pages without normalizing persisted state.
- When the summary is available, the seller header badge is derived from the same effective status. An expired persisted-active store therefore shows inactive in both the main card and the header, while a genuinely active store stays active. The badge mapping does not change persisted state.
- Renewal eligibility in the summary is a display-only read of effective coverage. The existing `CheckUserCharge`, charge-information and `BankPay` rules are unchanged; the charge page keeps its existing normalization path.
- The management action preserves base access. Ownership is checked server-side: employees get the page with a neutral notice and no owner summary, rejection reason, cards or owner links. The owner-only account notice is no longer generated for employees, and the owner charge check is not run for employees.
- The owner-only rejection reason is no longer placed in the page model; it exists only inside the owner summary.
- Tests now assert that dashboard navigation leaves the charge-check counter at zero, while the management route still performs its existing check. The previous employee `403` assertion was replaced with a `200` access check plus DOM checks for absent owner data and actions. The real service path was exercised on disposable LocalDB for a valid period, an expired period and an employee caller, including a fresh-context assertion that the expired read did not mutate state.

## Verification

- `dotnet build Window.sln --no-restore -m:2 -t:Rebuild` after the review fixes: exit `0`, 0 errors, 1140 warnings.
- `dotnet build tests/SellerDashboardChecks -c Release` and `dotnet build tests/SmsLoginChecks -c Release`: exit `0`, 0 errors.
- `SELLER_CHECK_BROWSER_CHANNEL=msedge dotnet run --no-build --project tests/SellerDashboardChecks -c Release`: exit `0`. The runner covers the status matrix, card/header expiry parity, a genuinely active status remaining active, exact review message, action URLs, no `BankPay` target, management-page parity, read-only dashboard behavior, `welcome=1` independence, reload, owner/employee access, and 360px visibility.
- `dotnet run --no-build --project tests/SmsLoginChecks -c Release -- "(localdb)\MSSQLLocalDB" db-only`: exit `0`. It includes the real `GetSellerStatusSummaryAsync` checks for a valid period, an expired period and an employee, plus the existing DB/outbox suite.
- `git diff --check`: exit `0`.

## Evidence limits and open items

- The full `SmsLoginChecks` HTTP/browser phase was not run; only its DB-only mode was used.
- `MarketPersonalInfo` has no trustworthy submission timestamp, so the review summary intentionally omits one.
- The summary copy is Persian by requirement; the English seller UI renders the same Persian summary text.
- Renewal eligibility shown by the summary uses effective coverage rather than the persisted `CurrentAccountCharge` flag. Payment/renewal behavior itself is unchanged; if the owner wants the summary to mirror the stale flag instead, that is a separate product decision.
- No migration, configuration or deployment change is required.
