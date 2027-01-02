# Durable project memory

## Confirmed context
- Owner wants incremental Spec-Driven Development with an agent; primary conversation language is Persian.
- Product name/path: Panjerehyab; repository: parsapanahpoor/Window-Door. See [Git Flow](git-flow.md) for integration on develop and production releases from master.
- Baseline examined: 96a4bca3b3e1816062e9bd53e965f8c972b0958c.
- Five .NET 8 projects; mixed legacy services and MediatR CQRS; SQL Server persistence.
- Previous onboarding installed SDK 8.0.427, restored NuGet dependencies, and built Domain + Infra.Data. Full solution had 15 CS0234/CS0246 errors.
- Missing namespace: Window.Domain.ViewModels.Admin.Log. Missing types: FilterLogForInquiryViewModel, LogForBrandsViewModel, FilterLogVisitSellerProfileViewModel. References exist in ISellerService, SellerService and ContractService. Original definitions were not found in the checkout.
- No dedicated test project found. Application startup/database behavior has not been verified.

## Source findings to investigate
- CommandGenericRepository constructor invokes SaveChangesAsync without awaiting it.
- ShopOrderQueryHandler assigns `orderDetail.Count++` back to Count for zero SalesRatio; investigate with a regression test before fixing.
- Program.cs constructs the data-protection directory with Windows backslashes.
These observations are not an exhaustive audit. Preserve business semantics until specified.

## Next work
1. Validate the updated master baseline (2e842cb); the original missing view-model files have now been tracked upstream.
2. Configure an isolated SQL Server database and validate migrations/startup after a successful full build.
3. Add meaningful automated coverage to the first changed use case; select test tooling in that spec.
4. Review dependency vulnerabilities separately from behavioral changes.

## Maintenance
After each task append a concise outcome with commit/evidence, tests executed, unresolved blockers and next action. Never claim unexecuted checks passed. Keep secrets, customer data and transient logs out of this file.

## Current session validation — 2026-11-04 (owner timezone)
- Restored published SDK in new cloud instance; full build again failed with 15 missing-type errors (37 warnings in the incremental run).
- Ran scripts/check-development.sh: restore completed, build failed, process correctly returned exit code 1.
- Bash syntax, documentation relative links and git diff whitespace checks passed.
- Added documentation and scripts only; application source was not changed.
- Updated start_skill in the environment draft; publication is still a UI action and has not been performed by the agent.
- Owner subsequently reported that the Windows checkout builds successfully. Presence and definitions of the missing classes are not yet verified; compare tracked/untracked files, Git revisions and build configuration before attributing the discrepancy to a specific cause.

## Upstream reconciliation — 2026-11-04
- Before the requested push to master, fetched upstream commits fdbd9ad and 2e842cb by fast-forward.
- 2e842cb tracks all three previously missing view models. Historical missing-source blockers above describe 96a4bca and are superseded.
- HomeController.Index now sends ShopLandingQuery; the prior service-based home page is OldIndex.
- Documentation and the check script are the only new changes prepared by this session for Git publication.
- Full cloud solution build at 2e842cb passed: `dotnet build Window.sln --no-restore -m:2`, exit code 0. Existing compiler/package warnings remain; database/HTTP validation was not run.

## Windows development workspace — 2026-11-04
- Active checkout: `C:\Users\Parsapanahpoor\Documents\ChatGPT\Panjerehyab`; original Desktop source is preserved.
- Root cause of the historical compile errors: `.gitignore` rule `[Ll]og/` excluded `Window.Domain/ViewModels/Admin/Log`. The three original local models plus exact ignore exceptions were committed and pushed as 2e842cb. A fresh GitHub clone failed with 15 errors before that fix and built with zero errors after it.
- Pulled the original SDD documentation commit 73e8e16, preserving its workflow and baseline spec.
- Windows Setup and Release Verify passed using SDK 10.0.401 (0 errors; 1560 warnings in the clean build). EF Core tool 8.0.0 restored. No business tests ran.
- Added shared SDK selection (minimum 8.0.427, stable newer majors allowed), Windows command wrapper, editor settings, User Secrets support, and CI configuration. CI execution is tracked separately from local checks.
- Local SQL Server instance MSSQLSERVER2022 is running; read-only catalog inspection found no user databases. Development backup or initialization and representative HTTP checks remain outstanding.
- Next: supply isolated development data, validate database-backed and authorization behavior against baseline AC-4, then address the first feature with meaningful regression coverage. Do not mark the baseline fully ready yet.
- Owner confirmed a development backup exists and will provide its path. Do not initialize an empty database in its place; restore the supplied backup to a separate development database after inspecting it.
- Final Verify after SDD/SDK-policy integration passed with 0 errors (1559 warnings); the no-connection Run check exited 1 as intended. Documentation links and PowerShell/JSON syntax checks passed. Diagnostic logs remain ignored under artifacts/.

