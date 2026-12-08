import { Injectable } from '@angular/core';
import { AiOperationsApi as RestaurantAiOperationsApi } from '../../../../../../src/app/features/platform-ai/ai-operations-api';
import type { Budget, BudgetScope, PolicyChange, Reconciliation } from '../../../../../../src/app/features/platform-ai/ai-operations-api';

export type {
  AuditEntry, Budget, BudgetScope, Dashboard, DeferredJob, Operation, Page, PolicyChange,
  Reconciliation, ReportFilters, RestaurantLabel, RestaurantUsage,
} from '../../../../../../src/app/features/platform-ai/ai-operations-api';

const mutationHeaders = { 'X-Platform-Request': '1' };

@Injectable({ providedIn: 'root' })
export class AiOperationsApi extends RestaurantAiOperationsApi {
  protected override readonly reports = '/api/v1/platform/ai-operations';
  protected override readonly budgets = '/api/v1/platform/ai-budgets';

  override updatePolicy(scope: BudgetScope, period: string, restaurantId: string, change: PolicyChange) {
    return this.http.post<Budget>(`${this.budgets}/policies/restaurant`, change, {
      params: this.policyParams(scope, period, restaurantId), headers: mutationHeaders,
    });
  }

  override reconcile(id: string, change: Reconciliation) {
    return this.http.post(`${this.budgets}/operations/${encodeURIComponent(id)}/reconcile`, change, {
      headers: mutationHeaders,
    });
  }
}
