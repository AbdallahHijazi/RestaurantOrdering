# AI translation usage accounting

OpenAI calls for translation generation and semantic evaluation are independent operations. Each dispatch reserves a row in `AiUsageOperations` before HTTP. The row's GUID is sent as `X-Client-Request-Id` in its 32-character hexadecimal form. OpenAI's `x-request-id` and response ID are stored when present and well formed. The correlation header is useful for investigation. It does not guarantee exactly-once external processing or charging. See the [OpenAI request identification documentation](https://developers.openai.com/api/reference/overview#supplying-your-own-request-id-with-x-client-request-id).

Both operations share a translation job and a server-generated attempt ID. A new attempt receives a new ID and the next job-relative ordinal even when a job's retry counter is reset. Retries of a ledger write reuse the same operation key, while a new dispatch receives a unique key. A composite foreign key requires the recorded restaurant to own the referenced job. The existing worker claim is checked before dispatch. Applying a successful publication, review, rejection, or failure to the job records the corresponding disposition in the same job transaction. Provider usage is finalized in a separate transaction so a failed publication or lost lease cannot undo the provider observation. A missing disposition means the job did not commit a disposition for that attempt.

## Prices and usage

The configuration section is `TranslationProvider:UsagePricing:Prices`. An empty price list is valid. Each entry matches provider, reported model (requested model if omitted), and observed service tier exactly. Omit `ServiceTier` only for an explicit price for responses without a reported tier. The latest version effective at the UTC reservation timestamp is selected. An example using synthetic identifiers and rates follows.

```json
{
  "TranslationProvider": {
    "UsagePricing": {
      "Prices": [
        {
          "Provider": "OpenAI",
          "Model": "synthetic-example-model",
          "ServiceTier": "default",
          "Version": "example-001",
          "EffectiveFrom": "2026-01-01T00:00:00Z",
          "Currency": "USD",
          "InputPerMillion": 2.0,
          "CachedInputPerMillion": 0.5,
          "OutputPerMillion": 4.0
        }
      ]
    }
  }
}
```

Use `CacheWrite30MinutePerMillion` and `CacheWrite12HourPerMillion` when the selected model charges separately for writes. Rates use `decimal(16,8)`. The ledger stores the effective version, currency, rate snapshot and the cost rounded to 12 decimal places in `decimal(24,12)`. It uses uncached input, cached reads, cache writes, and output. Reasoning tokens are informational and already included in output. A cost stays null when the price or billable breakdown is missing or inconsistent. An explicit configured zero rate is valid. Invalid or duplicate price entries are rejected at startup. Updating the catalog does not recalculate preserved rows. Sources for the provider fields and formula are the [Responses API](https://developers.openai.com/api/reference/resources/responses/methods/create/) and the [prompt caching guide](https://developers.openai.com/api/docs/guides/prompt-caching).

An operation can contain a complete provider report, a partial provider report, or unknown usage. The ledger preserves observed counts and never infers missing token counts. Provider-reported counts and locally estimated costs are separate from actual invoiced cost. Currency groups stay separate. NoOp and Azure keep their existing translation behavior and do not synthesize ledger entries. The ledger stores no prompts, translation text, credentials, request authorization headers, or customer data.

## Authorization and aggregation

`GetRestaurantAiUsageQuery` uses the existing restaurant ownership pipeline. `GetPlatformAiUsageQuery` requires an authenticated identity with the server-issued `PlatformAiUsageReader` role and can query the platform or one tenant. This role is outside restaurant staff assignments. Phase 4A consumes a trusted role claim without provisioning role memberships or exposing HTTP access. Queries group recorded operations by UTC day or month, provider, model, service tier, operation and currency. They return recorded totals, estimates where available, incomplete and pending counts, and retry consumption. The result uses null when a group contains no known token total or cost.

## Deployment and uncertain outcomes

Apply `AddAiTranslationUsageLedger` before starting the matching API and translation worker. The migration adds a table, indexes and the tenant/job key constraint. Keep audit data when deploying newer binaries. The table's foreign keys restrict hard-deletion of a metered job or restaurant so that ordinary deletion cannot cascade into accounting history.

Before HTTP, the worker persists a reservation and then records dispatch authorization once while its job lease is valid. Failure of either write prevents dispatch. A pending reservation with no dispatch timestamp never reached HTTP. A pending operation with a dispatch timestamp may have reached the provider. A crash or ambiguous database commit between marking dispatch and starting HTTP can also leave that marker. A completed operation stores the observed outcome and any usage returned. Aggregates flag uncertain dispatches and outcomes for reconciliation.

After HTTP, SQL Server retries transient ledger writes with the same operation ID. If completion remains unavailable, the worker reports the operation ID and the row stays pending unless its completion actually committed. Recovering the worker lease may start a new paid attempt. For timeouts, missing acknowledgements, or lost responses, use the client request ID and any provider request ID for reconciliation. The ledger cannot determine a charge or recover an unobserved usage payload by itself. The schema supports future quotas and platform reporting, including decisions for unknown usage. Phase 4A applies no quotas and creates no invoices.
