# Platform AI operations dashboard

The dashboard is at `/platform/ai-operations`. Sign in using an existing platform account. Restaurant administrators continue using the restaurant console. Provision the existing platform roles through trusted Identity administration. All three AI platform roles can read, `PlatformAiBudgetAdministrator` can change policies, and `PlatformAiBudgetReconciler` can reconcile operations. The API checks these roles independently of Angular routing.

## Reading the reports

- Reports use UTC calendar dates, with the displayed through date included. The API accepts an exclusive end and a range of at most 366 days. Operation dates use the dispatch time when available and the request time otherwise. Individual timestamps display in the browser's local time.
- Known estimates combine matching-currency settled reservations and matching-currency legacy estimates from operations without reservations. Historical pricing snapshots stay in the existing ledger. Confirmed releases, unverified conversions, and unknown amounts are excluded from known spending. Unknown costs have their own count. A blank amount means a verified number is unavailable.
- Open exposure shows known amounts on open reservations. Uncertain amounts are a subset of open exposure. Whole-month budget capacity separately includes carried exposure and uses Phase 4B accounting for the month containing the last day of the report. Reporting filters apply to the usage figures. Capacity and budget policy always apply to the entire accounting scope. A policy retains its original currency. If it differs from the reporting currency, remaining capacity is unavailable.
- Directory search covers restaurant names. Its spending and last-activity columns follow the report filters. Policy, capacity and status reflect the entire accounting month. Budget status includes spending, token and operation limits, as well as unresolved exposure. Opening a restaurant scopes reporting, alerts and deferred jobs to it. Financial record histories are scoped to the selected dates.
- The model breakdown displays the top 24 categories by operation count. The distribution chart displays up to 12 restaurants by known estimate and operation count. These limits keep dashboard payloads bounded. The ledger, event, restaurant and deferred lists are paginated. Reports are live, separately executed database reads and may differ briefly during concurrent settlement. Enforcement uses the existing transactional budget path.
- Reconciliation uses the existing settlement decisions and audit stream. The dashboard sends a version of the observation it displayed. The backend verifies that version in the settlement transaction, checks whether the attempt is still active, and deduplicates repeated decisions. Older 4B callers may use the original request body and retain the existing state, lease and idempotency checks. Enter a supporting reference when available. Confirm no charge only after checking trusted provider records.

## Deployment

1. Apply the Phase 4B migrations, followed by `AddAiOperationsReportingIndex`, which indexes the audit event timestamp and identifier.
2. Confirm the accounting currency, prices, FX rates, model bounds and enforcement mode are configured for all workers. Enforcement mode and warning thresholds remain deployment configuration.
3. Provision platform roles and verify least privilege with separate reader, manager and reconciler accounts. Check the reporting date range, then verify a real provider invoice separately if using the data for finance.

The dashboard estimates costs for operations and budgeting. Subscription billing can later use a separately reconciled provider invoice, with its own commercial and taxation rules. No dashboard total is an invoice or a charge to a restaurant.
