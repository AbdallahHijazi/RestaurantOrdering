import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute } from '@angular/router';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { catchError, forkJoin, map, Observable, of, startWith, switchMap, finalize } from 'rxjs';
import { PlatformAuthentication } from '../../core/auth/platform-access';
import { PlatformLocale } from '../../core/localization/platform-locale';
import { PlatformState } from '../../shared/design/platform-ui';
import { AppIcon } from '../../../../../../src/app/shared/ui/icon/app-icon';
import { AiReportChart } from '../../../../../../src/app/features/platform-ai/ai-report-chart';
import {
  AiOperationsApi, AuditEntry, Budget, BudgetScope, Dashboard, DeferredJob, Operation, Page,
  PolicyChange, Reconciliation, ReportFilters, RestaurantLabel, RestaurantUsage,
} from './ai-operations-api';

const tabs = ['overview', 'restaurants', 'usage', 'budgets', 'alerts', 'reconciliation', 'deferred'] as const;
type Tab = (typeof tabs)[number];
type Period = 'current' | 'previous' | 'custom';
type Mutation =
  | { kind: 'policy'; scope: BudgetScope; period: string; restaurantId: string; change: PolicyChange & { expectedVersion: string } }
  | { kind: 'reconciliation'; operation: Operation; change: Reconciliation };
interface Data {
  report?: Dashboard;
  restaurants?: Page<RestaurantUsage>;
  operations?: Page<Operation>;
  audit?: Page<AuditEntry>;
  jobs?: Page<DeferredJob>;
  budget?: Budget;
  defaultBudget?: Budget;
}
interface LoadState { data?: Data; loading?: boolean; error?: number }
interface DirectoryFilters { search: string; status: string; sort: string; minimumSpend: string }
interface AuditFilters { kind: string; scope: string }
type Option = readonly [string | number, string, string];

const dayMs = 86_400_000;
const monthStamp = (offset = 0) => {
  const now = new Date();
  return new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth() + offset, 1)).toISOString().slice(0, 10);
};
const dayBefore = (date: string) => new Date(Date.parse(date) - dayMs).toISOString().slice(0, 10);
const emptyFilters = (): ReportFilters => ({
  from: monthStamp(), to: monthStamp(1), restaurantId: '', provider: '', model: '',
  category: '', outcome: '', financialState: '',
});

@Component({
  selector: 'app-ai-operations-page',
  imports: [AppIcon, PlatformState, ReactiveFormsModule, AiReportChart],
  templateUrl: './ai-operations-page.html',
  styleUrl: './ai-operations-page.scss',
})
export class AiOperationsPage {
  private readonly api = inject(AiOperationsApi);
  private readonly auth = inject(PlatformAuthentication);
  private readonly destroyRef = inject(DestroyRef);
  readonly locale = inject(PlatformLocale);
  readonly canEdit = computed(() => this.auth.user()?.permissions.includes('platform.ai.budgets.restaurant.write') === true);
  readonly canReconcile = computed(() => this.auth.user()?.permissions.includes('platform.ai.reconcile') === true);
  readonly tab = signal<Tab>('overview');
  readonly period = signal<Period>('current');
  private readonly routeParams = inject(ActivatedRoute).snapshot.queryParamMap;
  readonly selectedRestaurant = signal<RestaurantLabel | null>(this.restaurantFromRoute());
  readonly filters = signal({ ...emptyFilters(), restaurantId: this.selectedRestaurant()?.id ?? '' });
  readonly filterError = signal(false);
  readonly page = signal(1);
  readonly directory = signal<DirectoryFilters>({ search: '', status: '', sort: 'Name', minimumSpend: '' });
  readonly auditFilter = signal<AuditFilters>({ kind: '', scope: '' });
  readonly scope = signal<BudgetScope>('Platform');
  readonly policyMonth = signal(monthStamp());
  readonly currentMonth = monthStamp();
  readonly activeOperation = signal<Operation | null>(null);
  readonly editingPolicy = signal(false);
  readonly pending = signal<Mutation | null>(null);
  readonly saving = signal(false);
  readonly actionError = signal<number | null>(null);
  readonly saved = signal(false);
  private readonly refreshCount = signal(0);
  readonly isArabic = computed(() => this.locale.language() === 'ar');
  private readonly formatLocale = computed(() => this.isArabic() ? 'ar' : 'en');
  readonly tabs = tabs;

