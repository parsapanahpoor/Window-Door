# Brand type grouping and role removal
Status: Verified

## Requirements and acceptance criteria
- AC1: Admin editing a user can remove the last role with null or empty selections; success is returned only after persistence. Account and role writes commit atomically.
- AC2: Seller/admin product brand selection and site brand menus use exactly three fixed groups: Aluminium, UPVC, UPVC/Aluminium hardware, derived from Alominum/UPVC/Yaragh flags. Multi-type brands appear in each applicable group. Deleted brands are excluded; search and ordering remain supported. Existing product/brand identities are unchanged.
- AC3: Brand create/edit has no category dropdown or category-table lookup; existing type checkboxes control grouping. No CRUD or synthetic category rows are needed.
- AC4: Isolated SQL regression checks cover last-role removal, role replacement, failure rollback, empty category table, multi-type flags, deleted brands, search and menu consistency.

## Design and safety
Preserve service boundaries. Use a single account-edit transaction and unconditional final SaveChanges. Group a single cancellable ordered brand query in memory using fixed immutable group definitions. Remove category read API and category-dependent DTO/view contracts. Legacy BrandCategories table and BrandCategorId column remain inert for rollback/schema compatibility; no runtime category reads/writes and no destructive shared migration. A separate reviewed schema cleanup can remove them later. No production data changes or deployment in this task.

## Tasks
Implement AC1/AC2/AC3, run isolated SQL checks and Release Razor build, inspect diff, record evidence.

## Evidence — 2026-12-05
- `dotnet run --project tests/BrandRoleChecks -c Release`: exit 0. Disposable SQL Server database created via real migrations and deleted in finally; no production DB/SMS used.
- Real UserService: null and empty role submissions remove the last role after fresh-context reload; replacement deduplicates selected roles; injected SaveChanges failure preserves both old profile and role rows.
- Real BrandService: empty category table, exactly three groups, multi-flag brands in relevant groups, deleted-brand exclusion, trimmed name search, site/product agreement and cancellation all pass.
- Release compilation includes the affected Razor views. No browser interaction or production deployment claimed.
- Legacy table/column remain mapped for compatibility with the deployed schema and migration snapshot, but category lookup and assignment UI/service APIs are retired. Physical removal is intentionally outside this safe runtime replacement.