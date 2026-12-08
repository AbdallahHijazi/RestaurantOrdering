import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Component, computed, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { PlatformLocale } from '../../core/localization/platform-locale';
import { PlatformAuthentication } from '../../core/auth/platform-access';
import { PlatformState } from '../../shared/design/platform-ui';
import { AiOperationsApi, Dashboard as AiReport } from '../ai-operations/ai-operations-api';

export const commercialApi = '/api/v1/platform/commercial';
export const commercialKinds = ['restaurants', 'customers', 'plans', 'subscriptions'] as const;
type Kind = (typeof commercialKinds)[number];
type Value = string | number | boolean | null;
type Row = Record<string, Value> & { id: string };
interface Page { items: Row[]; totalCount: number; pageSize: number }
interface Detail {
  customer?: Row;
  restaurant?: Row;
  subscription?: Row;
  restaurants?: Row[];
  subscriptions?: Row[];
  effectiveState?: string;
  payments?: Row[];
  history?: Row[];
}
interface Field { key: string; ar: string; en: string; type?: string; required?: boolean; max?: number }
const field = (key: string, ar: string, en: string, type = 'text', required = false, max?: number): Field =>
  ({ key, ar, en, type, required, max });
const sections: Record<Kind, readonly [string, string]> = {
  restaurants: ['المطاعم', 'Restaurants'], customers: ['العملاء التجاريون', 'Commercial customers'],
  plans: ['الباقات', 'Plans'], subscriptions: ['الاشتراكات', 'Subscriptions'],
};
const customerFields = [
  field('name', 'الاسم', 'Name', 'text', true, 150), field('email', 'البريد', 'Email', 'email', true, 254),
  field('phone', 'الهاتف', 'Phone', 'tel', false, 30), field('active', 'نشط', 'Active', 'checkbox'),
];
const restaurantFields = [
  field('customerId', 'العميل', 'Customer', 'customers', true), field('slug', 'رابط المطعم', 'Restaurant slug', 'text', true, 150),
  field('nameAr', 'الاسم بالعربية', 'Arabic name', 'text', true, 150),
  field('nameEn', 'الاسم بالإنجليزية', 'English name', 'text', false, 150),
  field('phone', 'الهاتف', 'Phone', 'tel', true, 20), field('enabled', 'مفعّل', 'Enabled', 'checkbox'),
];
const planFields = [
  field('name', 'اسم الباقة', 'Plan name', 'text', true, 100),
  field('descriptionAr', 'الوصف بالعربية', 'Arabic description', 'text', false, 1000),
  field('descriptionEn', 'الوصف بالإنجليزية', 'English description', 'text', false, 1000),
  field('price', 'السعر. اتركه فارغاً للتسعير المخصص', 'Price. Leave blank for custom pricing', 'number'),
  field('currency', 'عملة العقد', 'Contract currency', 'text', true, 3),
  field('cycle', 'الدورية', 'Billing cycle', 'cycle', true),
  field('available', 'متاحة للاشتراك', 'Available to new subscriptions', 'checkbox'),
  field('onlineOrders', 'الطلبات الإلكترونية', 'Online orders', 'checkbox'),
  field('aiTranslation', 'الترجمة عبر OpenAI', 'OpenAI translation', 'checkbox'),
  field('monthlyAiOperations', 'حد عمليات OpenAI الشهري', 'Monthly OpenAI operations limit', 'integer'),
];
const termFields = [
  field('startsOn', 'تاريخ البداية', 'Starts on', 'date', true),
  field('endsBefore', 'النهاية غير مشمولة', 'Ends before', 'date', true),
];
const customPrice = field('customPrice', 'السعر المتفق عليه للباقات المخصصة', 'Agreed price for custom plans', 'number');

