import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Observable } from 'rxjs';
import { PlatformAuthentication } from '../../core/auth/platform-access';
import { PlatformLocale } from '../../core/localization/platform-locale';
import { PlatformState } from '../../shared/design/platform-ui';

const api = '/api/v1/platform/domains';
interface Domain { id: string; version: string; host: string; restaurantId: string; lastCheckedUtc?: string;
  verifiedUntilUtc?: string; dnsReady: boolean; tlsReady: boolean; enabled: boolean; isPrimary: boolean; }
interface AuditRow { id: string; action: string; actorId: string; occurredUtc: string; }
interface Page { items: Domain[]; totalCount: number; pageSize: number; }
interface Challenge { txtName: string; txtValue: string; challengeExpiresUtc: string; cnameTarget?: string; }

@Component({
  imports: [FormsModule, PlatformState],
  template: `
    <h1>{{ t('النطاقات المخصصة', 'Custom domains') }}</h1>
    @if (busy()) { <platform-state kind="loading" [label]="t('جارٍ التحميل', 'Loading')" /> }
    @if (failed()) { <p role="alert">{{ t('تعذر إكمال العملية.', 'The operation failed.') }}</p> }
    <button type="button" [disabled]="busy()" (click)="load(pageNumber)">{{ t('تحديث', 'Refresh') }}</button>
    @if (may('platform.domains.write')) {
      <form class="platform-card panel" #domainForm="ngForm" (ngSubmit)="register()">
        <label>{{ t('معرّف المطعم', 'Restaurant ID') }} <input name="restaurant" [(ngModel)]="restaurant" required /></label>
        <label>{{ t('اسم النطاق', 'Hostname') }} <input name="host" dir="ltr" [(ngModel)]="host" required maxlength="254" /></label>
        <button [disabled]="domainForm.invalid || busy()">{{ t('إضافة نطاق', 'Add domain') }}</button>
      </form>
    }
    @if (challenge(); as record) {
      <section class="platform-card panel" aria-live="polite">
        <h2>{{ t('سجل التحقق TXT', 'TXT verification record') }}</h2>
        <dl><dt>{{ t('اسم السجل', 'Record name') }}</dt><dd><bdi>{{ record.txtName }}</bdi></dd>
          <dt>{{ t('القيمة', 'Value') }}</dt><dd><bdi>{{ record.txtValue }}</bdi></dd>
          <dt>{{ t('انتهاء الصلاحية', 'Expires') }}</dt><dd><bdi>{{ record.challengeExpiresUtc }}</bdi></dd>
          @if (record.cnameTarget) { <dt>{{ t('هدف CNAME', 'CNAME target') }}</dt><dd><bdi>{{ record.cnameTarget }}</bdi></dd> }
        </dl>
      </section>
    }
    @if (invalidRecord()) { <p role="status">{{ t('سجل TXT غير موجود أو غير مطابق.', 'The TXT record is missing or does not match.') }}</p> }
    @if (page(); as result) {
      @for (row of result.items; track row.id) {
        <section class="platform-card panel">
          <h2><bdi>{{ row.host }}</bdi></h2>
          <p>{{ t('المطعم', 'Restaurant') }} · <bdi>{{ row.restaurantId }}</bdi></p>
          <p>{{ t('الملكية', 'Ownership') }} · {{ verified(row) ? t('متحقق منها', 'Verified') : t('بانتظار التحقق', 'Pending verification') }}</p>
          <p>DNS · {{ row.dnsReady ? t('جاهز', 'Ready') : t('قيد الإعداد', 'Pending') }}</p>
          <p>TLS · {{ row.tlsReady ? t('جاهز', 'Ready') : t('قيد الإعداد', 'Pending') }}</p>
          <p>{{ row.enabled && verified(row) && row.dnsReady && row.tlsReady ? t('مفعّل', 'Active') : t('غير مفعّل', 'Inactive') }}</p>
          @if (row.isPrimary) { <p>{{ t('النطاق الأساسي', 'Primary domain') }}</p> }
          <button type="button" [disabled]="busy()" (click)="showHistory(row)">{{ t('سجل التغييرات', 'History') }}</button>
          @if (row.lastCheckedUtc) { <p>{{ t('آخر تحقق', 'Last checked') }} · <bdi>{{ row.lastCheckedUtc }}</bdi></p> }
          @if (may('platform.domains.verify')) {
            <button type="button" [disabled]="busy()" (click)="verify(row)">{{ t('تحقق من الملكية', 'Verify ownership') }}</button>
          }
          @if (may('platform.domains.write')) {
            <button type="button" [disabled]="busy()" (click)="reissue(row)">{{ t('إصدار رمز جديد', 'Issue new challenge') }}</button>
          }
          @if (may('platform.domains.publish')) {
            <button type="button" [disabled]="busy() || !row.dnsReady || !row.tlsReady || !verified(row)" (click)="publish(row,false)">{{ t('تفعيل', 'Activate') }}</button>
            <button type="button" [disabled]="busy() || !row.dnsReady || !row.tlsReady || !verified(row)" (click)="publish(row,true)">{{ t('تعيين كأساسي', 'Make primary') }}</button>
            <button type="button" [disabled]="busy()" (click)="suspend(row,false)">{{ t('تعطيل', 'Suspend') }}</button>
            <button type="button" [disabled]="busy()" (click)="suspend(row,true)">{{ t('إزالة', 'Remove') }}</button>
          }
          @if (history(); as details) {
            @if (details.id === row.id) {
              <ol>@for (entry of details.rows; track entry.id) { <li><bdi>{{ entry.action }}</bdi> · <bdi>{{ entry.occurredUtc }}</bdi></li> }
                @empty { <li>{{ t('لا يوجد سجل تغييرات.', 'No change history.') }}</li> }</ol>
            }
          }
        </section>
      } @empty { <p>{{ t('لا توجد نطاقات.', 'No domains.') }}</p> }
      <button type="button" (click)="load(pageNumber - 1)" [disabled]="pageNumber <= 1 || busy()">{{ t('السابق', 'Previous') }}</button>
      <button type="button" (click)="load(pageNumber + 1)" [disabled]="pageNumber * result.pageSize >= result.totalCount || busy()">{{ t('التالي', 'Next') }}</button>
    }
  `,
  styles: [`.panel{padding:1rem;margin-block:1rem;overflow-wrap:anywhere}form{display:flex;gap:1rem;flex-wrap:wrap;align-items:end}label{display:grid;gap:.25rem}button{margin-inline-end:.5rem}`],
})
export class DomainsPage {
  private http = inject(HttpClient);
  private auth = inject(PlatformAuthentication);
  private locale = inject(PlatformLocale);
  private destroy = inject(DestroyRef);
  protected busy = signal(false);
  protected failed = signal(false);
  protected invalidRecord = signal(false);
  protected challenge = signal<Challenge | null>(null);
  protected page = signal<Page | null>(null);
  protected history = signal<{ id: string; rows: AuditRow[] } | null>(null);
  protected pageNumber = 1;
  protected restaurant = '';
  protected host = '';
  private readonly mutation = { headers: { 'X-Platform-Request': '1' } };
  constructor() { this.load(1); }
  protected t(ar: string, en: string) { return this.locale.language() === 'ar' ? ar : en; }
  protected may(permission: string) { return this.auth.user()?.permissions.includes(permission) ?? false; }
  protected verified(row: Domain) { return !!row.verifiedUntilUtc && Date.parse(row.verifiedUntilUtc) > Date.now(); }
  protected showHistory(row: Domain) {
    this.run(this.http.get<AuditRow[]>(api + '/' + row.id + '/history'), rows => this.history.set({ id: row.id, rows }));
  }
  protected load(page: number) { this.run(this.http.get<Page>(api, { params: { page } }), value => { this.pageNumber = page; this.page.set(value); }); }
  protected register() {
    this.run(this.http.post<Challenge>(api, { restaurantId: this.restaurant.trim(), host: this.host.trim() }, this.mutation),
      value => { this.host = ''; this.challenge.set(value); this.load(this.pageNumber); });
  }
  protected reissue(row: Domain) {
    if (!confirm(this.t('إبطال رمز التحقق السابق؟', 'Invalidate the previous challenge?'))) return;
    this.run(this.http.post<Challenge>(api + '/' + row.id + '/challenge', { version: row.version }, this.mutation),
      value => { this.challenge.set(value); this.load(this.pageNumber); });
  }
  protected verify(row: Domain) {
    this.invalidRecord.set(false);
    this.run(this.http.post<{failure?: string}>(api + '/' + row.id + '/verify', { version: row.version }, this.mutation),
      value => { this.invalidRecord.set(!!value.failure); this.load(this.pageNumber); });
  }
  protected suspend(row: Domain, remove: boolean) {
    if (!confirm(remove ? this.t('إزالة النطاق؟', 'Remove this domain?') : this.t('تعطيل النطاق؟','Suspend this domain?'))) return;
    this.run(this.http.post(api + '/' + row.id + '/suspend', { version: row.version, remove }, this.mutation), () => this.load(this.pageNumber));
  }
  protected publish(row: Domain, primary: boolean) {
    if (!confirm(this.t('تأكيد تفعيل التوجيه لهذا النطاق؟','Activate routing for this domain?'))) return;
    this.run(this.http.post(api + '/' + row.id + '/publish', { version: row.version, primary }, this.mutation), () => this.load(this.pageNumber));
  }
  private run<T>(request: Observable<T>, done: (value: T) => void) {
    if (this.busy()) return;
    this.busy.set(true); this.failed.set(false);
    request.pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: value => { this.busy.set(false); done(value); }, error: () => { this.busy.set(false); this.failed.set(true); },
    });
  }
}
