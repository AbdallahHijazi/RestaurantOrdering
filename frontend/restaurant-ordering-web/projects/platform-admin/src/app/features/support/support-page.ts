import { HttpClient, HttpParams } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { forkJoin } from 'rxjs';
import { PlatformAuthentication } from '../../core/auth/platform-access';
import { PlatformLocale } from '../../core/localization/platform-locale';
import { PlatformState } from '../../shared/design/platform-ui';

interface Ticket { id: string; title: string; status: number; priority: number; version: string; reference: string;
  entries?: { id: string; event: string; body: string; internal: boolean }[]; }
interface Category { id: string; nameAr: string; nameEn: string; enabled: boolean; firstResponseMinutes?: number; resolutionMinutes?: number; }
interface TicketPage { items: Ticket[]; totalCount: number; pageSize: number; }
interface SupportMetrics { total: number; open: number; inProgress: number; unassigned: number;
  resolved: number; closed: number; overdue: number;
  firstResponseMinutes: Timing; resolutionMinutes: Timing;
  priority: Breakdown[]; categories: Breakdown[]; workload: Breakdown[]; }
interface Timing { samples: number; average: number | null; median: number | null; }
interface Breakdown { key: number | string | null; count: number; }
const base = '/api/v1/platform/support';

@Component({
  imports: [FormsModule, PlatformState],
  template: `
    <h1>{{ t('الدعم الفني', 'Support') }}</h1>
    @if (busy()) { <platform-state kind="loading" [label]="t('جارٍ التحميل', 'Loading')" /> }
    @if (failed()) { <p role="alert">{{ t('تعذر إكمال العملية. أعد تحميل البيانات قبل المحاولة.', 'The operation failed. Reload before trying again.') }}</p> }
    <section class="platform-card panel">
      <h2>{{ t('نظرة عامة', 'Overview') }}</h2>
      <form (ngSubmit)="load(1)">
        <label>{{ t('من', 'From') }} <input name="from" type="date" [(ngModel)]="from" /></label>
        <label>{{ t('إلى (غير شامل)', 'Until (exclusive)') }} <input name="until" type="date" [(ngModel)]="until" /></label>
        <label>{{ t('معرّف العميل', 'Customer ID') }} <input name="reportCustomer" [(ngModel)]="reportCustomer" /></label>
        <label>{{ t('معرّف المطعم', 'Restaurant ID') }} <input name="reportRestaurant" [(ngModel)]="reportRestaurant" /></label>
        <label>{{ t('معرّف الموظف', 'Employee ID') }} <input name="reportAssignee" [(ngModel)]="reportAssignee" /></label>
        <button [disabled]="busy()">{{ t('تطبيق', 'Apply') }}</button>
      </form>
      @if (metrics(); as values) {
        <dl>
          <dt>{{ t('إجمالي التذاكر', 'Total tickets') }}</dt><dd>{{ values.total }}</dd>
          <dt>{{ t('مفتوحة', 'Open') }}</dt><dd>{{ values.open }}</dd>
          <dt>{{ t('قيد المعالجة', 'In progress') }}</dt><dd>{{ values.inProgress }}</dd>
          <dt>{{ t('غير مسندة', 'Unassigned') }}</dt><dd>{{ values.unassigned }}</dd>
          <dt>{{ t('محلولة', 'Resolved') }}</dt><dd>{{ values.resolved }}</dd>
          <dt>{{ t('مغلقة', 'Closed') }}</dt><dd>{{ values.closed }}</dd>
          <dt>{{ t('متأخرة', 'Overdue') }}</dt><dd>{{ values.overdue }}</dd>
          <dt>{{ t('أول رد بالدقائق، المتوسط / الوسيط', 'First response minutes, average / median') }}</dt>
          <dd>{{ time(values.firstResponseMinutes.average) }} / {{ time(values.firstResponseMinutes.median) }}</dd>
          <dt>{{ t('الحل بالدقائق، المتوسط / الوسيط', 'Resolution minutes, average / median') }}</dt>
          <dd>{{ time(values.resolutionMinutes.average) }} / {{ time(values.resolutionMinutes.median) }}</dd>
        </dl>
        <h3>{{ t('حسب الأولوية', 'By priority') }}</h3>
        <ul>@for (item of values.priority; track item.key) { <li>{{ priorityLabel(item.key) }} · {{ item.count }}</li> }</ul>
        <h3>{{ t('حسب التصنيف', 'By category') }}</h3>
        <ul>@for (item of values.categories; track item.key) { <li>{{ categoryLabel(item.key) }} · {{ item.count }}</li> }</ul>
        <h3>{{ t('التذاكر النشطة حسب الموظف', 'Active tickets by assignee') }}</h3>
        <ul>@for (item of values.workload; track item.key) { <li><bdi>{{ item.key ?? t('غير مسندة','Unassigned') }}</bdi> · {{ item.count }}</li> }</ul>
      }
    </section>
    <section class="platform-card panel">
      <form (ngSubmit)="load(1)">
        <label>{{ t('بحث', 'Search') }} <input name="search" [(ngModel)]="search" maxlength="200" /></label>
        <label>{{ t('الحالة', 'Status') }}
          <select name="status" [(ngModel)]="status"><option value="">{{ t('الكل', 'All') }}</option>
            @for (state of states; track $index) { <option [value]="$index">{{ t(state[0], state[1]) }}</option> }
          </select>
        </label>
        <label><input type="checkbox" name="unassigned" [(ngModel)]="unassigned" /> {{ t('غير مسندة', 'Unassigned') }}</label>
        <button [disabled]="busy()">{{ t('تحديث', 'Refresh') }}</button>
      </form>
      @if (page(); as data) {
        <ul>@for (ticket of data.items; track ticket.id) {
          <li><button type="button" (click)="open(ticket.id)" [disabled]="busy()">{{ ticket.title }}</button>
            {{ statusLabel(ticket.status) }}</li>
        } @empty { <li>{{ t('لا توجد تذاكر مطابقة.', 'No matching tickets.') }}</li> }</ul>
        <button type="button" (click)="load(pageNumber - 1)" [disabled]="pageNumber <= 1 || busy()">{{ t('السابق', 'Previous') }}</button>
        <button type="button" (click)="load(pageNumber + 1)" [disabled]="pageNumber * data.pageSize >= data.totalCount || busy()">{{ t('التالي', 'Next') }}</button>
      }
    </section>
    @if (may('platform.support.write')) {
      <section class="platform-card panel">
        <h2>{{ t('تذكرة جديدة', 'New ticket') }}</h2>
        <form #creation="ngForm" (ngSubmit)="create()">
          <label>{{ t('معرّف العميل', 'Customer ID') }} <input name="customer" [(ngModel)]="customer" required /></label>
          <label>{{ t('معرّف المطعم (اختياري)', 'Restaurant ID (optional)') }} <input name="restaurant" [(ngModel)]="restaurant" /></label>
          <label>{{ t('التصنيف', 'Category') }} <select name="category" [(ngModel)]="category" required>
            <option value=""></option>@for (option of categories(); track option.id) {
              @if (option.enabled) { <option [value]="option.id">{{ t(option.nameAr, option.nameEn) }}</option> }
            }
          </select></label>
          <label>{{ t('العنوان', 'Title') }} <input name="title" [(ngModel)]="title" maxlength="200" required /></label>
          <label>{{ t('الوصف', 'Description') }} <textarea name="description" [(ngModel)]="description" maxlength="6000" required></textarea></label>
          <button [disabled]="creation.invalid || busy()">{{ t('إنشاء', 'Create') }}</button>
        </form>
      </section>
    }
    @if (selected(); as ticket) {
      <section class="platform-card panel">
        <h2>{{ ticket.title }}</h2>
        <p><bdi>{{ ticket.reference }}</bdi> · {{ statusLabel(ticket.status) }}</p>
        <ol>@for (entry of ticket.entries ?? []; track entry.id) {
          <li><p>@if (entry.internal) { <strong>{{ t('داخلي', 'Internal') }} · </strong> }{{ entry.event }}</p><p>{{ entry.body }}</p></li>
        }</ol>
        @if (may('platform.support.write')) {
          <form #conversation="ngForm" (ngSubmit)="action(ticket, internal ? 'note' : 'reply', { message })">
            <label>{{ t('الرسالة', 'Message') }} <textarea name="message" [(ngModel)]="message" maxlength="6000" required></textarea></label>
            <label><input name="internal" type="checkbox" [(ngModel)]="internal" /> {{ t('ملاحظة داخلية', 'Internal note') }}</label>
            <button [disabled]="conversation.invalid || busy()">{{ t('إرسال', 'Send') }}</button>
          </form>
          <form (ngSubmit)="action(ticket, 'status', { status: targetStatus })">
            <label>{{ t('الحالة الجديدة', 'New status') }} <select name="targetStatus" [(ngModel)]="targetStatus">
              @for (state of states; track $index) { <option [ngValue]="$index">{{ t(state[0], state[1]) }}</option> }
            </select></label>
            <button [disabled]="busy()">{{ t('تغيير الحالة', 'Change status') }}</button>
            @if (ticket.status >= 4) { <button type="button" [disabled]="busy()" (click)="action(ticket, 'reopen', {})">{{ t('إعادة الفتح', 'Reopen') }}</button> }
          </form>
          <form (ngSubmit)="action(ticket, 'priority', { priority })">
            <label>{{ t('الأولوية', 'Priority') }} <select name="priority" [(ngModel)]="priority">
              <option [ngValue]="0">{{ t('منخفضة','Low') }}</option><option [ngValue]="1">{{ t('عادية','Normal') }}</option>
              <option [ngValue]="2">{{ t('مرتفعة','High') }}</option><option [ngValue]="3">{{ t('عاجلة','Urgent') }}</option>
            </select></label>
            <button [disabled]="busy()">{{ t('حفظ الأولوية', 'Save priority') }}</button>
          </form>
        }
        @if (may('platform.support.assign')) {
          <form (ngSubmit)="action(ticket, 'assign', {assigneeId: assignee || null})">
            <label>{{ t('معرّف الموظف (فارغ لإلغاء الإسناد)', 'Employee ID (empty to unassign)') }} <input name="assignee" [(ngModel)]="assignee" /></label>
            <button [disabled]="busy()">{{ t('حفظ الإسناد', 'Save assignment') }}</button>
          </form>
        }
      </section>
    }
    @if (may('platform.support.configure')) {
      <section class="platform-card panel">
        <h2>{{ t('التصنيفات وأهداف SLA', 'Categories and SLA targets') }}</h2>
        <form #classification="ngForm" (ngSubmit)="saveCategory()">
          <label>{{ t('التصنيف', 'Category') }} <select name="edit" [ngModel]="editCategory.id" (ngModelChange)="chooseCategory($event)">
            <option value="">{{ t('تصنيف جديد', 'New category') }}</option>
            @for (entry of categories(); track entry.id) { <option [value]="entry.id">{{ t(entry.nameAr, entry.nameEn) }}</option> }
          </select></label>
          <label>{{ t('الاسم بالعربية', 'Arabic name') }} <input name="ar" [(ngModel)]="editCategory.nameAr" required maxlength="120" /></label>
          <label>{{ t('الاسم بالإنجليزية', 'English name') }} <input name="en" [(ngModel)]="editCategory.nameEn" required maxlength="120" /></label>
          <label>{{ t('أول رد بالدقائق', 'First response in minutes') }} <input type="number" name="response" [(ngModel)]="editCategory.firstResponseMinutes" min="1" /></label>
          <label>{{ t('الحل بالدقائق', 'Resolution in minutes') }} <input type="number" name="resolution" [(ngModel)]="editCategory.resolutionMinutes" min="1" /></label>
          <label><input type="checkbox" name="enabled" [(ngModel)]="editCategory.enabled" /> {{ t('نشط','Enabled') }}</label>
          <button [disabled]="classification.invalid || busy()">{{ t('حفظ التصنيف', 'Save category') }}</button>
        </form>
      </section>
    }
  `,
  styles: [`.panel{padding:var(--platform-space-4,1rem);margin-block:1rem;overflow-wrap:anywhere}
    form{display:flex;align-items:end;flex-wrap:wrap;gap:1rem;margin-block:1rem}
    label{display:grid;gap:.25rem;max-inline-size:100%}textarea,input,select{max-inline-size:100%;min-inline-size:0}
    dl{display:grid;grid-template-columns:auto 1fr;gap:.5rem}dd{margin:0}`],
})
export class SupportPage {
  private http = inject(HttpClient);
  private auth = inject(PlatformAuthentication);
  private locale = inject(PlatformLocale);
  private destroy = inject(DestroyRef);
  protected busy = signal(false);
  protected failed = signal(false);
  protected page = signal<TicketPage | null>(null);
  protected categories = signal<Category[]>([]);
  protected selected = signal<Ticket | null>(null);
  protected metrics = signal<SupportMetrics | null>(null);
  protected pageNumber = 1;
  protected search = '';
  protected status = '';
  protected unassigned = false;
  protected customer = '';
  protected restaurant = '';
  protected category = '';
  protected title = '';
  protected description = '';
  protected message = '';
  protected internal = false;
  protected targetStatus = 1;
  protected priority = 1;
  protected assignee = '';
  protected from = '';
  protected until = '';
  protected reportCustomer = '';
  protected reportRestaurant = '';
  protected reportAssignee = '';
  protected editCategory: Category = { id: '', nameAr: '', nameEn: '', enabled: true };
  protected states = [['مفتوحة','Open'],['قيد المعالجة','In progress'],['بانتظار العميل','Waiting for customer'],
    ['بانتظار الدعم','Waiting for support'],['محلولة','Resolved'],['مغلقة','Closed']];

