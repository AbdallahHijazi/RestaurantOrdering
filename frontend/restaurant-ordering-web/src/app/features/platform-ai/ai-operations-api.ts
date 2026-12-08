import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API_BASE_URL } from '../../core/config/api-config';

export interface ReportFilters {
  from: string;
  to: string;
  restaurantId: string;
  provider: string;
  model: string;
  category: string;
  outcome: string;
  financialState: string;
}

export interface Page<T> {
  items: T[];
  pageNumber: number;
  totalCount: number;
  totalPages: number;
  hasNextPage: boolean;
  hasPreviousPage: boolean;
}

export interface RestaurantLabel { id: string; nameAr: string; nameEn: string | null }
export interface Totals {
  operations: number;
  blocked: number;
  unknownCost: number;
  uncertain: number;
  incompleteUsage: number;
  tokens: number | null;
  estimatedCost: number | null;
  retryCost: number | null;
  reserved: number | null;
  uncertainReserved: number | null;
  overrun: number | null;
}
export interface SeriesPoint { label: string; totals: Totals; labelAr?: string | null }
export interface ModelTotal { provider: string; model: string; category: number; totals: Totals }
export interface Dashboard {
  currency: string | null;
  totals: Totals;
  daily: SeriesPoint[];
  monthly: SeriesPoint[];
  models: ModelTotal[];
  categories: SeriesPoint[];
  restaurants: SeriesPoint[];
  restaurant: RestaurantLabel | null;
  capacity: { budget: Budget; remaining: number | null };
  thresholds: number[];
}
export interface Limits {
  mode: number;
  spendingLimit: number | null;
  tokenLimit: number | null;
  operationLimit: number | null;
  spendingLimitExact: string | null;
  tokenLimitExact: string | null;
  operationLimitExact: string | null;
}
export type BudgetScope = 'Platform' | 'RestaurantDefault' | 'Restaurant';
export interface Budget {
  address: { scope: number; period: string; restaurantId: string | null };
  enforcementMode: string;
  currency: string | null;
  policy: Limits | null;
  policyPeriod: string | null;
  policyScope: number | null;
  policyCurrency: string | null;
  version?: string;
  warningThresholds: number[] | null;
  balance: { consumed: number; reserved: number; carried: number; tokens: number; operations: number; unknownExposure: number; uncertain: number } | null;
}
export interface RestaurantUsage {
  restaurant: RestaurantLabel;
  policy: Limits | null;
  policyScope: number | null;
  estimatedCost: number | null;
  reserved: number | null;
  remaining: number | null;
  utilization: number | null;
  status: number;
  lastActivity: string | null;
  reconciliationCount: number;
  currency: string | null;
}
export interface Operation {
  id: string;
  restaurant: RestaurantLabel;
  jobId: string;
  category: number;
  provider: string;
  model: string;
  attempt: number;
  requestedAt: string;
  authorizedAt: string | null;
  dispatchedAt: string | null;
  providerRequestId: string | null;
  outcome: number;
  usageStatus: number;
  tokens: number | null;
  inputTokens: number | null;
  outputTokens: number | null;
  state: number;
  decision: string | null;
  cost: number | null;
  sourceCost: number | null;
  sourceCurrency: string | null;
  reserved: number | null;
  overrun: number | null;
  currency: string | null;
  reconciliationVersion: string | null;
}
export interface AuditEntry {
  restaurant: RestaurantLabel | null;
  event: { id: string; kind: number; scope: number; operationId: string | null; actorId: string | null;
    period: string; occurredAt: string; threshold: number | null; reason: string | null; details: string | null };
}
export interface DeferredJob {
  jobId: string;
  restaurant: RestaurantLabel;
  locale: string;
  scope: number | null;
  reason: string | null;
  deferredAt: string | null;
  nextAttemptAt: string | null;
  status: number;
}
export interface PolicyChange {
  mode: number;
  spendingLimit: string | null;
  tokenLimit: string | null;
  operationLimit: string | null;
  reason: string;
}
export interface Reconciliation {
  action: number;
  reason: string;
  evidence: string | null;
  expectedVersion: string;
}

@Injectable({ providedIn: 'root' })
export class AiOperationsApi {
  protected readonly http = inject(HttpClient);
  protected readonly reports: string = `${API_BASE_URL}/api/v1/admin/ai-operations`;
  protected readonly budgets: string = `${API_BASE_URL}/api/v1/admin/ai-budgets`;

  overview(filters: ReportFilters): Observable<Dashboard> {
    return this.get<Dashboard>('overview', filters);
  }

  restaurants(filters: ReportFilters, page: number, search: string, status: string, sort: string, minimumSpend: string) {
    return this.get<Page<RestaurantUsage>>('restaurants', filters, { page, search, status, sort, minimumSpend });
  }

  operations(filters: ReportFilters, page: number, view: number) {
    return this.get<Page<Operation>>('operations', filters, { page, view });
  }

  events(filters: ReportFilters, page: number, kind = '', scope = '') {
    return this.get<Page<AuditEntry>>('events', filters, { page, kind, scope });
  }

  deferred(filters: ReportFilters, page: number) {
    return this.get<Page<DeferredJob>>('deferred', filters, { page });
  }

  policy(scope: BudgetScope, period: string, restaurantId: string): Observable<Budget> {
    return this.http.get<Budget>(`${this.budgets}/policies/${scope}`, { params: this.policyParams(scope, period, restaurantId) });
  }

  updatePolicy(scope: BudgetScope, period: string, restaurantId: string, change: PolicyChange): Observable<Budget> {
    return this.http.put<Budget>(`${this.budgets}/policies/${scope}`, change, { params: this.policyParams(scope, period, restaurantId) });
  }

  reconcile(id: string, change: Reconciliation): Observable<unknown> {
    return this.http.post(`${this.budgets}/operations/${encodeURIComponent(id)}/reconcile`, change);
  }

  private get<T>(path: string, filters: ReportFilters, extra: Record<string, string | number> = {}) {
    const params = new HttpParams({ fromObject: Object.fromEntries(
      Object.entries({ ...filters, ...extra }).filter(([, value]) => value !== ''),
    ) });
    return this.http.get<T>(`${this.reports}/${path}`, { params });
  }

  protected policyParams(scope: BudgetScope, period: string, restaurantId: string): Record<string, string> {
    return scope === 'Restaurant' ? { period, restaurantId } : { period };
  }
}