## Database restore and HTTP validation — 2026-11-04
- Setup commit 7c24484 was pushed to master. GitHub Actions build run 41731555773 passed from a clean checkout (https://github.com/parsapanahpoor/Window-Door/actions/runs/41731555773).
- Owner supplied the original project's Publish folder. Restored its June 2023 ZIP backup to SQL Server 2022 as Panjerehyab_Dev_20230610, without overwriting any database. RESTORE VERIFYONLY and DBCC CHECKDB passed; backup checksums were absent.
- The preserved restore has 47 user tables / 73 migrations and initially caused a missing ShopProducts error with current code.
- Created a second working restore, Panjerehyab_Dev, and applied the reviewed 56 pending migrations there. It has 75 user tables / 129 migrations and passed CHECKDB. The preserved restore remains at 73 migrations. Details: docs/database.md.
- Stored the working connection in local User Secrets. Home now returns HTTP 200 with expected storefront HTML; anonymous cart access returns HTTP 302 to Login with ReturnUrl. No authenticated, SMS, payment or production operations were tested.
- Added a reusable loopback-only smoke script. Remaining validation: authenticated development-user behavior and feature-specific business tests. Cloud environment UI publication was not performed by this Windows session.

## Shared Windows hosting preparation — 2026-11-04
- Verified the domain resolves to the assigned hosting server. The Plesk account offers SQL Server 2022 and has sufficient disk allocation for the Release package. The domain currently lacks a trusted public certificate; do not confuse the trusted panel certificate with the domain certificate.
- Prepared a verified copy-only SQL Server 2022 backup of the migrated development database. Keep backup files outside the web root and Git. Confirm the destination database version before restoring.
- Production publication excludes the old data protection key files and places newly generated keys in `App_Data/Auth` outside `wwwroot`. The prepared package uses deployment-specific database configuration and passed the local Production-mode storefront and anonymous cart checks. Hosting IIS runtime compatibility and live HTTP behavior still need verification.

## Live publication — 2026-11-04
- Owner explicitly approved SSL issuance and database/account provisioning and requested online publication plus local access to remote SQL. A subsequent continue instruction followed the Let's Encrypt terms prompt.
- Let's Encrypt covers panjerehyab.com and www.panjerehyab.com; ordinary TLS validation passed for both.
- Restored the migrated development backup to the hosted SQL Server 2022 database panjere4_window. Plesk reports 75 tables; remote SQL reports 129 migrations. The scoped application login is mapped correctly. Legacy backup principals remain orphaned and are not used by the site.
- Published the prepared release into httpdocs and set its IIS database connection. Archived the previous default site privately. Live HTTPS storefront/anonymous-cart/assets/configuration-path checks passed; rendered storefront was inspected.
- Remote SQL endpoint is win2016-770ir.hostnegar.com,1431. Its SQL certificate is self-signed/untrusted, so encrypted SQL profiles explicitly use TrustServerCertificate=True. HTTPS certificate validation is unaffected.
- Saved WindowRemote in local User Secrets and added Run -UseRemoteDatabase. Verified the normal local app against remote SQL. Added PANJEREHYAB_REMOTE to local SQL Server, mapping only the owner's Windows login; a four-part query returned 129 migrations.
- Generated password is retained in local User Secrets, IIS settings and a user-bound encrypted recovery file, never in Git. See docs/hosting.md for operational use and validation limits.

## Password recovery SMS — 2026-11-07

- The previous recovery flow ignored provider failures. The reset form also routed retries to account activation.
- Recovery now waits for a Kavenegar acceptance over HTTPS and only then persists the issued code. The reset form posts retries to the same protected recovery action.
- Release Verify and the offline recovery regression check passed. The latter covers provider rejection, malformed responses, transport errors, missing configuration, ineligible accounts, and the rendered retry form.
- A prior read-only workstation API request returned 416. The authenticated console showed the Register template approved, the account-wide IP restriction off, and the Standard subscription expired. VerifyLookup requires Advanced or higher. Hosting egress, IIS key configuration, and live delivery remain unverified. The release needs the deployment-specific kavenegar__recoveryApiKey setting, separate from the legacy SDK configuration.
- The owner activated the seven-day Advanced trial and authorized configuring the existing key in IIS. Release 855b49a was deployed to Plesk after retaining the previous assemblies and web.config in private storage. The public recovery form returned HTTP 200 after restart. Hosting egress and live SMS delivery still need confirmation.
- The first owner-run live attempt failed. Kavenegar logged a Register lookup POST from hosting egress IP 158.58.187.131 with status 416 while the Advanced trial was active. The provider IP policy still blocks live delivery.
- Kavenegar support directed the owner to the separate web-service IP allowlist. Added and verified 158.58.187.131 in that list with owner approval. A fresh owner-run recovery request is needed to verify acceptance and delivery.

## Account screens and SMS sign-in — 2026-11-07

- Owner confirmed successful live password recovery after the hosting egress address was added to Kavenegar's web-service allowlist.
- Replaced the account forms with a shared responsive RTL layout and window and door illustrations. Removed placeholder social and terms links.
- Implemented the SMS sign-in flow for all roles as requested. A mobile number is claimed after verification. SMS-only accounts have no password accepted by the password verifier. Recovery can set one.
- The additive SQL migration and SMS and recovery integration checks passed locally using an isolated SQL Server database, loopback HTTP and a fake provider. The owner subsequently authorized the hosted migration and installation in Plesk.
- Hosted preflight found six historical accounts sharing three normalized mobile numbers. Preserve all accounts and credentials; the migration flags those accounts and SMS sign-in fails closed for their numbers until ownership is resolved. Local tests cover duplicates, eligibility changes after issuance, and the exact idempotent SQL.
- Plesk exported a private database backup and retained the eight previous binaries and symbols. Migration 20261107120000_AddSmsLogin is registered on the hosted database (130 total); the challenge table is in dbo with verified application permissions. The live app is build fa06070.
- Login, registration, SMS sign-in, password recovery, and the new static assets returned HTTP 200 after installation. The anonymous SMS code route redirected as designed. The new live SMS delivery flow remains for owner verification.

## Default SMS sign-in and password fallback — 2026-11-07

- Release 85c324e made the SMS form the default at /login, kept /login/sms as an alias, and served password sign-in at /login/password. Ineligible numbers go directly to the password form with a one-time notice and a local return destination.
- Password sign-in uses the account selected by the supplied credentials and rejects multiple matches. Recovery and activation reject shared or excluded mobile numbers.
- Isolated SQL and loopback HTTP checks with a fake SMS provider passed, including exact account selection, duplicate fallback, and rejection of shared credentials and a previously issued recovery code. Offline password recovery checks passed.
- Installed the Release assemblies in Plesk. The previous eight files are in the private default-sms-rollback-20261107 directory. No migration was needed. All public login forms, registration and recovery returned HTTP 200; no live SMS or sign-in was performed during verification.

## Seller dashboard first pass

- Default request culture is Persian; explicit English query and cookie preferences remain supported. Seller Home now uses a dashboard-only responsive stylesheet, touch shortcuts and mobile bottom navigation.
- Implemented in the Visual Studio checkout on codex/feature/seller-panel-ui. Local Release verification and isolated browser checks passed at widths from 320 to 1440 pixels. See specs/0004-seller-dashboard/spec.md for evidence.

## Shared seller shell

- The shared seller layout now renders the primary navigation on every seller page. Its three links are fixed at the bottom on mobile and appear below the header on desktop. The layout loads local Shabnam in regular, medium and bold and uses a warm palette. Seller-specific typography separates headings, values, actions and metadata. The isolated browser runner verified the hierarchy and narrow layout. The shared content heading is a translucent glass bar with the RTL page title on the right and a browser-back button on the left with a left-pointing arrow placed before its label; the back action falls back to the seller dashboard when there is no prior history. On the seller dashboard, the action instead links to the public storefront. The glass uses a warm peach and copper tint. The new profile and language controls use the existing account and localization routes.
- Extended the isolated browser runner with navigation through real seller routes, font and avatar loading, form clearance and keyboard controls. See specs/0005-seller-shell/spec.md.

## Seller notices and full navigation

- Seller pages share one visible title at the start of content, followed by account notices; legacy breadcrumb sections are ignored by the layout. Operation feedback is a separate bottom toast that auto-dismisses after five seconds and stays above mobile navigation. The bell represents account notices only. Seller profile notices keep a 24px separation from the form; dashboard spacing uses the dashboard grid. The dashboard welcome card is conditional; metrics and shortcuts remain available.
- The navigation shares seller role visibility rules with dashboard shortcuts. Local Playwright checks passed with loopback fixtures for title-first ordering, absent breadcrumbs, five-second operation toasts, and the successful order command notification. See specs/0006-seller-alerts-navigation/spec.md.

## Seller store profile progress

- The seller dashboard uses the associated store's saved profile, link and work sample to show owner-only completion progress. It places the store management shortcut first and uses the market state for its independent approval badge. See specs/0007-seller-store-progress/spec.md.
- The isolated seller browser runner passed the percentage, next-step, approval and owner visibility checks. No migration is required.
- The short approval label stays beside its icon in the shared header. The isolated browser runner checks their alignment from 320 to 1440 pixels.

## Navy Dawn palette

- The owner selected the Navy Dawn palette for the seller panel. The shared header and dashboard hero use navy and blue gradients, with saffron on setup actions and the progress card. The isolated browser runner passed.
- Dashboard cards use warmer highlights within the existing navy, berry and copper, saffron and alert severity palettes. The isolated browser runner passed the gradient and alert text contrast checks.
- The activity overview uses four tinted illustration cards with local window and storefront SVGs. Isolated browser checks verified image loading, metric values, and responsive layout.
- The seller dashboard loads activity metrics only for active panels. Dashboard and More navigation show employee management only to active store owners. Isolated browser checks passed.

- The seller profile form uses visible file controls and validates location hierarchy before writes. Work-sample and contact-link sections have warm coordinated headers/actions, accessible table controls, custom empty states, and responsive card rows on narrow screens. Work samples are added through the profile modal; the old standalone AddWorkSample route and view were removed. A corrected rejected profile returns to review. Local browser checks and a malformed PNG test against the local database passed. See specs/0008-seller-profile-editing.md.

- Seller header store status now distinguishes active from merely verified: active stores display «فعال»; active, inactive/correction, and pending states use green, red, and yellow translucent glass backgrounds. Coverage was added to SellerDashboardChecks.

- Seller account status policy: successful edits to seller details, introduction video, or received-cheque policy set both the market and seller profile to WaitingForConfirmPersonalInformations. Expired active charges deactivate both records; a charge check also repairs legacy completion states from expired charge history. The prior three-month branch that marked a retained profile incomplete was removed. The legacy completion status now maps consistently across dashboard and shared pages. SellerDashboardChecks verifies video and cheque post-save review transitions plus completion-status consistency.

## Authoritative checkout and historical landing investigation — 2026-11-17
- Owner-designated working source: Desktop/Drives/App/Projects/Panjerehyab/Source Code/Window14011014/Window. Do not use the Documents/ChatGPT copy for development.
- Owner rejected OldIndex. Reverted all three application files to HEAD and removed only our HomeLandingChecks and spec 0009; existing uploads were preserved. Root remains the storefront.
- Found standalone Home/Index.cshtml with Layout=null, Landing assets, two heading lines and seven image tiles in c351a06ead8052e0664af5f859876553d2a2288c (parent of f8ae37d). origin/NewTemplate also retains this standalone template. f8ae37d replaced it on 2023-08-13. Current OldIndex is a different, later design.
- Fetched origin successfully. Git works with the approved filesystem access; earlier work-tree errors were environment-related, not proof of a damaged repository.
- No historical page activated or deployed. Application diff is empty after rollback; development path documentation remains corrected.
## Standalone home restored — 2026-11-17
- Owner selected the historical seven-tile document. Restored Home/Index from c351a06, with Persian lang and shop tile wired to Shop/ShopLanding. Home action no longer queries catalog data. Shop partial paths are explicit; seller routes unchanged.
- Historical customer-club tile remains inactive. Replaced the legacy notification partial's missing ShowMessage dependency with encoded inline status messages in this standalone document.
- Added spec 0009-standalone-home and offline HomeLandingChecks. No production validation or deployment.
- Final Release HomeLandingChecks and Web/Razor build passed; git diff --check passed. Browser rendering remains unverified.

## Standalone home production release — 2026-11-19
- PR #15 merged as master 8f21a1910045d055687e8dccc55dc960ea343a8d after GitHub build, offline recovery and seller browser checks passed. Local HomeLandingChecks passed.
- Published Window.Web.dll/pdb from the source-equivalent release build via FTP. Previous binaries retained privately in home-rollback-8f21a19 outside httpdocs. Removed app_offline.htm after installation. IIS configuration and database require no changes for this release.
- Live HTTPS root returned 200 with all seven historical tiles, expected heading and /Shop/ShopLanding link. Shop, Login, seller anonymous entry, representative Landing CSS/JS and images returned 200. No authenticated production mutations performed.

## Landing tile colorization — 2026-11-19
- Replaced Landing/images/6.jpg and 7.jpg with colorized illustrations generated using the built-in image tool from their grayscale references. Palette: royal blue, orange, saffron, turquoise and cream. Preserved the customer-club/shop subjects. JPEG conversion only after generation. These are newly chosen colors; no historical color originals were found.
- Three-card revision: shop and inquiry remain linked; assistant uses existing consultation illustration with grayscale CSS and no action. Removed both requested landing footer links. Desktop three-column grid becomes one column below 640px.
- Three-card checks and Release Web/Razor compilation passed; browser visual validation remains pending. Working branch: codex/feature/three-home-cards.
- Added the requested white frame to all three landing cards: 2px white border, 24px radius, 12px padding and border-box sizing. CSS-only verification by source review and git diff --check; browser appearance remains unverified.
- Owner clarified the frame using a screenshot: replaced the outer card border/padding with a 5px white border directly around each image, 24px corners. Titles are outside the frame. Source and diff checks passed; browser appearance not yet verified.

- Border follow-up: inspected owner's Chrome at localhost:44324; missing frames confirmed. Legacy h2::before produced the short white strokes. Added an overflow-clipped image-only frame and suppressed that pseudo-element. IIS still served earlier compiled Razor markup after edits; rebuild verification pending.
- Follow-up evidence: Debug build initially failed because VS/IIS held DLLs. Stopped only this checkout IIS worker, rebuilt successfully (0 errors), and restarted its IIS configuration with the development launcher. Root returns HTTP 200 with the new frame wrapper. Existing offline HomeLandingChecks passed. Final browser screenshot remains unverified.

## Seller panel UI coverage — 2026-11-20
- Added seller-only components: `wwwroot/css/seller-panel.css`, `wwwroot/js/seller-panel.js` and `Areas/Seller/Views/Shared/_SellerEmptyState.cshtml`, loaded by `_SellerLayout` after the approved shell styles.
- Applied the shared layer across the Seller area: card surfaces for legacy widgets, grouped form controls, 44px touch actions, soft button variants, responsive tables that become record cards below 768px, detail/status/empty patterns, file-field feedback, modal focus restoration and removal of widget captions that repeat the glass page title.
- Preserved routes, link targets, model-binding names, HTTP methods, antiforgery, multipart forms, server validation, filters and seller role/ownership checks. The approved dashboard and store profile pages remain the regression reference.
- SellerDashboardChecks now covers `/Seller/User/Index`, `/Seller/Contarct/ListOfContracts`, `/Seller/Ticket/FilterTickets` and the empty ticket state at 360/768/1440px. Representative screenshots are generated under `artifacts/screenshots/seller-panel/` and are not committed.
- Remaining: authenticated flows with real service data, visual review of every seller route, and physical TWA verification. Details: `specs/0010-seller-panel-ui/spec.md`.

## Seller panel PR 16 keyboard follow-up
- Seller modals use Bootstrap 3 jQuery events to focus the first visible editable field and restore the initiating control on dismissal. Added fixture-backed keyboard regression coverage for the work-sample modal. Order, product and Android TWA coverage remains limited as described in spec 0010.
- The three-card landing places the disabled assistant at the far right above 640px, preserves mobile card order, and shows its coming-soon heading in dark gray.
- Index now draws from the ten approved preview colors on server render and sends no-store. Release HomeLandingChecks passed. A 120-response loopback smoke check verified the palette and cache header.
- Index has four cards and stacks below 768px. Seller login uses the colorized storefront and the existing login route. Shared password/SMS completion resolves persisted seller and admin roles, with seller priority. Ordinary accounts retain safe explicit destinations or use UserPanel. Isolated authentication HTTP and landing checks passed.
- Landing grid uses one column below 640px, two centered columns from 640px to below 1200px, and four columns at 1200px and above. HomeLandingChecks and diff whitespace verification passed.
- At widths of 1200px and above, the landing title, subtitle and cards center vertically as a single group. The desktop container grows on short screens. Source-based HomeLandingChecks and git diff whitespace checks passed.
- Landing title and cards center vertically from 640px upward. The title gap scales from 40 to 64px and tablet cards use a viewport height bound. Release HomeLandingChecks passed. Edge confirmed no vertical overflow, vertical centering, and expected columns at nine viewport sizes between 640x800 and 2056x1266.

## Responsive landing gallery
- Applied the approved original gallery to Home/Index. Translucent cards keep titles inside, with two columns on portrait phones and tablets and four on desktop and short landscape screens. The existing wave and palette remain.
- Release HomeLandingChecks passed. Edge rendered the actual local Razor page at 12 viewport sizes from 320x568 to 2056x1266, including 568x320 and 740x360. All had the expected columns, centered content, loaded images, a grayscale assistant and no horizontal or vertical overflow.

## Home favicon correction
- The standalone root used the legacy admin favicon. It now renders the same versioned SiteFavicon partial as the storefront and seller panel. HomeLandingChecks covers use of the partial and existence of the referenced asset.

## Inquiry phase 1 review follow-up
- Reserved web draft tokens, per-draft session grants, conditional login claims and inquiry-only logout cleanup address the ownership review. Protected legacy API routes reject web tokens.
- Draft creation and brand selection now require antiforgery-protected POST. Panel role filters stop execution. SQL serializes web basket additions. Result reads no longer increment seller tariffs. Ownership migration preserves unrelated seed dates.
- Solution build, disposable local SQL InquiryOwnershipChecks and local HTTP verb and antiforgery smoke checks passed. Full browser and authenticated HTTP coverage and phases 2–4 remain open.

## Inquiry acceptance and publication handoff — 2026-11-23
- Web inquiry now rebuilds a complete quote on basket mutation, deduplicates form submission, and records at most one tariff for each seller at explicit completion. Admin starts and outcomes and seller profile visits and quote appearances are distinct.
- Owner confirmed no consumers of the stateful legacy inquiry API. Those routes return 410. Installed clients use the web workflow. The PWA now uses an online worker and existing-brand icons with valid manifest paths.
- Local disposable SQL tests cover schema upgrade, ownership, HTTP authorization, numeric reference pricing, concurrent insertion and tariffs, rate validation, sample rollback and Jalali reports. Edge covers the inquiry workflow at mobile and desktop widths and service-worker registration.
- Pending release activities: review and deploy via Git Flow, then check production and installed-client worker upgrade. No shared database or hosting deployment was performed in this task.

## Admin mobile confirmation
- Edit User exposes a dedicated protected POST for confirming the saved eligible number and records actor/target IDs in the application log. Changing the phone resets verification. No code or password is disclosed.
- Release scope also includes the tested inquiry workflow and its additive migrations.

## Registration flows — 2026-11-21
- Seller/customer registration is now part of the auth pages. SMS sign-in asks for the account type before any message; the seller path creates an unconfirmed account, then the store in a separate request, then sends the code. Password registration asks for the role and store name and creates account, role and store in one transaction through the shared `AddMarketEntities` helper.
- Activation now signs the user in after the code is verified. Post-login sends a seller with no market or `WaitingForCompleteInfoFromSeller` to the store-information page with a `welcome=1` guidance notice; `returnUrl` cannot bypass it.
- The hardcoded Kavenegar key in `UserService.RegisterUserAsync` was removed; activation SMS goes through `ISMSService` after the commit. The exposed key still needs rotation by the owner.
- Evidence: solution build 0 errors; `tests/SmsLoginChecks` PASS with the new account-type step and customer SMS path. Seller SMS store step, password-registration browser flow and responsive review remain unverified. See `specs/0013-seller-registration/spec.md`.

- Follow-up evidence 2026-11-21: end-to-end HTTP checks now cover the SMS seller path (role step, store step, one SMS after the store, verification, store-information redirect, role 4, owner link, incomplete market), password registration for seller and customer with activation and auto sign-in, and DB state before/after verification. Seller accounts record the chosen role at creation so a lost session can resume after phone verification; a seller with no store is redirected to /Market/AddMarket, an incomplete store to the store-information page. Store creation uses a serializable transaction. Remaining: resume/concurrency/invalid-input/CSRF edge checks and the browser review.

- Follow-up 2026-11-21: session loss resume now uses the authenticated /register/store form (not /Market/AddMarket) and continues to store information. Added real concurrency checks with independent contexts for account and store creation (one winner, controlled loser, single row) and hardened deadlock/unique handling, including EF transient wrappers and safe rollback. Session-resume and concurrency checks pass. Remaining: antiforgery/invalid-input/SMS-failure HTTP edge tests and the 360/768/1440 browser review (no Playwright browser installed and no runner wired).

- Follow-up 2026-11-21: diagnosed the two prior test failures. Concurrent registration lost on IX_Users_MobileLoginKey; the service now walks the exception chain for 2601/2627/1205 and rolls back safely. The 302 was correct behaviour from RedirectIfLoggedInActionFilter on an already signed-in shared test browser; the test uses a fresh browser and asserts status/Location. Found and fixed a duplicate owner-role insert between pending seller creation and AddMarketEntities. Six edge checks (antiforgery, unknown role, store-name rules, value preservation, provider-failure retry, unconfirmed panel access) pass in SmsLoginChecks. Remaining: /register/store antiforgery and password-flow variants, plus the 360/768/1440 browser review.

- Follow-up 2026-11-21: added and passed HTTP checks for /register/store antiforgery, password registration without/unknown role, and empty/space/over-long store names with preserved values, alongside the earlier antiforgery, provider-retry and unconfirmed-panel checks. Concurrent registration still intermittently lets the unique-index violation escape (logged CONCURRENCY-FAILED; single-row assertions hold). Browser review remains open: no Playwright browser build or runner exists.

## Registration review follow-up — 2026-11-24
- Reviewed the seller-registration handoff on the authoritative Windows checkout. The concurrency test swallowed exceptions, allowing a successful process exit after failure. It now throws on failure.
- Rolled-back EF inserts remained tracked and could be retried by a subsequent SaveChanges on the same context. Registration and market failure paths now clear tracking after rollback.
- Existing accounts no longer receive a new pre-verification store-registration grant from CreatePendingSmsAccountAsync. A fresh request must prove phone ownership through login before completing an existing account's store. Added regression coverage.
- Added Edge/Playwright checks to the isolated SMS HTTP host using the existing repository Playwright version. Covers registration role switching, SMS role/store/code screens, invalid-code screen, and password activation at 360/768/1440. Screenshots remain under ignored artifacts/screenshots/registration.
- Styled account-type choices with explicit radio sizing, selected/focus states, and hidden-field behavior consistent with the authentication theme.
- Production SMS credentials, shared databases and hosting were not used for these checks. Rotation of the previously exposed Kavenegar credential remains an operational follow-up requiring coordinated private configuration updates.
- Final evidence: the disposable SQL/offline SMS suite and Edge checks passed after the fixes, including a fresh browser context proving phone ownership and reaching /register/store after losing the registration session at each viewport. A prior browser load-state timeout was addressed by waiting for DOMContentLoaded on the explicit destination.

- Follow-up 2026-11-25: implemented the SMS outbox infrastructure (entity, EF unique/index config, migration 20261125132913_AddSmsNotificationOutbox), the joining enqueue service with normalized-mobile dedupe and disabled rows, and the lease-based dispatcher with backoff, per-row results and expired-lease recovery. Added and passed LocalDB tests for rollback, dedupe, disabled rows, retry, lease recovery and no re-send. Event hooks, subscription reminders, runner/scheduler and template configuration remain for the next stage. Migration applied only to the isolated LocalDB.

- Follow-up 2026-11-25: added outbox tests for two independent workers racing on one row (one delivery) and reaching the attempt limit (status Failed after five failures). Full SmsLoginChecks suite exits 0, including Edge auth-page checks at 360/768/1440. Ran via the built test executable because the dotnet run invocation was denied twice.

- Follow-up 2026-11-25: dispatcher now uses a dedicated scoped DbContext, claims each row just before its send with full eligibility re-checks, verifies the lease, and writes results conditionally on the claim token with affected-row checks. Added blocking SMS-fake tests for a late result during an in-flight call (new claim fields preserved) and a long send blocking a second worker. Fixed test isolation by cleaning rows and asserting the target EventKey. Suite exits 0. Contract wording now states ambiguous-timeout at-least-once; provider calls are bounded by the existing 15s HTTP timeout under a 2-minute lease and ISMSService has no cancellation token.

- Follow-up 2026-11-25: added a pre-send ownership re-check (not-deleted, Sending, ClaimToken, live lease) immediately before the provider call and a test where BeforeSend changes the claim and no provider call occurs. Suite exits 0. The registration/review event hooks, review-cycle column and admin recipient resolution were not implemented in this session.

- Follow-up 2026-11-25: seller-registration notification implemented: Market.SellerRegistrationNotifiedAtUtc flag, SellerRegistrationNotifier (confirmed owner + market required; Admin role or IsAdmin; valid/confirmed/non-deleted/non-banned; normalized-mobile dedupe; excluded duplicate filtered), outbox recipientUserId and dispatch re-check (banned/removed/changed mobile -> Skipped). Hooks in MarketService.AddMarket, UserService.RegisterUserAsync/ActiveUserMobile and SmsLoginService.VerifyAsync, in the same unit of work; no send during registration. Migration AddSellerRegistrationNotificationState created and applied to isolated LocalDB only. Test verifies event creation, dedupe, multi-role admin and admin filtering, but the dispatch-of-registration-rows assertion still returns 0 with rows Pending; suite is RED and this is not resolved.

- Follow-up 2026-11-29: fixed the registration dispatch test. Root cause was the fake SMS applying the OTP Register contract to the seller-registration template (numeric store id failed the 4-6 digit rule), plus stale tracked state in the final read. Added an independent SellerRegistrationAdmin-Test contract, fresh-context state reads, relative provider-call counting and dispatch expectations. Suite exits 0 (registration sends two, banned recipient Skipped). Remaining: ActiveUserMobile transaction, historical baseline, role/rollback/concurrency tests.

- Follow-up 2026-11-29: completed SellerRegisteredAdmin. ActiveUserMobile is transactional; the notifier claims SellerRegistrationNotifiedAtUtc with a conditional update (one concurrent winner); baseline migration marks historical stores. Added passing tests for baseline, two independent concurrent writers, no eligible admin and rollback. Suite exits 0. Remaining minor: deleted-Admin-role-specific test and the intermittent HTTP 30s timeout was not root-caused.

- Follow-up 2026-11-29: admin recipient eligibility now checks both UserRole.IsDelete and Role.IsDelete (or IsAdmin) at generation and dispatch; tests cover a deleted role and a deleted assignment. ActiveUserMobile rollback is verified through the real service with a SaveChangesInterceptor failing outbox saves: confirmation, marker and rows roll back; retry succeeds with one row per recipient. Suite exits 0.

- Follow-up 2026-11-29: added the dispatch-time role-removal test (deleted UserRole -> Skipped, no SMS) and the independent IsAdmin case (deleted Admin role still eligible via IsAdmin). Review-request notifications remain unimplemented.

- Follow-up 2026-11-30: first review-request slice implemented: Market.ReviewCycleId + migration with a baseline cycle, shared AdminRecipients, SellerReviewNotifier, and the store-profile update path (change detection, first-entry cycle, transactional outbox). Notifier tests pass for one set per cycle, no duplicate in the same cycle and a new set for a new cycle. The controller-level update/rollback/no-change tests and the video/cheque paths remain.

- Follow-up 2026-11-30: added real UpdateSellerPersonalInfoFromSellerPanel tests (first edit persists field + both review states + new cycle + admin rows with no SMS; second edit reuses the cycle and rows). Location fixture inserted for the isolated DB. The suite's HTTP phase now intermittently (twice) hits a Playwright 30s timeout in the Edge registration check after GET /login/password; not root-caused. Remaining real-path tests: admin decision/new cycle, no-change, injected outbox failure, disabled template, historical waiting store; video/cheque paths.

- Follow-up 2026-11-30: added a `db-only` mode to SmsLoginChecks (prints MODE, skips HTTP/browser, still fails non-zero on assertions). DB-only run passes; full mode still hits the open Playwright 30s timeout. The remaining five real-path scenario tests (admin decision, no-change, injected failure, disabled template, historical migration) were not completed in this session.

- Follow-up 2026-11-30: added real-path tests for no-change submission (profile/states/cycle/outbox unchanged) and injected outbox failure with full rollback plus a successful retry (one row per recipient). db-only output now claims only the checks it ran; unknown modes exit 2 with a clear message. File-replacement rollback remains open.

- Follow-up 2026-11-30: added real admin-decision tests (ChangeMarketStateFromAdminPanel accept and reject) followed by real seller edits; each edit creates a new review cycle while preserving old rows, and new rows are one per recipient. Disabled-template review flow remains untested.

- Follow-up 2026-11-30: completed the disabled review-template scenario with a real edit: disabled rows are final, enabling does not send them, admin approval plus a new enabled edit creates and delivers only the new cycle (one extra admin message), a repeat edit reuses that cycle, and Enabled=true with an empty template also produces unsent rows. Independent SellerReviewRequestedAdmin-Test fake contract added. db-only suite exits 0.

- Follow-up 2026-11-30: made seller image storage redirectable for tests via WINDOW_SELLER_INFO_PATH/WINDOW_SELLER_INFO_THUMB_PATH (production fallback), and broadened UpdateSellerPersonalInfoFromSellerPanel failure handling to roll back, remove only this attempt's files and rethrow unexpected causes after cleanup. The end-to-end file rollback/retry test is not written yet.

- Follow-up 2026-11-30: attempted the end-to-end seller image rollback test with isolated temp paths and an injected outbox failure. The service returned without surfacing the injected exception (likely an earlier image-path return), so the test was reverted; the file rollback/retry scenario remains open. Env path overrides and cleanup-on-failure code remain committed.

- Follow-up 2026-11-30: completed the real seller-image rollback/retry test with an isolated temp directory, a 320x240 PNG, and an interceptor Executed flag proving the injection point. Verified previous image retained and new files removed on failure, full DB/state/cycle/outbox rollback, then a successful retry with the new image and one row per recipient. db-only suite exits 0.

- Follow-up 2026-11-30: tightened the image failure assertion to require the rethrown InvalidOperationException (Executed flag retained). The real EF migration test from the pre-notification schema with historical stores remains open.

- Follow-up 2026-11-30: real migration upgrade test from 20261123040330_AddInquiryItemRequestKey on a disposable LocalDB, inserting two historical stores in the old schema (required Users columns IsBan/BanForTicket/WalletBalance) then applying the notification migrations. Stores survive, registration/review baselines are set, no historical outbox exists and expected migration ids are recorded. Post-upgrade behaviour tests remain.

- Follow-up 2026-11-30: extended the real migration test with post-upgrade re-confirmation of the historical active store; no registration notification is created. Post-upgrade waiting-store silence, admin decision/new cycle and new-store notification remain open.

- Follow-up 2026-11-30: extended the real migration test with the historical waiting store: no-change save and real edit in the baseline cycle keep the cycle and create no messages; admin approval followed by a real edit creates a new cycle with exactly one row for the eligible admin. New-store-after-upgrade remains open.

- Follow-up 2026-11-30: completed the new-store-after-upgrade scenario on the real migrated database: RegisterUserAsync creates the unconfirmed seller/store/link with no event; ActiveUserMobile confirms, sets the marker and creates exactly one pending admin registration row without sending; repeated confirmation creates no duplicate and historical stores remain untouched. db-only exits 0.

- Follow-up 2026-11-30: hooked the shared UpdateSellerStateAfterEditPersonalInfo (used by video and received-cheque controllers) to the review cycle/outbox inside a transaction; an open cycle is reused. db-only passes. Dedicated tests for this shared method remain open.

## Seller status and next-step summary — 2026-12-05; review follow-up 2026-12-06
- Branch `codex/feature/ux-01-seller-status-next-step` from remote `develop` `4966a02fd4e230e8f5c912f5a1c70c25a3c78c5a`. The local `Window.Web/appsettings.json` modification was preserved and excluded from the task diff and patch.
- Added `SellerStatusSummary`/`SellerStatusKind`, `SellerStatusSummaryFactory` and `ISellerService.GetSellerStatusSummaryAsync`. The summary is owner-only (`Market.UserId == userId`), derived from the market state, profile progress, rejection reason, latest charge end and existing payment eligibility.
- Dashboard and store management render one shared `_SellerStatusSummary` partial in main content. The old `welcome=1` block, duplicate rejection widget and generic charge paragraph were removed.
- Review follow-up: the dashboard no longer calls `CheckUserCharge`; the summary is read-only. The shared factory detects effective expiry from the latest valid charge end date, so expired active/incomplete records render as inactive without normalizing persisted state. The seller header badge is derived from the same effective summary when available, keeping the dashboard card and header consistent. Renewal display uses effective coverage; `CheckUserCharge`, charge-information and `BankPay` behavior remain unchanged.
- Store management keeps base access. Ownership is server-side: employees receive the page with a neutral notice and no owner summary, rejection reason, owner cards or owner links; owner-only account notices and the owner charge check are not generated for employees.
- Seller-panel approved and inactive notices were rewritten so they no longer contradict the summary or promise immediate payment.
- Evidence: full solution rebuild 0 errors (1140 warnings); SellerDashboardChecks passed with Edge, including card/header expiry parity, a genuinely active status staying active, read-only dashboard counter, management parity, owner/employee access and 360px visibility; SmsLoginChecks `db-only` passed on isolated LocalDB with real summary checks for valid, expired and employee callers, including a fresh-context no-mutation assertion; `git diff --check` passed.
- Limits: the full SmsLoginChecks HTTP/browser phase was not run. No migration is required. The review summary omits submission time because no trustworthy timestamp exists. See `specs/0019-seller-status-next-step/spec.md`.

## Seller SMS feature completion — 2026-11-30
- Continued from b48c82e in the authoritative checkout. Fixed the split transaction between cheque/video saves and the controller-side review transition. Atomic command/service writes now own review/cycle/outbox; no-change saves preserve the current state. Link/work-sample additions also join the common transition transaction.
- Added Tehran daily subscription eligibility and last-moment renewal/recipient/date rechecks, stable per-store/day keys independent of culture, contiguous coverage handling and a runnable one-pass scheduler mode. Optional IIS worker remains disabled by default.
- Existing unspecified subscription timestamps are interpreted as Tehran wall time because legacy creation uses DateTime.Now. Confirm historical host convention before live reminder activation. Four real template names and private configuration remain owner-supplied deployment inputs.
- Real SQL integration tests cover cheque/video data rollback, video image rollback/retry, no-change and shared cycles, reminders, expiry boundaries and independent runner startup. Full registration SQL/HTTP/Edge checks, seller dashboard browser checks and offline recovery checks passed locally during completion. Prior intermittent Edge timeout was not reproduced; added progress diagnostics.
- Private appsettings, uploads and App_Data were preserved. No shared migrations, real SMS, hosting deployment or merge performed. Operational instructions are in docs/seller-sms-notifications.md.
- Pending notification migrations now create/query SmsNotificationOutbox explicitly in dbo, avoiding the hosted SQL login's default-schema trap. Real migration upgrade and full SQL/HTTP/Edge checks passed after this change. Generated the idempotent review script under ignored artifacts/migrations/seller-sms-notifications.sql; no shared schema was changed.

## Kavenegar template activation preparation — 2026-12-01
- Owner authorized template creation and activation of seller notifications. Four templates were submitted through the signed-in Chrome account: SellerRegisteredAdmin (1598827), SellerReviewRequestedAdmin (1598830), SubscriptionExpiringSeller (1598831), SubscriptionExpiredSeller (1598833). All four were visibly pending provider review; no live messages were sent. Owner chose Website / Other license and supplied a private trial mobile; no trial number/credential is stored here.
- Found provider incompatibility: token2 forbids spaces. Configured admin templates now map outbox Token2 to provider token20, normalize whitespace/bound display values; authentication and reminder contracts are unchanged. Offline PasswordRecoveryChecks passes HTTP form assertions for both admin types, long/whitespace names and OTP/reminder regression.
- Plesk scheduled-command diagnostics confirmed independent PowerShell/.NET 8 execution, root C:\Inetpub\vhosts\panjerehyab.com\httpdocs and Iran Standard Time. No application DB/SMS call occurred. Added a private wrapper/example configuration with disabled master gate, IIS-private env inheritance, preflight-only mode, overlap lock and sanitized result metadata. Isolated pwsh preflight/disabled test passed; Windows PowerShell locally rejects unsigned scripts, so host policy is being checked without weakening it.
- Provider approval, production adapter installation, scheduled runner preflight/activation and authorized trial delivery are still outstanding. Do not claim automatic 08:00 delivery until scheduled execution is observed.

## Production activation completed — 2026-12-04
- PR #31 merged into develop; release PR #32 merged into master. Installed exact master 4049af2a8e2aa73e5bec12f2c474ff6df1bbb388 after passing CI and a clean Release build (0 errors, 1085 baseline warnings). All ten installed assembly/symbol SHA256 hashes match the manifest. Prior binaries and web.config are backed up under the private seller-sms-ops directory; no migration or secret was committed.
- The four Kavenegar templates returned Approved from the production server. The owner-authorized four synthetic trial messages all reached provider delivery status 10. Only the privately designated trial mobile was used; no test account/store or production subscription was altered.
- Enabled all four template configurations for web enqueue and independent runner. IIS WorkerEnabled stays false because Plesk task 156 provides the independent minute pump. Task uses Cron style * * * * *, Iran Standard Time, a private PowerShell wrapper and process-only inherited IIS DB/key settings; no key appears in task arguments.
- Preflight passed under the host's unchanged RemoteSigned policy. Manual runner completed exit 0. Automatic runs were observed at 2026-12-04T19:31:03Z and 19:32:03Z, both exit 0. The independent job and Tehran wall-time interpretation are verified on the host. Daily reminders are gated by application logic until 08:00 Tehran; the next actual morning delivery is not claimed to have been observed in this evening session.
- Hosted outbox contains 33 final Disabled historical admin rows (15 registration, 18 review; created Nov 30–Dec 2). They were retained and not replayed. No pending/sending/failed rows were observed at completion. Existing real business events after activation use the enabled templates; no synthetic business event was inserted into the hosted DB.
- HTTPS root/Login/register/serviceworker returned 200, anonymous Seller redirected to Login, and web.config/appsettings remained publicly 404. Scheduled runtime status and provider delivery were checked separately. Operational task is active; private last-run.json/stdout/stderr remain outside httpdocs and Git.

## Brand types and last-role removal — 2026-12-05
- Fixed Admin EditUser persisting role removal only when replacements existed. Profile and role replacement now use one transaction and unconditional final SaveChanges; null/empty selections remove the last role. Duplicate role IDs are collapsed.
- Replaced category-table-driven brand lists with three immutable groups derived from MainBrand.Alominum/UPVC/Yaragh. Multi-flag brands appear in each applicable group. Seller/admin product brand selection, site menus and name search share this grouping; original brand/product IDs remain unchanged.
- Removed category read API, controller loads and admin create/edit dropdown. Existing type checkboxes remain the source of classification. Legacy BrandCategories/BrandCategorId schema is retained inert for compatibility/rollback, without destructive shared migrations.
- `tests/BrandRoleChecks` passed against a disposable local SQL database with real migrations: last-role null/empty removal, replacement/deduplication, injected-save rollback, empty category table, three-group/multi-flag/deleted-brand/search/menu/cancellation checks. No live DB/SMS used, no deployment performed. See spec 0015 for scope/evidence.

## Admin user role filter — 2026-12-05
- Admin/User/Index now loads active role options through the existing GetSelectRolesList service and accepts optional RoleId. All roles leaves existing results unchanged; changing role resets Page to 1 and existing form-based pagination retains selection.
- UserRepository.FilterUsers applies an EXISTS predicate before pagination, requiring a non-deleted Role/UserRole. Admin includes IsAdmin accounts, consistent with current permission and notification rules. Multi-role or duplicate assignments do not duplicate user rows. Unknown/deleted role ids return no matches; seller-side list behavior is unchanged.
- Extended BrandRoleChecks with real isolated SQL tests for all roles, Admin/Seller, IsAdmin, removed assignments, multi-role uniqueness, combined name/mobile filters, invalid roles and filtered count/pagination. Release runner exits 0; affected Razor view compiled. No production data changes or deployment. Spec 0016 records evidence.

## Seller profile requirements and completion guidance — 2026-12-06
- Branch `codex/feature/ux-02-seller-profile-requirements` from verified UX-01 commit `6c6dd62920afe86d6e7807eb4e493a04dce11095`; `develop` did not contain UX-01. The UX-01 branch was not modified.
- Required/optional field labels now follow server rules. Initial documents remain required; edit replacements are optional and existing files are preserved. Initial-form errors are field-specific, with a clear reselect message for missing files; text and location values are retained.
- The owner store-management page renders a saved-data checklist separating required information/documents, optional links, optional work samples and support-review status. The progress percentage is labelled as profile completion including optional sections and is not an approval/submission indicator.
- UX-01 saved-profile wording changed to "required information saved"; link/work-sample labels are optional. A saved profile uses a neutral "saved" header badge. The remaining optional-save/review-transition issue is resolved in WF-01 (spec 0018).
- Follow-up from `c8ae1b95b83e22430f2e714b51f9a95a12886799`: added owner-scoped `FillOwnerPersonalInfoViewModel` that includes `WaitingForCompleteInfoFromSeller` and requires `Market.UserId`. The legacy `FillListOfPersonalInfoViewModel` remains filtered for admin/site/test consumers. The management card, saved-profile summary and progress notice now link to `ListOfPersonalInfo` with «مشاهده و ویرایش اطلاعات». Opening the profile is read-only; saving keeps the existing review transition.
- Evidence: solution build 0 errors; SellerDashboardChecks passed with Edge for labels, invalid-form preservation, optional edit files, checklist, management-to-populated-edit navigation, saving without replacement, owner/employee separation and 360px; SmsLoginChecks `db-only` passed on isolated LocalDB with owner read of a WFC profile without optional sections, employee denial, no state/outbox mutation on read, legacy read still filtered, and document names preserved on save without replacement.
- Spec numbering collision exists from concurrent work: this branch contains both `0019-seller-status-next-step` and `0015-brand-types-and-role-removal`; UX-02 uses `specs/0017-seller-profile-requirements`. Resolve numbering before merge.

## WF-01 explicit seller submission — 2026-12-06
- Branch `codex/feature/wf-01-explicit-seller-review-submission` from verified UX-02 commit `3ceecefb309e58a66fc287e11728236e6b12c0e1`; `develop` did not contain UX-02.
- The owner profile page is a three-step wizard (info/documents, links, work samples) with all step titles, current-step state, client-side navigation preserving text/document selection, a fixed action bar above mobile navigation, and a confirmation modal for «ارسال نهایی اطلاعات».
- Server: `UpdateSellerPersonalInfoFromSellerPanel` accepts `submitForReview`; draft saves for `WaitingForCompleteInfoFromSeller`/`Rejected` no longer transition. `SellerReviewTransition.ApplyAsync` no-ops for those states unless forced; forced submission uses a market-row UPDLOCK, idempotent same-cycle handling, atomic profile+market+outbox update, new cycle after rejection, and `ReviewSubmittedAtUtc`.
- Added nullable `Market.ReviewSubmittedAtUtc` and migration `20261206125912_AddSellerReviewSubmittedAt`; applied only to disposable LocalDB. Generated SQL in ignored `artifacts/wf-01-review-submitted-at.sql`.
- UX-01 summary now shows the actual submission time for the in-review state; initial profile save redirects to the wizard.
- Review follow-up: no-profile owners enter the three-step wizard directly; the first explicit submission creates the profile and documents, transitions and queues in one transaction without optional sections. Final submission eligibility is derived from the owned Market state inside the transaction before profile/file writes; active/approved stores are rejected with or without a profile. Pending repeats are idempotent. Existing profiles in non-submittable states show a visible «ذخیرهٔ تغییرات» action using `submitForReview=false`; active re-review remains WF-04. Automatic cycles store no explicit time; only forced submissions set `ReviewSubmittedAtUtc`.
- Evidence: solution build 0 errors (22.66s final incremental); SellerDashboardChecks Edge 155.98s with wizard/modal/navigation/validation/360px/no-profile/normal-save checks; SmsLoginChecks `db-only` 171.10s with draft silence, optional-save silence, first-profile submission, active/approved rejection with/without profile, explicit queue/time, automatic-time-null, idempotent/concurrent checks, rejection resubmission, employee denial and migration upgrade. Full SMS HTTP/browser phase not run.
- Open: spec numbering collision remains; active-store re-review remains WF-04.
- Early-review regression follow-up: no remote release branch/PR contained the reviewed `ff86164...`; `master`/`develop` lacked WF-01, so a release candidate SHA was not confirmed. Focused LocalDB tests with a real queue on `WaitingForCompleteInfoFromSeller` and `Rejected` showed draft save, link, modal sample and the shared video/cheque transition leave state/cycle/time/review-outbox unchanged; Edge tracking showed step navigation and modal cancel send no submit POST. The reported early-entry behavior did not reproduce; no product logic was changed. Regression tests/spec are on `codex/fix/wf-01-early-review` (solution build 7.39s; Edge 65.60s; LocalDB db-only 47.28s).

- Ordinary seller profile save is available on all three steps for eligible existing profiles. Its confirmation dialog preserves the ordinary-save intent. Edge SellerDashboardChecks verified cancel from every step produces zero profile POSTs and confirm produces one successful POST. Production deployment was not part of this change.

## WF-02 first implementation slice
- Admin decision writes market/profile together, validates rejection reason and tariff, and requires antiforgery. Approval of a first explicitly submitted profile with zero tariff creates one free 30-day entitlement starting at approval. Isolated SmsLoginChecks db-only passed including repeated approval and both persisted statuses. Admin status badge labels/colors improved. First-month settings, positive prepayment, receipt reconciliation and comprehensive admin UX remain pending. No production changes.

### WF-02 first-month seller activation

- The site setting defaults to zero. First explicit submission snapshots the first-month fee. A verified prepayment survives rejection, does not open seller access, and starts the first 30-day period only after approval. An approved unpaid first month uses the seller-specific amount.
- First-month checkout is separate from legacy renewal. Verification matches the owner, store, amount and saved ZarinPal authority, and duplicate callbacks preserve the original receipt and period. An issued authority locks the quote while it remains outstanding.
- The admin queue separates case status, first-month payment and last submission, and combines the two approved/payment-pending labels. The underlying enum is unchanged.
- Migration: 20261207200943_AddSellerFirstMonthPayment. Isolated SQL checks cover zero-fee activation, both payment/approval orders, receipt preservation, cancellation, ownership and replay with an offline gateway.

- The admin seller queue shows the seller avatar again. The case page supports explicit status changes outside the review queue, rejects stale status/cycle submissions, and requires a valid entitlement for direct activation. First-month approval remains responsible for creating the initial entitlement.

## Inquiry product quotas (INQ-27) — 2026-12-22
- Owner approved removing all seller-type product quantity ceilings for inquiry pricing. Both ProductService preflight methods now retain their existence checks without counting products. Brand/material selection, active-store creation, pricing validation and ownership rules are unchanged. No schema change or deployment.
- Added isolated InquiryOwnershipChecks regression for all three seller types, positive persisted rates and invalid brands/inactive-store creation. CI compiles the runner; isolated SQL/browser acceptance remains pending.

## Unified website and PWA branding — 2026-12-26
- New approved 3D wooden open-door/four-pane-window brand source is stored in branding/panjerehyab-icon.png. Public, account, admin, seller, user and legacy shop document heads use a shared versioned favicon/touch/manifest partial.
- iOS failure traced to the missing homepage Apple Touch Icon and the absent relative path on other public layouts. The web root now contains opaque 180x180 Apple Touch icons; the unchanged manifest includes opaque 192/512/1024 any and separate 512/1024 maskable PNGs. Service worker cache revision bumped. Old referenced icon filenames remain valid.
- No database or SMS changes; no new dependencies. Native Android icon and market listing are separate release steps. iOS installation is not device-tested; existing shortcuts may need re-addition to refresh their cached icon.

## Percentage pricing — 2027-01-02
- Spec 0024 records seller first-selection UX, global markup and per-brand-part/glass overrides.
- Effective precedence: percentage-mode manual override > special markup > global markup; overall Manual retains legacy tables. Duplicate products with the same store owner/brand share percentage exceptions.
- Reference rates and pricing revision are SQL-backed. Each pricing write increments the revision in its own transaction, and readers retry if it changes during a read. No Redis or persisted price fan-out is needed. The additive migration defaults existing markets to Manual and has a nullable first-selection timestamp.
- The pricing branch is not a production release. Base commit 19eeb861 passed GitHub Actions run 53309196338, including disposable LocalDB ownership/concurrency/persistence and actual effective inquiry amount/tariff checks. UI refinement now adds compact RTL choice cards, live decimal previews, Persian digit normalization, searchable/filterable prices, responsive admin cards and scroll-back to edited item. Local Release build, 29 offline rule/transition/migration-script checks and 32 actual Razor browser fixture assertions passed. Final exact-commit CI is required before integration/release.