  constructor() {
    const id = inject(ActivatedRoute).snapshot.paramMap.get('id');
    if (id) this.open(id);
    else this.load(1);
  }
  protected t(ar: string, en: string) { return this.locale.language() === 'ar' ? ar : en; }
  protected may(permission: string) { return this.auth.user()?.permissions.includes(permission) ?? false; }
  protected statusLabel(status: number) { const state = this.states[status]; return state ? this.t(state[0], state[1]) : ''; }
  protected time(minutes: number | null) { return minutes === null ? '—' : new Intl.NumberFormat(this.locale.language(), { maximumFractionDigits: 1 }).format(minutes); }
  protected priorityLabel(value: number | string | null) {
    const labels = [['منخفضة','Low'],['عادية','Normal'],['مرتفعة','High'],['عاجلة','Urgent']];
    const label = typeof value === 'number' ? labels[value] : null;
    return label ? this.t(label[0], label[1]) : '';
  }
  protected categoryLabel(id: number | string | null) {
    const category = this.categories().find(row => row.id === id);
    return category ? this.t(category.nameAr, category.nameEn) : '';
  }
  protected load(page: number) {
    let params = new HttpParams().set('page', page).set('unassigned', this.unassigned);
    if (this.search.trim()) params = params.set('search', this.search.trim());
    if (this.status !== '') params = params.set('status', this.status);
    let report = new HttpParams();
    for (const [key, value] of Object.entries({ since: this.from && this.from + 'T00:00:00Z', until: this.until && this.until + 'T00:00:00Z',
      customer: this.reportCustomer.trim(), restaurant: this.reportRestaurant.trim(), assignee: this.reportAssignee.trim() }))
      if (value) report = report.set(key, value);
    this.run(forkJoin({
      page: this.http.get<TicketPage>(base + '/tickets', { params }), categories: this.http.get<Category[]>(base + '/categories'),
      metrics: this.http.get<SupportMetrics>(base + '/dashboard', { params: report }),
    }), result => { this.pageNumber = page; this.page.set(result.page); this.categories.set(result.categories); this.metrics.set(result.metrics); });
  }
  protected open(id: string) { this.run(this.http.get<Ticket>(base + '/tickets/' + id), row => this.selected.set(row)); }
  protected create() {
    this.run(this.http.post<{ id: string }>(base + '/tickets', { customerId: this.customer.trim(),
      restaurantId: this.restaurant.trim() || null, categoryId: this.category, title: this.title, description: this.description }, this.mutation),
      row => { this.title = ''; this.description = ''; this.open(row.id); });
  }
  protected action(ticket: Ticket, action: string, options: object) {
    const endpoint = base + '/tickets/' + ticket.id;
    this.run(this.http.post(endpoint + '/actions', { version: ticket.version, action, ...options }, this.mutation),
      () => { this.message = ''; this.open(ticket.id); });
  }
  protected chooseCategory(id: string) {
    this.editCategory = { ...(this.categories().find(category => category.id === id) ??
      { id: '', nameAr: '', nameEn: '', enabled: true }) };
  }
  protected saveCategory() {
    const { id, ...input } = this.editCategory;
    this.run(this.http.post(base + '/categories' + (id ? '/' + id : ''), input, this.mutation), () => this.load(this.pageNumber));
  }
  private readonly mutation = { headers: { 'X-Platform-Request': '1' } };
  private run<T>(request: import('rxjs').Observable<T>, done: (value: T) => void) {
    if (this.busy()) return;
    this.busy.set(true);
    this.failed.set(false);
    request.pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: value => { this.busy.set(false); done(value); }, error: () => { this.busy.set(false); this.failed.set(true); },
    });
  }
}