@Component({
  imports: [FormsModule, RouterLink, PlatformState],
  templateUrl: './commercial-page.html',
  styleUrl: './commercial-page.scss',
})
export class CommercialPage {
  private readonly route = inject(ActivatedRoute);
  private readonly http = inject(HttpClient);
  private readonly destroy = inject(DestroyRef);
  private readonly locale = inject(PlatformLocale);
  private readonly auth = inject(PlatformAuthentication);
  private readonly aiApi = inject(AiOperationsApi);
  readonly kind = this.route.snapshot.data['commercialKind'] as Kind;
  readonly page = signal(1);
  readonly results = signal<Page | null>(null);
  readonly detail = signal<Detail | null>(null);
  readonly aiUsage = signal<AiReport | null>(null);
  readonly aiFailed = signal(false);
  readonly selected = signal<Row | null>(null);
  readonly loading = signal(false);
  readonly saving = signal(false);
  readonly error = signal<number | null>(null);
  readonly success = signal(false);
  readonly listFailed = signal(false);
  readonly detailFailed = signal(false);
  readonly operation = signal('edit');
  readonly fields = signal<Field[]>([]);
  readonly ownerAccess = signal<{ userId: string; email: string; code: string } | null>(null);
  readonly lookup = signal<Partial<Record<Kind, Row[]>>>({});
  readonly title = computed(() => this.t(...sections[this.kind]));
  readonly may = (permission: string) => this.auth.user()?.permissions.includes(permission) ?? false;
  readonly labels: Record<string, readonly [string, string]> = {
    activate: ['تفعيل', 'Activate'], suspend: ['تعليق', 'Suspend'], cancel: ['إلغاء الاشتراك', 'Cancel subscription'],
    renew: ['تجديد', 'Renew'], 'change-plan': ['تغيير الباقة', 'Change plan'], payment: ['تسجيل دفعة', 'Record payment'],
  };
  search = '';
  filter = '';
  draft: Record<string, Value> = {};
  readonly targetOrigin = document.querySelector<HTMLMetaElement>('meta[name="restaurant-web-origin"]')?.content
    || (window.location.hostname === 'localhost' ? 'http://localhost:4200' : window.location.origin);
  private listSubscription?: { unsubscribe(): void };
  private detailSubscription?: { unsubscribe(): void };
  private aiSubscription?: { unsubscribe(): void };

  constructor() {
    this.load();
    this.route.paramMap.pipe(takeUntilDestroyed(this.destroy)).subscribe(params => {
      const id = params.get('id');
      if (id && this.kind !== 'plans') this.openDetail({ id });
      else { this.detailSubscription?.unsubscribe(); this.selected.set(null); this.detail.set(null); this.ownerAccess.set(null); }
    });
  }

  t(ar: string, en: string) { return this.locale.language() === 'ar' ? ar : en; }

  load(page = this.page()) {
    this.listSubscription?.unsubscribe();
    this.page.set(page);
    this.loading.set(true);
    this.listFailed.set(false);
    let params = new HttpParams().set('page', page).set('search', this.search);
    if (this.filter) params = params.set('active', this.filter);
    this.listSubscription = this.http.get<Page>(commercialApi + '/' + this.kind, { params })
      .pipe(takeUntilDestroyed(this.destroy), finalize(() => this.loading.set(false)))
      .subscribe({ next: value => this.results.set(value), error: () => this.listFailed.set(true) });
  }

  openDetail(row: Row) {
    this.detailSubscription?.unsubscribe();
    this.aiSubscription?.unsubscribe();
    this.aiUsage.set(null);
    this.aiFailed.set(false);
    this.selected.set(row);
    this.detail.set(null);
    this.ownerAccess.set(null);
    this.detailFailed.set(false);
    this.detailSubscription = this.http.get<Detail>(commercialApi + '/' + this.kind + '/' + row.id)
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({ next: value => {
        this.detail.set(value);
        if (value.restaurant && this.may('platform.ai.read')) this.loadAiUsage(value.restaurant.id);
      }, error: () => this.detailFailed.set(true) });
  }

