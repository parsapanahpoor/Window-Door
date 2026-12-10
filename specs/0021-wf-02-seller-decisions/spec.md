# WF-02 Seller review decisions and first month activation

Status: Implemented in the working tree.

- Add an admin-editable first-month tariff, default zero. Snapshot it for a new seller on first submission.
- A positive first-month tariff opens payment after submission. A verified receipt is bound to the owner, store and quoted amount; it survives rejection and resubmission. An outstanding quote must be reconciled before a competing approval changes the amount.
- Approval activates after verified payment or with a zero final tariff; otherwise it opens payment for the seller-specific amount. One initial entitlement starts on activation. Paid sellers' editable tariff is for renewal.
- Keep existing persisted status values. Group approved/unpaid statuses in the admin display and separate payment and profile review information. Use focused approve/request-correction actions and comprehensive filters.
- Integration acceptance includes both event orders, zero and positive tariffs, cancellation, rollback, duplicate callbacks, concurrent decisions, rejection/resubmission and legacy accounts. Use isolated SQL and an offline payment provider.
- Decisions require antiforgery and the current review cycle. Approval updates both states and creates entitlement in the same transaction. An already issued payment authority keeps its quoted amount until settlement; the callback status is not proof of cancellation.
