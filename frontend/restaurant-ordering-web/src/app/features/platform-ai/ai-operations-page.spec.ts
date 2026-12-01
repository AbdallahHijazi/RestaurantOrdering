import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ApplicationRoles, getDefaultRouteForRole } from '../../core/auth/application-roles';
import { AuthService } from '../../core/auth/auth.service';
import { resolvePostLoginRoute } from '../../core/auth/safe-return-url.util';
import { LocaleService } from '../../core/localization/locale';
import { Budget, Dashboard, Operation, RestaurantLabel, Totals } from './ai-operations-api';
import { AiOperationsPage } from './ai-operations-page';

const label: RestaurantLabel = { id: '00000000-1000-4000-8000-000000000001', nameAr: 'مطعم البلد', nameEn: 'Town Kitchen' };
const totals: Totals = {
  operations: 16, blocked: 2, unknownCost: 1, uncertain: 1, incompleteUsage: 1, tokens: 1257,
  estimatedCost: 0.75, reserved: 0.12, uncertainReserved: 0.12, retryCost: null, overrun: null,
};
const budget: Budget = {
  address: { scope: 1, period: '2026-11-01', restaurantId: null }, enforcementMode: 'Enforced', currency: 'USD',
  policy: { mode: 1, spendingLimit: 10, tokenLimit: null, operationLimit: null, spendingLimitExact: '10',
    tokenLimitExact: null, operationLimitExact: null },
  policyPeriod: '2026-11-01', policyScope: 1, policyCurrency: 'USD', balance: null, warningThresholds: [70, 85, 100],
};
const dashboard: Dashboard = {
  currency: 'USD', totals, daily: [{ label: '2026-11-06', totals }], monthly: [{ label: '2026-11-01', totals }],
  models: [], categories: [], restaurants: [], restaurant: null, capacity: { budget, remaining: 8 },
  thresholds: [70, 85, 100],
};
const uncertain: Operation = {
  id: 'test-operation', restaurant: label, jobId: 'test-job', category: 1, provider: 'OpenAI',
  model: 'test-model', attempt: 2, requestedAt: '2026-11-01T02:30:00Z', authorizedAt: null, dispatchedAt: null,
  providerRequestId: null, outcome: 6, usageStatus: 1, tokens: null, inputTokens: null, outputTokens: null,
  state: 3, decision: null, cost: null, sourceCost: null, sourceCurrency: null,
  reserved: 0.12, overrun: null, currency: 'USD', reconciliationVersion: 'A'.repeat(64),
};
const page = <T>(items: T[], pageNumber = 1, totalPages = 1) => ({
  items, pageNumber, totalPages, totalCount: items.length, hasNextPage: pageNumber < totalPages,
  hasPreviousPage: pageNumber > 1,
});