  readonly rangeForm = new FormGroup({
    from: new FormControl(monthStamp(), { nonNullable: true }),
    through: new FormControl(dayBefore(monthStamp(1)), { nonNullable: true }),
    provider: new FormControl('', { nonNullable: true, validators: Validators.maxLength(32) }),
    model: new FormControl('', { nonNullable: true, validators: Validators.maxLength(128) }),
    category: new FormControl('', { nonNullable: true }),
    outcome: new FormControl('', { nonNullable: true }),
    financialState: new FormControl('', { nonNullable: true }),
  });
  readonly directoryForm = new FormGroup({
    search: new FormControl('', { nonNullable: true, validators: Validators.maxLength(120) }),
    status: new FormControl('', { nonNullable: true }),
    sort: new FormControl('Name', { nonNullable: true }),
    minimumSpend: new FormControl('', { nonNullable: true, validators: Validators.pattern(/^\d{1,12}(\.\d{1,12})?$/) }),
  });
  readonly policyForm = new FormGroup({
    mode: new FormControl<number | null>(null, Validators.required),
    spendingLimit: new FormControl('', { nonNullable: true, validators: Validators.pattern(/^\d{1,12}(\.\d{1,12})?$/) }),
    tokenLimit: new FormControl('', { nonNullable: true, validators: Validators.pattern(/^\d{1,19}$/) }),
    operationLimit: new FormControl('', { nonNullable: true, validators: Validators.pattern(/^\d{1,19}$/) }),
    reason: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(500)] }),
  });
  readonly reconcileForm = new FormGroup({
    action: new FormControl<number | null>(null, Validators.required),
    reason: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(300)] }),
    evidence: new FormControl('', { nonNullable: true, validators: Validators.maxLength(180) }),
  });
  readonly draftMode = toSignal(this.policyForm.controls.mode.valueChanges);
  readonly inputIssue = signal(false);

  readonly state = toSignal(toObservable(computed(() => {
    this.refreshCount();
    return {
      tab: this.tab(), filters: this.filters(), page: this.page(), directory: this.directory(),
      audit: this.auditFilter(), scope: this.scope(), policyMonth: this.policyMonth(),
    };
  })).pipe(switchMap((query) => this.load(query).pipe(
    map((data): LoadState => ({ data })),
    startWith<LoadState>({ loading: true }),
    catchError((error: unknown) => of<LoadState>({ error: this.status(error) })),
  ))), { initialValue: { loading: true } as LoadState });
  readonly pageView = computed(() => {
    const data = this.state().data;
    switch (this.tab()) {
      case 'restaurants': return data?.restaurants;
      case 'usage':
      case 'reconciliation': return data?.operations;
      case 'alerts': return data?.audit;
      case 'deferred': return data?.jobs;
      default: return undefined;
    }
  });
  readonly categoryPoints = computed(() => (this.state().data?.report?.categories ?? []).map((point) =>
    ({ ...point, label: this.option(this.categories, point.label === 'Translation' ? 1 : 2) })));
  readonly modelPoints = computed(() => (this.state().data?.report?.models ?? []).map((row) => ({
    label: `${row.provider} / ${row.model} · ${this.option(this.categories, row.category)}`,
    totals: row.totals,
  })));

  readonly tabLabels: Record<Tab, readonly [string, string]> = {
    overview: ['نظرة عامة', 'Overview'], restaurants: ['المطاعم', 'Restaurants'], budgets: ['الميزانيات', 'Budgets'],
    usage: ['تحليل الاستخدام', 'Usage analytics'], reconciliation: ['التسوية', 'Reconciliation'],
    alerts: ['التنبيهات والتدقيق', 'Alerts and audit'], deferred: ['الترجمات المؤجّلة', 'Deferred translations'],
  };
  readonly categories: Option[] = [[1, 'التوليد', 'Generation'], [2, 'التقييم الدلالي', 'Semantic evaluation']];
  readonly outcomes: Option[] = [
    [1, 'قيد الانتظار', 'Pending'], [2, 'نجح', 'Succeeded'], [3, 'مرفوض', 'Rejected'], [4, 'خطأ المزوّد', 'Provider error'],
    [5, 'تقييد معدل الطلبات', 'Rate limited'], [6, 'انقضاء المهلة', 'Timed out'], [7, 'ملغى', 'Cancelled'],
    [8, 'خطأ الشبكة', 'Network error'], [9, 'لم يُرسل', 'Not dispatched'],
  ];
  readonly financialStates: Option[] = [
    [1, 'السعر غير متاح', 'Missing price'], [2, 'التحويل غير متاح', 'Missing conversion'], [3, 'استخدام مجهول', 'Unknown usage'],
    [4, 'محجوز', 'Held'], [5, 'غير مؤكّد', 'Uncertain'], [6, 'مسوّى', 'Settled'],
    [7, 'محرّر', 'Released'], [8, 'محظور بالميزانية', 'Budget blocked'], [9, 'تجاوز الحجز', 'Reservation overrun'],
  ];
  readonly budgetStates: Option[] = [
    [1, 'بلا سياسة', 'Policy missing'], [2, 'متاح', 'Available'], [3, 'قرب الحد', 'Approaching limit'],
    [4, 'نفدت السعة', 'Exhausted'], [5, 'موقوف', 'Suspended'], [6, 'تعرض غير محسوم', 'Unresolved exposure'],
  ];
  readonly modes: Option[] = [
    [1, 'محدودة', 'Limited'], [2, 'بلا سقف مالي', 'Unlimited spending'], [3, 'موقوفة', 'Suspended'], [4, 'ترث الافتراضية', 'Inherit default'],
  ];
  readonly eventKinds: Option[] = [
    [1, 'تعديل سياسة', 'Policy changed'], [2, 'بلوغ عتبة', 'Threshold crossed'], [3, 'نفاد الميزانية', 'Budget exhausted'],
    [4, 'منع أو منع متوقّع', 'Blocked or observed'], [5, 'تجاوز الحجز', 'Reservation overrun'],
    [6, 'عملية غير مؤكّدة', 'Uncertain operation'], [7, 'تسوية', 'Reconciled'],
  ];
  readonly scopes: Option[] = [[1, 'المنصة', 'Platform'], [2, 'افتراضية المطاعم', 'Restaurant default'], [3, 'المطعم', 'Restaurant']];
  readonly usageStates: Option[] = [[1, 'مجهول', 'Unknown'], [2, 'جزئي', 'Partial'], [3, 'من المزوّد', 'Provider reported']];
  readonly decisions: Option[] = [[1, 'التسوية من الاستخدام المسجّل', 'Settle from recorded usage'], [2, 'تأكيد عدم تحصيل المزوّد', 'Confirm no provider charge']];

  t(ar: string, en: string) { return this.isArabic() ? ar : en; }
  option(options: Option[], value: string | number | null | undefined) {
    const item = options.find((row) => row[0] === value);
    return item ? this.t(item[1], item[2]) : '—';
  }
  restaurantName(restaurant: RestaurantLabel) { return this.isArabic() ? restaurant.nameAr : restaurant.nameEn || restaurant.nameAr; }
  money(value: number | null | undefined, currency: string | null | undefined) {
    if (value == null || !currency) return this.t('غير متاح', 'Unavailable');
    return new Intl.NumberFormat(this.formatLocale(), {
      style: 'currency', currency, currencyDisplay: 'code', maximumFractionDigits: 12,
    }).format(value);
  }
  number(value: number | null | undefined, digits = 0) {
    return value == null ? '—' : new Intl.NumberFormat(this.formatLocale(), { maximumFractionDigits: digits }).format(value);
  }
  date(value: string | null | undefined, timestamp = false) {
    if (!value) return '—';
    const date = new Date(timestamp && !/(Z|[+-]\d\d:\d\d)$/.test(value) ? value + 'Z' : value);
    return new Intl.DateTimeFormat(this.formatLocale(),
      timestamp ? { dateStyle: 'medium', timeStyle: 'short' } : { dateStyle: 'medium', timeZone: 'UTC' }).format(date);
  }

  navigate(tab: Tab) {
    this.tab.set(tab);
    this.page.set(1);
    this.activeOperation.set(null);
    this.editingPolicy.set(false);
    this.inputIssue.set(false);
    this.actionError.set(null);
  }
  private restaurantFromRoute(): RestaurantLabel | null {
    const id = this.routeParams.get('restaurantId');
    if (!id || !/^[a-f0-9-]{36}$/i.test(id)) return null;
    return { id, nameAr: this.routeParams.get('nameAr') || id, nameEn: this.routeParams.get('nameEn') };
  }

  selectRestaurant(restaurant: RestaurantLabel | null) {
    this.selectedRestaurant.set(restaurant);
    this.filters.update((range) => ({ ...range, restaurantId: restaurant?.id ?? '' }));
    this.navigate('overview');
  }
  setPeriod(period: Period) {
    this.period.set(period);
    if (period === 'custom') return;
    const from = monthStamp(period === 'current' ? 0 : -1);
    const end = monthStamp(period === 'current' ? 1 : 0);
    this.rangeForm.patchValue({ from, through: dayBefore(end) });
    this.applyFilters();
  }
  applyFilters() {
    const { from, through, ...options } = this.rangeForm.getRawValue();
    const length = (Date.parse(through) - Date.parse(from)) / dayMs + 1;
    const invalid = this.rangeForm.invalid || !Number.isFinite(length) || length < 1 || length > 366;
    this.filterError.set(invalid);
    if (invalid) return;
    const to = new Date(Date.parse(through) + dayMs).toISOString().slice(0, 10);
    this.filters.set({ ...options, provider: options.provider.trim(), model: options.model.trim(), from, to,
      restaurantId: this.selectedRestaurant()?.id ?? '' });
    this.page.set(1);
    this.activeOperation.set(null);
  }
  setAudit(key: 'kind' | 'scope', value: string) {
    this.auditFilter.update((filter) => ({ ...filter, [key]: value }));
    this.page.set(1);
  }
  searchDirectory() {
    if (!this.directoryForm.valid) return;
    this.directory.set(this.directoryForm.getRawValue());
    this.page.set(1);
  }
  changePage(page: number) {
    this.page.set(page);
    this.activeOperation.set(null);
  }
  refresh() {
    this.activeOperation.set(null);
    this.refreshCount.update((value) => value + 1);
  }

  setBudgetScope(scope: string) {
    if (scope !== 'Platform' && scope !== 'RestaurantDefault' && scope !== 'Restaurant') return;
    this.scope.set(scope);
    this.editingPolicy.set(false);
    this.inputIssue.set(false);
  }
  setPolicyMonth(value: string) {
    if (/^\d{4}-\d{2}$/.test(value)) {
      this.policyMonth.set(value + '-01');
      this.editingPolicy.set(false);
    }
  }
  private editingVersion: string | null = null;

  startPolicy(budget: Budget) {
    this.editingVersion = budget.version ?? null;
    this.policyForm.reset({
      mode: budget.policyScope === 2 && this.scope() === 'Restaurant' ? 4 : budget.policy?.mode ?? null,
      spendingLimit: budget.policyCurrency === budget.currency ? budget.policy?.spendingLimitExact ?? '' : '',
      tokenLimit: budget.policy?.tokenLimitExact ?? '',
      operationLimit: budget.policy?.operationLimitExact ?? '', reason: '',
    });
    this.inputIssue.set(false);
    this.saved.set(false);
    this.editingPolicy.set(true);
  }
  reviewPolicy(dialog: HTMLDialogElement) {
    const form = this.policyForm.getRawValue();
    const reason = form.reason.trim();
    const valid = this.canEdit() && this.policyForm.valid && !!form.mode && !!reason &&
      (form.mode !== 1 || !!form.spendingLimit) && this.policyMonth() >= this.currentMonth;
    this.inputIssue.set(!valid);
    if (!valid || !form.mode || !this.editingVersion) return;
    this.pending.set({ kind: 'policy', scope: this.scope(), period: this.policyMonth(),
      restaurantId: this.selectedRestaurant()?.id ?? '',
      change: {
        expectedVersion: this.editingVersion,
        mode: form.mode, spendingLimit: form.mode === 1 ? form.spendingLimit : null,
        tokenLimit: form.mode === 4 ? null : form.tokenLimit || null,
        operationLimit: form.mode === 4 ? null : form.operationLimit || null, reason,
      },
    });
    this.open(dialog);
  }
  selectOperation(operation: Operation) {
    this.activeOperation.set(operation);
    this.reconcileForm.reset({ action: null, reason: '', evidence: '' });
    this.inputIssue.set(false);
    this.saved.set(false);
  }
  reviewReconciliation(dialog: HTMLDialogElement, operation: Operation) {
    const { action, reason, evidence } = this.reconcileForm.getRawValue();
    const version = operation.reconciliationVersion;
    const valid = this.canReconcile() && this.reconcileForm.valid && !!reason.trim() && !!action && !!version;
    this.inputIssue.set(!valid);
    if (!valid || !action || !version) return;
    this.pending.set({ kind: 'reconciliation', operation, change: {
      action, reason: reason.trim(), evidence: evidence.trim() || null, expectedVersion: version,
    } });
    this.open(dialog);
  }
  confirm(dialog: HTMLDialogElement) {
    const mutation = this.pending();
    if (!mutation || this.saving()) return;
    const request = mutation.kind === 'policy'
      ? this.api.updatePolicy(mutation.scope, mutation.period, mutation.restaurantId, mutation.change)
      : this.api.reconcile(mutation.operation.id, mutation.change);
    this.saving.set(true);
    this.actionError.set(null);
    request.pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.saving.set(false))).subscribe({
      next: () => {
        this.pending.set(null);
        this.activeOperation.set(null);
        this.editingPolicy.set(false);
        dialog.close();
        this.saved.set(true);
        this.refresh();
      },
      error: (error: unknown) => {
        this.actionError.set(this.status(error));
      },
    });
  }

  private open(dialog: HTMLDialogElement) {
    this.actionError.set(null);
    this.saved.set(false);
    dialog.showModal();
  }
  private status(error: unknown) { return error instanceof HttpErrorResponse ? error.status : 500; }

  private load(query: {
    tab: Tab; filters: ReportFilters; page: number; directory: DirectoryFilters;
    audit: AuditFilters; scope: BudgetScope; policyMonth: string;
  }): Observable<Data> {
    const { tab, filters, page, directory, audit, scope, policyMonth } = query;
    switch (tab) {
      case 'overview':
        return forkJoin({
          report: this.api.overview(filters),
          audit: this.api.events(filters, 1),
          restaurants: this.api.restaurants(filters, 1, '', 'AtRisk', 'Spending', ''),
        });
      case 'restaurants':
        return this.api.restaurants(filters, page, directory.search, directory.status, directory.sort, directory.minimumSpend)
          .pipe(map((restaurants) => ({ restaurants })));
      case 'usage':
        return forkJoin({ report: this.api.overview(filters), operations: this.api.operations(filters, page, 0) });
      case 'reconciliation':
        return this.api.operations(filters, page, 1).pipe(map((operations) => ({ operations })));
      case 'alerts':
        return this.api.events(filters, page, audit.kind, audit.scope).pipe(map((result) => ({ audit: result })));
      case 'deferred':
        return this.api.deferred(filters, page).pipe(map((jobs) => ({ jobs })));
      case 'budgets':
        if (scope === 'Restaurant' && !filters.restaurantId) return of({});
        return scope === 'Restaurant' ? forkJoin({
          budget: this.api.policy(scope, policyMonth, filters.restaurantId),
          defaultBudget: this.api.policy('RestaurantDefault', policyMonth, ''),
        }) : this.api.policy(scope, policyMonth, '').pipe(map((budget) => ({ budget })));
    }
  }
}
