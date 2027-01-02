# 0024 — Seller percentage pricing

Status: Implemented — base implementation verified on Windows CI; UI refinement verified locally; final-commit CI pending
Owner / date: Parsa Panahpoor / 2027-01-02
Baseline: develop 34efa2f556467e8e5c784eb4194c8edce7e835e8

## Problem and evidence
Existing inquiry results require positive SegmentPricing for every required part and GlassPricing for the selected glass. Sellers must enter each manually, so otherwise eligible sellers cannot appear. Keep existing product/brand availability, city, active-market, formulas and inquiry tariff/idempotency rules.

## Scope and non-goals
Administrator maintains reference segment rates by MainBrandId + SegmentId (existing product/brand distinctions and units), and glass rates by GlassId. Seller makes one explicit choice for the store and sets a global markup when choosing Percentage. Exact overrides are per seller owner + MainBrandId + SegmentId (duplicate product rows of the same brand share the rule), and per glass for the store owner. No Redis, background synchronization, changes to storefront catalog prices, SMS, payment, authorization model, or live migration/deployment.

## Acceptance criteria
- AC-1: Existing sellers who have not selected a mode behave exactly as Manual. On the first visit to pricing, show a modal explaining both modes. Persist the first successful selection timestamp (UTC), current mode and update timestamp. Persistent controls at the top of every pricing page allow mode changes; reopening after selection must not auto-open the modal.
- AC-2: Manual mode continues using existing manually stored segment/glass rates. Switching mode never deletes or overwrites pre-existing legacy rates or percentage overrides. Returning to Manual restores legacy manual rates; show missing prices rather than inventing them.
- AC-3: Percentage mode requires a global nonnegative decimal markup. It shows the reference, effective price, applied source and missing-price state for each eligible part/glass. Changing global or admin reference price is applied on the next read, without rewriting seller price rows.
- AC-4: A part/glass can have special markup. It replaces (does not add to) the store markup. Example reference 100,000 IRR, global 20% -> 120,000; special 30% -> 130,000. Clear special -> 120,000.
- AC-5: A positive explicit manual override has highest precedence in Percentage mode; e.g. 145,000 IRR remains 145,000 even when global/special/reference changes. Preserve the special markup while manual is active. Choosing percentage again disables manual override and uses saved special if present, otherwise global. Clearing special must not silently overwrite an active manual override.
- AC-6: A missing, nonpositive, or out-of-range effective price blocks that seller/brand quote where the part/glass is required. Valid explicit manual overrides may stand independently of a missing reference. Honor existing selected/active catalog and product ownership constraints. No mixed pricing or price multiplied twice.
- AC-7: Admin writes require existing ManageSegments permission, Seller actions require authenticated eligible membership and same-store product ownership, mode selection only by store owner; all writes POST + antiforgery; invalid/missing/foreign targets make no change. Never rely on client-supplied owner or reference values.
- AC-8: A newly completed inquiry uses one consistent pricing snapshot. Historical persisted results/contracts are not rewritten by reference/settings edits; an explicit re-computation uses current prices according to existing inquiry rules. Existing exposure/tariff flow must be unchanged.
- AC-9: Add an additive migration; manual default must be safe for all existing data. Build and verify with isolated fixtures and web entry points; do not touch live database. Rollback must preserve existing manual tables and disable percentage mode before dropping new data.

## Design and contracts
Use a current pricing policy on Market (the shop owner identity is resolved from current membership). Explicit SelectedAtUtc distinguishes first time from Manual default. Rates use decimal percent with two fractional digits, proposed valid range 0..1000; positive whole IRR within Int32 range, round midpoint away from zero. Treat specific/manual overrides as independent values and explicit selection rather than destructive replacement. A common effective price resolver is used by UI and fresh inquiry, no persistent fan-out or cache of effective rates. Legacy manually priced rows remain distinct and untouched. Use unique keys, FK constraints where appropriate, transaction and validated ownership; coherent rate snapshots via a monotonic SQL PricingRevision incremented in the same transaction as every rate/override/mode write. Readers read revision before and after the batch, retry on mismatch, and fail safely if it never stabilizes. Existing inquiry transactions keep their previous isolation level to avoid read-lock upgrades during tariff updates. No per-seller round trips or distributed cache.

## Assumptions
- Per-part override means the part belonging to a particular brand in the seller panel; duplicate product rows of the same brand share one rule, preventing UI/inquiry disagreement. Same glass means owner + GlassId. Glass follows the same rule as segments.
- Overall Manual uses legacy prices, not the percentage-mode manual override; the latter persists when returning to Percentage. 0% is valid (reference unchanged); negative discounts are out of scope. Range and rounding are explicit tentative implementation defaults.
- First-use modal opens until selection succeeds; browsing/canceling never changes pricing mode.
- Changes apply to the next page load or explicitly recalculated inquiry, not push updates into a page already displayed.

## Tasks
- [x] Verify baseline and product/rate/inquiry entry points
- [x] Specify mode selection, precedence, independent overrides, compatibility
- [x] Add additive migration, settings and rate entities
- [x] Implement reference management and validation
- [x] Implement seller pricing controls and preview
- [x] Integrate resolver with inquiry and relevant legacy readers
- [x] Run offline precedence/transitions, migration SQL and Razor fixture browser checks
- [x] Execute isolated SQL Server persistence, concurrency, authorization, migration and real inquiry/tariff regression on base feature commit
- [x] Polish responsive RTL UX, live previews and Persian number entry; verify real Razor fixtures on mobile and desktop
- [x] Publish isolated feature branch for review
- [ ] Verify CI at final UI-refinement commit; separate production approval

## Verification evidence
| Criterion | Check/command | Result | Limitation |
| --- | --- | --- | --- |
| AC-1..AC-9 | .NET 8.0.428 Release build (Window.sln, test projects) | PASS | Existing package/compiler warnings; no production DB |
| AC-2..AC-6, AC-9 | PercentagePricingChecks offline | PASS: 29 checks | Pure rules, transitions, Persian number parsing, generate forward/rollback SQL; no SQL execution |
| AC-1, AC-3..AC-7 | PercentagePricingChecks with Chrome for Testing 159 | PASS: 32 checks after UX refinement | Real compiled RTL Razor partials rendered by loopback fixture; compact modal, card choices, live preview, filters, Persian number normalization, responsive mobile fit, anti-forgery controls and admin history. Does not test authenticated database-backed POSTs |
| AC-7..AC-9 | InquiryOwnershipChecks and PercentagePricingChecks on unique disposable LocalDB | PASS in GitHub Actions run 53309196338 on 19eeb861 | Confirmed actual LocalDB persistence, ownership rejection, concurrent pricing revision, percentage inquiry amounts, existing manual mode, historical result and tariff idempotency. No hosted database contacted. |

Migration: `20270102140637_AddSellerPercentagePricing`. First selection date is nullable and existing rows default to mode Manual / 0%. No existing manual rates are rewritten. The approved feature uses only SQL and no scheduled jobs.

## Delivery
Local feature branch only, intended for review on develop after isolated SQL acceptance. No source merges, hosting, production SQL or release. Windows CI run 53309196338 completed successfully on the first implementation commit. The follow-up UI refinement must pass exact-commit CI before integration.
