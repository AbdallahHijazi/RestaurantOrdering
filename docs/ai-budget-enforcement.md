# AI translation budget enforcement

The budget service checks the platform and the originating restaurant together before authorizing each OpenAI request. Generation and evaluation are separate operations. SQL Server serializes authorization, settlement, policy changes and reconciliation through a transaction-owned application lock. A single reservation keyed to the Phase 4A operation counts against both scopes. Indexed ledger queries derive each scope's balance inside the same transaction. A denied request keeps an audit row without holding money or tokens.

## Enablement and pricing

Configure `TranslationProvider:Budgets`. The default mode is `Disabled`. Phase 4A usage metering continues. In `ObserveOnly`, reservations and would-block reasons are recorded and the requests may proceed. `Enforced` only dispatches when the inputs are priceable and both policies permit the operation. Invalid budget options block AI dispatch while the restaurant API remains available.

```json
{
  "TranslationProvider": {
    "Budgets": {
      "Mode": "ObserveOnly",
      "Currency": "USD",
      "Thresholds": [70, 85, 100],
      "ModelBounds": [
        {
          "Model": "synthetic-model",
          "MaximumBillableInputTokens": 100000,
          "CacheWriteBilling": "SeparatelyPriced"
        }
      ]
    }
  }
}
```

The model and number above are synthetic. Set the actual deployment's exact model and the verified maximum billable input for the entire request, including instructions, schema and provider framing. Use the model's published input or context envelope if prompt size alone cannot give a reliable upper bound. The request must fit the declared bound even when counted conservatively in serialized UTF-8 bytes. Budgeted requests use the default service tier and disable truncation. Configure the corresponding Phase 4A price, and use `IncludedInInput` only for a model without a separate cache-write charge. `SeparatelyPriced` requires both cache-write rates in the price entry. The upper reserve uses the highest applicable input rate for all bounded input tokens and the actual requested output cap for each operation. `TranslationProvider:OpenAI:AssessmentMaxOutputTokens` can set the evaluation cap independently. OpenAI includes reasoning tokens in the output cap and applies one input rate per token. See the [Responses API](https://developers.openai.com/api/reference/resources/responses/methods/create/) and [prompt caching guide](https://developers.openai.com/api/docs/guides/prompt-caching).

For a currency mismatch, configure an `ExchangeRates` entry with `FromCurrency`, `ToCurrency`, `Version`, `EffectiveFrom` and `Rate`. Each rate is accounting-currency units per source-currency unit. Keep effective rate entries available for reconciliation. Matching currencies use an identity rate. There is no live FX fallback. Reservations preserve the original price and FX snapshots. The ledger keeps source-currency usage cost, and the reservation keeps the converted amount and FX version. Missing conversion or usage holds the reservation and can block further dispatch if exposure is unquantifiable. Keep the accounting currency consistent across running workers. Changing it requires review of outstanding and current-period accounting before enforcement.

## Policies, periods and recovery

Use the first date of a UTC calendar month as the policy period. The effective policy is the latest applicable record. An explicit restaurant override takes precedence over the default, and `Inherit` restores the default. `Unlimited` removes the money ceiling and can still retain token and operation ceilings. `Suspended` blocks new automated translation. Both levels require an explicit applicable policy in enforced mode. Only current and upcoming policies can be written. Each modification retains an actor, reason and previous and new policy values in the audit stream.

Settlement uses the authorization month even when a response arrives in a later month. It releases the unused hold, preserves reported overruns, and retains reservations for unknown outcomes. Older unresolved exposure counts against later limits. Phase 4A usage recorded before budget rollout counts toward current spend when its cost is known in the accounting currency. Unknown or incompatible historical exposure is flagged for verification. The provider observation commits first. If the subsequent financial write fails, the worker can settle from the original observation while the amount remains reserved. It marks lapsed holds with no observation uncertain and keeps their exposure.

A budget denial releases the existing translation job's claim and defers the queued job until the next month without consuming a normal retry. Capacity-increasing policy changes and reconciliation wake relevant deferred jobs through that same queue. If generation reaches OpenAI but evaluation is blocked by budget, the next attempt regenerates the candidate through the existing provider flow. The ledger retains the cost of both generation attempts. A confirmed pre-dispatch cancellation releases its hold. A crash after authorization may leave an unresolved hold even if HTTP never reached the provider. Use the correlation IDs and trusted provider records when investigating.

## Administration

The route root is `/api/v1/admin/ai-budgets`.

| Method and path | Access and input |
| --- | --- |
| `GET policies/{scope}` | Platform reader. Use `platform`, `restaurantDefault` or `restaurant`, a `period`, and a `restaurantId` for the restaurant scope. The response includes the effective policy and relevant balances. |
| `PUT policies/{scope}` | Administrator. Same scope and period query. Body accepts mode, policy limits and required audit reason. |
| `GET operations` | Platform reader. Optional tenant, period and filter `all`, `blocked` or `uncertain`. Use `skip` and `take` for pages. Observe-only decisions appear in the blocked filter with a dispatch timestamp. |
| `GET events` | Platform reader. Optional tenant, period and pagination. Thresholds and exhaustion events are deduplicated per scope and period. |
| `POST operations/{operationId}/reconcile` | Reconciler. Supply an action and required reason. `UseRecordedUsage` settles existing provider metadata. `ConfirmNotCharged` requires external evidence and cannot suppress observed positive provider usage. |

The existing Identity initializer synchronizes `PlatformAiUsageReader`, `PlatformAiBudgetAdministrator` and `PlatformAiBudgetReconciler`. Provision memberships through trusted platform administration. All three can read, and the last two have separate write permissions. Restaurant staff management cannot assign these roles. Reconciliation stores the authenticated actor and reason. It can apply an effective server-side price to immutable token counts when both the model and tier were reported. The source-price version, source amount, currency and FX used to settle remain in the reservation, and the original observation is preserved. Reconciliation accepts no caller-supplied cost, usage or ownership fields. A valid late provider response after a release can still record a charge for the original period.

Apply `AddAiBudgetEnforcement` then `FinalizeAiBudgetSettlement` before starting matching API and worker instances. The follow-up adds nullable settlement snapshots and replaces the date constraint with an equivalent expression usable by the SQLite test model. Deploy consistently in `ObserveOnly`, establish the platform and restaurant default policies, specify overrides, verify model bounds and FX, and reconcile legacy uncertainty before switching all workers to `Enforced`. Keep API credentials in the existing secret mechanism. Monitor blocked, uncertain and overrun records. The estimate does not establish OpenAI invoiced cost or exactly-once charging. The admin API supplies data for Phase 4C reporting.
