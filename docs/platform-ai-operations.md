# Platform Admin AI Operations

Open /admin/ai-operations on the authorized Platform Admin application. The restaurant application and its existing API keep their current routes and authentication.

## Assign access

Use the offline API command with the normal Platform Identity configuration and an existing active platform account's ID. Restrict execution and SQL credentials to trusted deployment operators. Check the configured PlatformConnection before running the command. The command only accepts an explicit AI role and never creates an account.

```powershell
dotnet run --project src/RestaurantOrdering.Api -- --grant-platform-ai-role <account-id> PlatformAiObserver
```

| Role | AI permissions |
| --- | --- |
| PlatformAiObserver | Read reports, alerts, deferred work and budget policies |
| PlatformAiBudgetOperator | Read and change restaurant budget policies |
| PlatformAiSettlementOperator | Read and reconcile unresolved financial operations |

Use distinct accounts for budget control and settlement. Existing sessions must authenticate again after their effective permissions change. Existing platform roles receive no AI grants automatically.

## Accounting controls

Set TranslationProvider__Budgets__Mode=Enforced in the deployment configuration and verify the mode in the Budgets tab before allowing commercial AI traffic. The mode affects every restaurant and is controlled by the deployment operator. Set the accounting currency, configured model bounds, approved pricing and versioned exchange rates. Validate platform and restaurant policies on the same SQL Server used by the worker. With ObserveOnly the worker records decisions and can still dispatch. Disabled bypasses budget authorization.

The Budgets tab writes only restaurant policies. A suspended policy blocks authorized dispatch in Enforced mode. Inherit restores the effective default. Use the period displayed by the UI and confirm the specific restaurant, limit and audit reason before applying a change. A 409 requires reloading the policy and confirming again. Reconciliation likewise requires the current operation version and a reason. Confirm no provider charge only when verified against provider records.