describe('Platform AI operations', () => {
  let fixture: ComponentFixture<AiOperationsPage>;
  let http: HttpTestingController;
  let locale: LocaleService;
  let element: HTMLElement;
  let storedLocale: string | null;
  let documentLocale: { lang: string; dir: string };
  const roles = signal<string[]>([]);

  beforeEach(async () => {
    storedLocale = window.localStorage.getItem('restaurant-ordering.locale');
    documentLocale = { lang: document.documentElement.lang, dir: document.documentElement.dir };
    roles.set([ApplicationRoles.PlatformAiUsageReader]);
    await TestBed.configureTestingModule({
      imports: [AiOperationsPage],
      providers: [provideHttpClient(), provideHttpClientTesting(),
        { provide: AuthService, useValue: { tokenRoles: roles, logout: vi.fn() } }],
    }).compileComponents();
    locale = TestBed.inject(LocaleService);
    locale.setLocale('en');
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(AiOperationsPage);
    element = fixture.nativeElement;
    render();
  });

  afterEach(() => {
    if (storedLocale === null) window.localStorage.removeItem('restaurant-ordering.locale');
    else window.localStorage.setItem('restaurant-ordering.locale', storedLocale);
    document.documentElement.lang = documentLocale.lang;
    document.documentElement.dir = documentLocale.dir;
    http.verify();
  });

  function render() {
    fixture.detectChanges();
    TestBed.tick();
    fixture.detectChanges();
  }
  function endpoint(path: string) {
    return http.expectOne((req) => req.url.endsWith(path));
  }
  function button(text: string, scope: ParentNode = element) {
    const match = [...scope.querySelectorAll('button')].find((candidate) => candidate.textContent?.trim() === text);
    if (!match) throw new Error(`Button not found: ${text}`);
    match.click();
    render();
  }
  function respondOverview(data: Dashboard = dashboard) {
    endpoint('/overview').flush(data);
    endpoint('/restaurants').flush(page([]));
    endpoint('/events').flush(page([]));
    render();
  }
  function installDialogMock() {
    const dialog = element.querySelector('dialog')!;
    dialog.showModal = () => dialog.setAttribute('open', '');
    dialog.close = () => dialog.removeAttribute('open');
    return dialog;
  }

  it('renders loaded statistics, unknown values and chart values and follows locale direction', () => {
    expect(element.textContent).toContain('Loading operations data');
    respondOverview({ ...dashboard, totals: { ...totals, estimatedCost: null } });
    expect(element.querySelector('[data-testid=known-spend]')?.textContent).toContain('Unavailable');
    expect(element.textContent).toContain('1,257');
    expect(element.querySelector('app-ai-report-chart')?.textContent).toContain('0.75');
    expect(element.querySelector('main')?.getAttribute('dir')).toBe('ltr');
    locale.setLocale('ar');
    render();
    expect(element.querySelector('main')?.getAttribute('dir')).toBe('rtl');
    expect(element.textContent).toContain('غير متاح');
  });

  it('converts inclusive custom ranges to an exclusive UTC end across summary and alerts', () => {
    respondOverview();
    button('Custom range');
    fixture.componentInstance.rangeForm.patchValue({ from: '2026-10-22', through: '2026-11-12', model: 'model-x' });
    button('Apply filters');
    for (const path of ['/overview', '/restaurants', '/events']) {
      const request = endpoint(path);
      expect(request.request.params.get('from')).toBe('2026-10-22');
      expect(request.request.params.get('to')).toBe('2026-11-13');
      expect(request.request.params.get('model')).toBe('model-x');
      request.flush(path === '/overview' ? dashboard : page([]));
    }
    render();
    expect(element.textContent).toContain('No matching events');
  });

  it('uses the server for restaurant search, sorting, pagination and scoped details', () => {
    respondOverview();
    button('Restaurants');
    endpoint('/restaurants').flush(page([]));
    fixture.componentInstance.directoryForm.patchValue({ search: 'Town', sort: 'Spending', minimumSpend: '1.25' });
    button('Search');
    const found = endpoint('/restaurants');
    expect(found.request.params.get('search')).toBe('Town');
    expect(found.request.params.get('sort')).toBe('Spending');
    expect(found.request.params.get('minimumSpend')).toBe('1.25');
    found.flush(page([], 1, 2));
    render();
    button('Next');
    const next = endpoint('/restaurants');
    expect(next.request.params.get('page')).toBe('2');
    next.flush(page([{ restaurant: label }], 2, 2));
    render();
    button('Town Kitchen');
    for (const path of ['/overview', '/restaurants', '/events']) {
      const request = endpoint(path);
      expect(request.request.params.get('restaurantId')).toBe(label.id);
      request.flush(path === '/overview' ? { ...dashboard, restaurant: label } : page([]));
    }
    render();
    expect(element.textContent).toContain('Show all restaurants');
  });

  it('renders forbidden access without retry and filters audit events by event and scope', () => {
    endpoint('/overview').flush({}, { status: 403, statusText: 'Forbidden' });
    http.match((req) => req.url.endsWith('/restaurants') || req.url.endsWith('/events'));
    render();
    expect(element.textContent).toContain('Platform access is required');
    expect(element.querySelector('app-error-state button')).toBeNull();
    button('Alerts and audit');
    endpoint('/events').flush(page([]));
    fixture.componentInstance.setAudit('kind', '5');
    fixture.componentInstance.setAudit('scope', '3');
    render();
    const filtered = endpoint('/events');
    expect(filtered.request.params.get('kind')).toBe('5');
    expect(filtered.request.params.get('scope')).toBe('3');
    filtered.flush(page([]));
  });

  it('requires confirmation, restores inheritance with an explicit choice and reloads after the server response', () => {
    roles.set([ApplicationRoles.PlatformAiBudgetAdministrator]);
    respondOverview();
    fixture.componentInstance.selectRestaurant(label);
    render();
    respondOverview({ ...dashboard, restaurant: label });
    fixture.componentInstance.setBudgetScope('Restaurant');
    button('Budgets');
    const restaurantBudget = {
      ...budget, address: { ...budget.address, period: fixture.componentInstance.currentMonth },
      policyScope: 3, policyCurrency: 'EUR',
    };
    endpoint('/policies/Restaurant').flush(restaurantBudget);
    endpoint('/policies/RestaurantDefault').flush({ ...budget, policyScope: 2 });
    render();
    button('Edit policy');
    expect(element.textContent).toContain('different currency');
    expect(fixture.componentInstance.policyForm.controls.spendingLimit.value).toBe('');
    fixture.componentInstance.policyForm.patchValue({ mode: 4, reason: 'Restore the reviewed default.' });
    const dialog = installDialogMock();
    render();
    expect(element.textContent).toContain('Default policy that will apply');
    button('Review change');
    expect(dialog.hasAttribute('open')).toBe(true);
    http.expectNone((req) => req.method === 'PUT');
    button('Confirm and save', dialog);
    const update = endpoint('/policies/Restaurant');
    expect(update.request.body).toMatchObject({ mode: 4, spendingLimit: null, tokenLimit: null, operationLimit: null });
    expect(element.textContent).not.toContain('The server confirmed the change.');
    update.flush({ ...restaurantBudget, policyScope: 2 });
    render();
    endpoint('/policies/Restaurant').flush({ ...restaurantBudget, policyScope: 2 });
    endpoint('/policies/RestaurantDefault').flush({ ...budget, policyScope: 2 });
    render();
    expect(element.textContent).toContain('The server confirmed the change.');
  });

  it('separates reconciliation permissions and submits evidence and the reviewed version', () => {
    respondOverview();
    button('Reconciliation');
    endpoint('/operations').flush(page([uncertain]));
    render();
    button('Town Kitchen');
    expect(element.textContent).not.toContain('Review reconciliation');
    roles.set([ApplicationRoles.PlatformAiBudgetReconciler]);
    render();
    fixture.componentInstance.reconcileForm.patchValue({ action: 2, reason: 'Checked records', evidence: 'finance-83' });
    const dialog = installDialogMock();
    button('Review reconciliation');
    button('Confirm and save', dialog);
    const decision = endpoint('/operations/test-operation/reconcile');
    expect(decision.request.body).toEqual({ action: 2, reason: 'Checked records', evidence: 'finance-83', expectedVersion: 'A'.repeat(64) });
    decision.flush({});
    render();
    endpoint('/operations').flush(page([]));
    render();
    expect(element.textContent).toContain('No matching operations');
  });

  it('keeps platform and ordinary restaurant login destinations separate', () => {
    respondOverview();
    expect(getDefaultRouteForRole(ApplicationRoles.PlatformAiUsageReader)).toBe('/platform/ai-operations');
    expect(resolvePostLoginRoute('/platform/ai-operations', ApplicationRoles.RestaurantOwner)).toBe('/admin/dashboard');
    expect(resolvePostLoginRoute('/admin/dashboard', ApplicationRoles.PlatformAiBudgetAdministrator)).toBe('/platform/ai-operations');
  });
});