  loadAiUsage(restaurantId: string) {
    this.aiSubscription?.unsubscribe();
    this.aiFailed.set(false);
    const now = new Date();
    const boundary = (offset: number) =>
      new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth() + offset, 1)).toISOString().slice(0, 10);
    this.aiSubscription = this.aiApi.overview({
      from: boundary(0), to: boundary(1), restaurantId, provider: '', model: '',
      category: '', outcome: '', financialState: '',
    }).pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: result => this.aiUsage.set(result), error: () => this.aiFailed.set(true),
    });
  }

  edit(dialog: HTMLDialogElement, row?: Row, operation = 'edit') {
    this.error.set(null);
    this.success.set(false);
    this.operation.set(operation);
    this.draft = row ? { ...row } : { active: true, enabled: true, available: true, onlineOrders: true,
      aiTranslation: true, cycle: 1, currency: 'USD', trial: false };
    let fields: Field[];
    if (operation === 'payment') {
      this.draft = { currency: row?.['currency'] ?? '' };
      fields = [field('reference', 'مرجع الدفع', 'Payment reference', 'text', true, 150),
        field('amount', 'المبلغ', 'Amount', 'number', true), field('currency', 'العملة', 'Currency', 'text', true, 3),
        field('paidOn', 'تاريخ الدفع', 'Paid on', 'date', true)];
    } else if (operation === 'renew') {
      fields = [termFields[1]];
    } else if (operation === 'change-plan') {
      fields = [field('planId', 'الباقة الجديدة', 'New plan', 'plans', true), customPrice];
    } else if (operation !== 'edit') {
      fields = [];
    } else {
      switch (this.kind) {
        case 'customers': fields = customerFields; break;
        case 'plans': fields = planFields; break;
        case 'restaurants':
          fields = [...restaurantFields];
          if (!row) fields.push(field('ownerEmail', 'بريد المالك', 'Owner email', 'email', true, 254),
            field('ownerName', 'اسم المالك', 'Owner name', 'text', true, 150));
          if (row && !row['customerId']) fields.push(field('enrollLegacy', 'تأكيد إدراج المطعم في الاشتراكات',
            'Confirm enrolling this restaurant in subscriptions', 'checkbox', true));
          break;
        case 'subscriptions':
          fields = [field('customerId', 'العميل', 'Customer', 'customers', true),
            field('restaurantId', 'المطعم', 'Restaurant', 'restaurants', true),
            field('planId', 'الباقة', 'Plan', 'plans', true), customPrice, ...termFields,
            field('trial', 'فترة تجريبية', 'Trial', 'checkbox')];
          break;
      }
    }
    this.fields.set(fields);
    for (const item of fields) {
      if (item.type && commercialKinds.includes(item.type as Kind)) this.findChoices(item.type as Kind);
    }
    dialog.showModal();
  }

  choices(kind: string | undefined) { return this.lookup()[kind as Kind] ?? []; }

  findChoices(kind: Kind, term = '') {
    this.http.get<Page>(commercialApi + '/' + kind, { params: { search: term, page: 1 } })
      .pipe(takeUntilDestroyed(this.destroy)).subscribe({
        next: result => this.lookup.update(current => ({ ...current, [kind]: result.items })),
        error: (error: HttpErrorResponse) => this.error.set(error.status),
      });
  }

  submit(dialog: HTMLDialogElement) {
    if (this.saving()) return;
    const action = this.operation();
    const id = this.draft['id'];
    const selected = this.detail()?.subscription;
    let path = commercialApi + '/' + this.kind;
    let body: Record<string, Value> = this.draft;
    if (action === 'payment') {
      path += '/' + selected?.id + '/payments';
    } else if (action !== 'edit') {
      path += '/' + id + '/change';
      body = { ...body, action };
    } else if (id) path += '/' + id;
    this.mutate(path, body, () => {
      dialog.close();
      this.success.set(true);
      this.load();
      if (this.selected() && this.kind !== 'plans') this.openDetail(this.selected()!);
    });
  }

  issueOwnerAccess(id: string) {
    if (this.saving()) return;
    this.ownerAccess.set(null);
    this.mutate(commercialApi + '/restaurants/' + id + '/owner-access', {}, value => {
      this.ownerAccess.set(value as { userId: string; email: string; code: string });
    });
  }

  rowName(row: Row) {
    return String(this.kind === 'restaurants' || row['slug']
      ? this.t(String(row['nameAr'] ?? row['nameEn']), String(row['nameEn'] || row['nameAr']))
      : row['name'] ?? row['planName'] ?? row.id);
  }

  label(action: string) { return this.t(...this.labels[action]); }

  state(row: Row): string {
    const labels = ['', this.t('تجريبي', 'Trial'), this.t('نشط', 'Active'), this.t('معلّق', 'Suspended'), this.t('ملغى', 'Cancelled')];
    if ([0, 1, 2, 3, 4].includes(Number(row['state'])) && row['state'] !== undefined) {
      if (row['state'] !== 4 && String(row['endsBefore']) <= new Date().toISOString().slice(0, 10)) return this.t('منتهي', 'Expired');
      return labels[Number(row['state'])] || this.t('مسودة', 'Draft');
    }
    return row['active'] ?? row['available'] ? this.t('نشط', 'Active') : this.t('متوقف', 'Inactive');
  }

  money(amount: Value, currency: Value) {
    if (amount == null) return this.t('تسعير مخصص', 'Custom pricing');
    if (currency == null) return this.t('غير متاح', 'Unavailable');
    return new Intl.NumberFormat(this.locale.language(), { style: 'currency', currency: String(currency), maximumFractionDigits: 4 })
      .format(Number(amount));
  }

  private mutate(path: string, body: Record<string, Value>, next: (value: unknown) => void) {
    this.saving.set(true);
    this.error.set(null);
    this.http.post(path, body, { headers: { 'X-Platform-Request': '1' } })
      .pipe(takeUntilDestroyed(this.destroy), finalize(() => this.saving.set(false)))
      .subscribe({ next, error: (failure: HttpErrorResponse) => this.error.set(failure.status) });
  }
}

