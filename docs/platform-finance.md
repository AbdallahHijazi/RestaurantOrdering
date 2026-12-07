# Platform financial ledger

The commercial database keeps subscriptions as entitlement records and payments as receipts. Invoices store customer and plan snapshots, immutable invoice lines, and their currency. Financial entries append allocations, full allocation reversals, refunds, and credit notes. Balances are derived from those entries. The ledger does not process card payments or send funds.

## Access and operation

Grant a role to an existing active platform account using the offline operator command:

```sh
dotnet RestaurantOrdering.Api.dll --grant-platform-finance-role <platform-user-id> PlatformFinanceClerk
```

| Role | Access in addition to reading the ledger |
| --- | --- |
| PlatformFinanceReader | Read only |
| PlatformFinanceClerk | Record payments, create drafts, allocate credit |
| PlatformFinanceIssuer | Issue manual drafts |
| PlatformFinanceCorrector | Void eligible invoices, record credit notes, reverse allocations, verify opening credit |
| PlatformFinanceRefundOperator | Record refunds |
| PlatformFinanceExporter | Export statements, reports, and issued invoices as PDF |

The grant command operates on Platform Identity. Existing accounts receive no new role automatically. API mutations require a PlatformBearer identity, validated origin, and the platform request header. The finance API takes a GUID idempotency key and returns the original resource ID for a repeat by the same actor with the same payload. A successful financial write and its audit records commit together. Clients should retry an indeterminate write with the original key and payload. A conflicting write returns HTTP 409.

## Billing policy

Creating a non-trial subscription or explicitly renewing an existing subscription issues the contracted amount with a 30-day due date. The billing entry and subscription change are committed together. The subscription permission authorizes this fixed billing consequence. Manual issue, corrections, and refunds have separate grants. Payment does not activate, renew, suspend, or cancel a subscription. Changing a plan leaves issued invoices untouched. Corrections can reverse the original allocation and then credit an eligible outstanding invoice. A refund uses only the eligible unallocated payment balance.

Amounts are stored as decimals. Invoice lines round gross amounts, percentage discounts, and tax to the currency precision, with midpoint values rounded away from zero. Tax rates are explicit on each line. Reports group by currency and use UTC date boundaries. The application does not implement country-specific tax or e-invoicing obligations.

## Deployment and opening balances

Verify the application migrations on a backup before deploying through the existing migration command. Historical receipts keep their original amounts, dates and references and remain in collection totals. They start with zero spendable credit while pending review. An authorized finance corrector matches a receipt against the prior ledger and records the verified unused amount, the reconciliation reference and the reason. A fully settled receipt may be closed with zero approved credit. A unique record per receipt, the receipt version and the transaction prevent concurrent or repeated approval. The approved amount caps later allocations or refunds and creates no new receipt or revenue. Keep disputed balances pending. The data migration neither creates historical invoices nor approves credit.

Invoice downloads use the existing export grant. The API renders a fixed Typst template with structured invoice data and the bundled Cairo font, with Arabic RTL or English LTR selected by the interface language. The x86-64 production image includes checksum-pinned Typst 0.15.1. For local execution outside Docker, set `Commercial__Finance__TypstPath` to the checksum-verified Typst executable. The API returns a temporary service error when the renderer is unavailable or at capacity. PDF rendering requires no network access.

The Windows recovery test accepts the dedicated `(localdb)\RestaurantOrderingRecoveryTest` instance in addition to the default LocalDB instance. Use a test database prefix, as enforced by the fixture. The integrity check uses one worker and keeps the original timeout and integrity coverage.

Manual payment method identifiers can be configured under `Commercial:Finance:ManualPaymentMethods`. Keep card numbers, bank details, and credentials out of the reference and note fields. Receipt creation is the entry point for a future verified payment adapter. The adapter will need provider-specific signature verification and a durable mapping from unique provider event IDs to receipts before it can post funds to the ledger.
