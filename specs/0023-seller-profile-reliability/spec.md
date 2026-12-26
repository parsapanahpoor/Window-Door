# Seller profile validation and document reliability
Status: Implementing; release gated by exact-head Windows CI and isolated database checks.

## Scope / acceptance
- Both legacy AddPersonalInfo and owner wizard use same-origin antiforgery-protected multipart fetch when JS is available; errors return 422 with field names/messages, leave DOM and File inputs intact. Non-JS HTML remains supported but cannot retain browser file selections.
- Client validates national-code syntax, required location selections, required document presence and size before transmitting. Server validates ownership, location relationship, all editable fields and image content independently. Only explicit wizard confirmation invokes final review.
- JPEG/PNG/WebP/HEIC/HEIF uploaded to seller profile normalize to metadata-free JPEG, 8 MiB each and 28 MiB total request limit (below default IIS 30,000,000 bytes), 25 MP and 8192 dimension limit, with server-side signature/decoder policy and field errors. New identity documents go outside wwwroot and only authorized record-specific routes resolve them. Legacy files remain where they are pending separately scoped privacy migration.
- National codes normalize Persian/Arabic digits and preserve leading zeros and 10-digit values. Existing int values convert to exact text, without guessing missing zeros; see docs/seller-national-code-migration.md. Guarded rollback refuses unrepresentable new values.
- No production DB/real SMS/payment calls in tests. No production deployment by CI.
- Release requires backup and reviewed idempotent migration, native dependency and hosting bitness verification, correct access permissions on private storage and explicit read/write smoke tests. Rollback must preserve new identifiers; do not run Down if non-roundtrippable. New private files cannot be served by old binaries, so retain backup and use a forward fix rather than silently restoring old code.

Privacy-safe rejection event records only action and whitelisted erroneous field names; actual durable production logging sink remains to be verified. No raw error strings, values, names or filenames are logged.
