import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AiOperationsApi } from './ai-operations-api';

describe('Platform AI Operations API', () => {
  const filters = {
    from: '2026-11-01', to: '2026-12-01', restaurantId: 'restaurant', provider: '', model: '',
    category: '', outcome: '', financialState: '',
  };
  let api: AiOperationsApi;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    api = TestBed.inject(AiOperationsApi);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('reads the isolated platform report and keeps restaurant and period filters', () => {
    api.operations(filters, 3, 1).subscribe();
    const { request } = http.expectOne(candidate => candidate.url === '/api/v1/platform/ai-operations/operations');
    expect(request.method).toBe('GET');
    expect(request.params.get('restaurantId')).toBe('restaurant');
    expect(request.params.get('from')).toBe(filters.from);
    expect(request.params.get('to')).toBe(filters.to);
    expect(request.params.get('page')).toBe('3');
    expect(request.params.get('view')).toBe('1');
    expect(request.params.has('provider')).toBe(false);
  });

  it('sends the read version with the budget mutation and never sends a restaurant admin request', () => {
    const change = {
      mode: 1, spendingLimit: '0.000000000001', tokenLimit: '0', operationLimit: null,
      reason: 'Approved limit', expectedVersion: 'A'.repeat(64),
    };
    api.updatePolicy('Restaurant', filters.from, filters.restaurantId, change).subscribe();
    const call = http.expectOne(candidate => candidate.url === '/api/v1/platform/ai-budgets/policies/restaurant');
    expect(call.request.method).toBe('POST');
    expect(call.request.headers.get('X-Platform-Request')).toBe('1');
    expect(call.request.params.get('restaurantId')).toBe('restaurant');
    expect(call.request.body).toEqual(change);
    call.flush({});
  });

  it('sends a separate settlement request with the current financial version', () => {
    const change = { action: 2, reason: 'Confirmed', evidence: 'Case 101', expectedVersion: 'B'.repeat(64) };
    api.reconcile('operation', change).subscribe();
    const call = http.expectOne('/api/v1/platform/ai-budgets/operations/operation/reconcile');
    expect(call.request.method).toBe('POST');
    expect(call.request.headers.get('X-Platform-Request')).toBe('1');
    expect(call.request.body).toEqual(change);
    call.flush({});
  });
});
