# Admin user role filter
Status: Verified

## Acceptance criteria
- Optional RoleId filters Admin/User/Index by an active role and non-deleted UserRole assignment; no selection preserves existing results. Multi-role users appear once.
- Admin selection includes IsAdmin accounts, consistent with existing permission/notification semantics. Unknown/deleted role ids return no matches.
- Active roles populate an accessible dropdown with All roles; selection composes with existing name/mobile/date/order filters and remains in pagination submissions. Changing role resets the page to one.
- Real isolated SQL tests cover role selection, removed assignments/roles, IsAdmin, multi-role uniqueness, combined filters and paging. Compile affected Razor view. No migration or production validation.

## Design/tasks
Reuse IUserService.GetSelectRolesList for controller options. Add nullable RoleId to existing filter model and an EXISTS predicate before pagination in UserRepository.FilterUsers only. Preserve seller-side filtering and authorization. Add regression evidence and update memory.

## Evidence — 2026-12-05
`dotnet run --project tests/BrandRoleChecks -c Release --no-restore` exits 0. Real SQL migration-backed disposable database tests pass for: all roles, active Admin and Seller assignments, IsAdmin-only account, removed assignment exclusion, multi-role/duplicate-assignment uniqueness, combined username/mobile search, unknown/deleted role ids, filtered count and page 1/2. Existing role-edit/brand checks also pass. Build includes the changed Admin Razor view. No hosted database, SMS, migration or deployment used. Browser interaction was not performed.