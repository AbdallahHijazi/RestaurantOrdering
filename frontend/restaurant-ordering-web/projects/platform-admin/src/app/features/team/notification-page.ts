import { HttpClient, HttpParams } from '@angular/common/http';
import { Component, DestroyRef, Injectable, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { catchError, exhaustMap, filter, finalize, merge, of, Subject, timer } from 'rxjs';
import { PlatformLocale } from '../../core/localization/platform-locale';
import { PlatformState } from '../../shared/design/platform-ui';

const api = '/api/v1/platform/notifications';
interface Notice { id: string; category: string; event: string; severity: string; occurredUtc: string; entityId?: string }
interface Page { totalCount: number; pageSize: number; items: { notice: Notice; isRead: boolean; mailStatus?: string }[] }
interface Preferences { commercial: boolean; finance: boolean; ai: boolean; support: boolean; email: boolean; language: string }

@Injectable({ providedIn: 'root' })
export class NotificationRefresh {
  readonly changed = new Subject<void>();
}

@Component({
  selector: 'platform-notification-bell',
  imports: [RouterLink],
  template: `
    <a class="platform-button" routerLink="/admin/notifications" [attr.aria-label]="label()">
      <svg width="16" height="16" fill="none" stroke="currentColor" stroke-width="1.6" viewBox="0 0 24 24" aria-hidden="true">
        <path d="M18 8a6 6 0 0 0-12 0c0 5-1 7-3 9h18c-2-2-3-4-3-9ZM10 21h4" />
      </svg>
      @if (count()?.count; as unread) { <span>{{ unread > 99 ? '99+' : unread }}</span> }
    </a>
  `,
})
export class NotificationBell {
  private readonly http = inject(HttpClient, { optional: true });
  private readonly locale = inject(PlatformLocale);
  private readonly refresh = inject(NotificationRefresh);
  protected readonly count = toSignal(merge(timer(0, 60_000), this.refresh.changed).pipe(
    filter(() => typeof document !== 'undefined' && document.visibilityState !== 'hidden'),
    exhaustMap(() => this.http?.get<{ count: number }>(api + '/unread').pipe(catchError(() => of(null))) ?? of(null)),
  ), { initialValue: null });
  protected label(): string {
    const count = this.count()?.count;
    return (this.locale.language() === 'ar' ? 'الإشعارات' : 'Notifications') + (count === undefined ? '' : ' (' + count + ')');
  }
}

@Component({
  imports: [FormsModule, RouterLink, PlatformState],
  styleUrl: './team-page.scss',
  template: `
    <h1>{{ t('الإشعارات', 'Notifications') }}</h1>
    <section class="platform-card panel">
      <form (ngSubmit)="load(1)">
        <label>{{ t('بحث برمز الحدث', 'Search event code') }} <input name="search" maxlength="120" [(ngModel)]="search" /></label>
        <label>{{ t('الفئة', 'Category') }} <select name="category" [(ngModel)]="category">
          <option value="">{{ t('الكل', 'All') }}</option><option value="security">{{ t('الأمان', 'Security') }}</option>
          <option value="commercial">{{ t('التجاري', 'Commercial') }}</option><option value="finance">{{ t('المالية', 'Finance') }}</option>
          <option value="support">{{ t('الدعم', 'Support') }}</option>
          <option value="ai">{{ t('عمليات الذكاء الاصطناعي', 'AI Operations') }}</option>
        </select></label>
        <label>{{ t('الأهمية', 'Severity') }} <select name="severity" [(ngModel)]="severity">
          <option value="">{{ t('الكل', 'All') }}</option><option value="info">{{ t('معلومات', 'Information') }}</option>
          <option value="warning">{{ t('تحذير', 'Warning') }}</option><option value="critical">{{ t('حرج', 'Critical') }}</option>
        </select></label>
        <label>{{ t('من', 'From') }} <input type="date" name="from" [(ngModel)]="from" /></label>
        <label>{{ t('حتى', 'Through') }} <input type="date" name="through" [(ngModel)]="through" /></label>
        <label><input type="checkbox" name="unread" [(ngModel)]="unread" /> {{ t('غير المقروء فقط', 'Unread only') }}</label>
        <label><input type="checkbox" name="archived" [(ngModel)]="archived" /> {{ t('الأرشيف', 'Archived') }}</label>
        <button [disabled]="busy()">{{ t('تصفية', 'Filter') }}</button>
      </form>
      <button type="button" [disabled]="busy()" (click)="mark(null, false)">{{ t('تحديد الكل كمقروء', 'Mark all as read') }}</button>
    </section>
    @if (busy()) { <platform-state kind="loading" [label]="t('جارٍ التحميل', 'Loading')" /> }
    @if (failed()) {
      <platform-state kind="error" [label]="t('تعذّر إكمال العملية', 'Unable to complete the operation')">
        <button type="button" (click)="load(index)">{{ t('إعادة المحاولة', 'Retry') }}</button>
      </platform-state>
    }
    @if (page(); as data) {
      <section class="platform-card panel">
        @for (row of data.items; track row.notice.id) {
          <article>
            <h2>{{ title(row.notice.event) }}</h2>
            <p>{{ row.notice.category }} · {{ row.notice.severity }} · {{ date(row.notice.occurredUtc) }}
              · {{ row.isRead ? t('مقروء', 'Read') : t('غير مقروء', 'Unread') }}</p>
            @if (row.mailStatus === 'accepted') { <p>{{ t('قبله خادم البريد', 'Accepted by the mail relay') }}</p> }
            @if (row.mailStatus === 'failed') { <p>{{ t('تعذّر الإرسال بالبريد', 'Email failed') }}</p> }
            @if (row.mailStatus === 'pending') { <p>{{ t('البريد قيد المحاولة', 'Email pending') }}</p> }
            @if (target(row.notice); as link) { <a [routerLink]="link">{{ t('فتح السجل', 'Open record') }}</a> }
            @if (!row.isRead) { <button type="button" [disabled]="busy()" (click)="mark(row.notice.id, false)">{{ t('تحديد كمقروء', 'Mark as read') }}</button> }
            @if (!archived) { <button type="button" [disabled]="busy()" (click)="mark(row.notice.id, true)">{{ t('أرشفة', 'Archive') }}</button> }
          </article>
        } @empty { <platform-state kind="empty" [label]="t('لا توجد إشعارات مطابقة', 'No matching notifications')" /> }
        <button type="button" (click)="load(index - 1)" [disabled]="busy() || index <= 1">{{ t('السابق', 'Previous') }}</button>
        <button type="button" (click)="load(index + 1)" [disabled]="busy() || index * data.pageSize >= data.totalCount">{{ t('التالي', 'Next') }}</button>
      </section>
    }
    <section class="platform-card panel">
      <h2>{{ t('تفضيلات الإشعارات', 'Notification preferences') }}</h2>
      @if (preferences(); as prefs) {
        <form (ngSubmit)="save(prefs)">
          <label><input name="commercial" type="checkbox" [(ngModel)]="prefs.commercial" /> {{ t('الأحداث التجارية', 'Commercial events') }}</label>
          <label><input name="finance" type="checkbox" [(ngModel)]="prefs.finance" /> {{ t('الأحداث المالية', 'Financial events') }}</label>
          <label><input name="support" type="checkbox" [(ngModel)]="prefs.support" /> {{ t('أحداث الدعم', 'Support events') }}</label>
          <label><input name="ai" type="checkbox" [(ngModel)]="prefs.ai" /> {{ t('تنبيهات الذكاء الاصطناعي', 'AI alerts') }}</label>
          <label><input name="email" type="checkbox" [(ngModel)]="prefs.email" /> {{ t('البريد الإلكتروني (عنوان موثّق)', 'Email (verified address)') }}</label>
          <label>{{ t('لغة البريد', 'Email language') }} <select name="language" [(ngModel)]="prefs.language">
            <option value="ar">العربية</option><option value="en">English</option>
          </select></label>
          <button [disabled]="busy()">{{ t('حفظ', 'Save') }}</button>
        </form>
      } @else { <button type="button" (click)="loadPreferences()" [disabled]="busy()">{{ t('تحميل التفضيلات', 'Load preferences') }}</button> }
    </section>
  `,
})
export class NotificationPage {
  private readonly http = inject(HttpClient);
  private readonly locale = inject(PlatformLocale);
  private readonly refresh = inject(NotificationRefresh);
  private readonly destroy = inject(DestroyRef);
  protected readonly page = signal<Page | null>(null);
  protected readonly preferences = signal<Preferences | null>(null);
  protected readonly busy = signal(false);
  protected readonly failed = signal(false);
  protected index = 1;
  protected category = '';
  protected severity = '';
  protected search = '';
  protected from = '';
  protected through = '';
  protected unread = false;
  protected archived = false;
  private readonly mutation = { headers: { 'X-Platform-Request': '1' } };

  constructor() { this.load(); this.loadPreferences(); }
  protected t(ar: string, en: string): string { return this.locale.language() === 'ar' ? ar : en; }
  protected date(value: string): string {
    return new Intl.DateTimeFormat(this.locale.language(), { dateStyle: 'medium', timeStyle: 'short' })
      .format(new Date(value.endsWith('Z') ? value : value + 'Z'));
  }
  protected title(event: string): string {
    const titles: Record<string, [string, string]> = {
      'account.created': ['أُنشئ حساب إداري', 'Administrative account created'],
      'account.disabled': ['عُطّل حساب إداري', 'Administrative account disabled'],
      'account.locked': ['قُفل حساب إداري', 'Administrative account locked'],
      'role.saved': ['حُفظ دور إداري', 'Administrative role saved'],
      'role.assigned': ['أُسند دور إداري', 'Administrative role assigned'],
      'role.removed': ['أُزيل دور إداري', 'Administrative role removed'],
      'customer.created': ['أُنشئ عميل تجاري', 'Commercial customer created'],
      'restaurant.created': ['أُنشئ مطعم', 'Restaurant created'],
      'subscription.created': ['أُنشئ اشتراك', 'Subscription created'],
      'subscription.trial': ['بدأ اشتراك تجريبي', 'Trial subscription created'],
      'subscription.expiring': ['اقترب انتهاء الاشتراك', 'Subscription expires soon'],
      'subscription.expired': ['انتهى الاشتراك', 'Subscription expired'],
      'subscription.trial-expiring': ['اقترب انتهاء التجربة', 'Trial expires soon'],
      'subscription.trial-expired': ['انتهت التجربة', 'Trial expired'],
      'subscription.renew': ['جُدّد الاشتراك', 'Subscription renewed'],
      'subscription.suspend': ['عُلّق الاشتراك', 'Subscription suspended'],
      'subscription.cancel': ['أُلغي الاشتراك', 'Subscription cancelled'],
      'subscription.change-plan': ['تغيّرت الباقة', 'Subscription plan changed'],
      'invoice.issued': ['صدرت فاتورة', 'Invoice issued'],
      'invoice.due-soon': ['اقترب استحقاق الفاتورة', 'Invoice due soon'],
      'invoice.overdue': ['تأخرت فاتورة', 'Invoice overdue'],
      'payment.recorded': ['سُجّلت دفعة', 'Payment recorded'],
      'payment.opening-credit-verified': ['اعتُمد رصيد افتتاحي', 'Opening credit approved'],
      'finance.CreditNote': ['صدر إشعار دائن', 'Credit note issued'],
      'finance.Refund': ['سُجّل استرداد', 'Refund recorded'],
      'finance.failed': ['تحتاج عملية مالية إلى مراجعة', 'A financial operation needs review'],
      'support.created': ['أُنشئت تذكرة دعم', 'Support ticket created'],
      'support.assign': ['أُسندت تذكرة دعم', 'Support ticket assigned'],
      'support.reassigned': ['أُعيد إسناد تذكرة دعم', 'Support ticket reassigned'],
      'support.unassigned': ['أُلغي إسناد تذكرة دعم', 'Support ticket unassigned'],
      'support.reply': ['وصل رد على تذكرة دعم', 'New support ticket reply'],
      'support.priority': ['تغيّرت أولوية تذكرة دعم', 'Support ticket priority changed'],
      'support.status': ['تغيّرت حالة تذكرة دعم', 'Support ticket status changed'],
      'support.resolved': ['حُلّت تذكرة دعم', 'Support ticket resolved'],
      'support.closed': ['أُغلقت تذكرة دعم', 'Support ticket closed'],
      'support.reopen': ['أُعيد فتح تذكرة دعم', 'Support ticket reopened'],
      'support.first-response-due-soon': ['اقترب موعد أول رد', 'First response target approaching'],
      'support.first-response-breached': ['تجاوزت التذكرة هدف أول رد', 'First response target missed'],
      'support.resolution-due-soon': ['اقترب موعد الحل', 'Resolution target approaching'],
      'support.resolution-breached': ['تجاوزت التذكرة هدف الحل', 'Resolution target missed'],
      'ai.repeated-failures': ['تكررت إخفاقات عمليات الذكاء الاصطناعي', 'Repeated AI operation failures'],
      'ai.Threshold': ['اقتربت ميزانية الذكاء الاصطناعي من الحد', 'AI budget approaching its limit'],
      'ai.Exhausted': ['بلغت ميزانية الذكاء الاصطناعي الحد', 'AI budget exhausted'],
      'ai.Blocked': ['أُجّلت عملية بسبب الميزانية', 'Operation deferred by budget'],
      'ai.Uncertain': ['عملية تحتاج إلى تسوية', 'Operation requires reconciliation'],
      'ai.Overrun': ['تجاوزت تكلفة عملية المبلغ المحجوز', 'Operation exceeded its reservation'],
      'password.link-issued': ['صدر رابط إعداد كلمة المرور', 'Password setup link issued'],
      'password.link-consumed': ['تغيّرت كلمة المرور', 'Password changed'],
      'sessions.revoked': ['أُبطلت جلسات', 'Sessions revoked'],
      'session.refresh-replay-revoked': ['أُبطلت جلسة بعد تكرار رمز التجديد', 'Session revoked after refresh token replay'],
      'mfa.confirm': ['فُعّلت المصادقة الثنائية', 'MFA enabled'],
      'mfa.regenerate': ['جُدّدت رموز الاستعادة', 'Recovery codes regenerated'],
      'mfa.disable': ['عُطّلت المصادقة الثنائية', 'MFA disabled'],
    };
    return titles[event] ? this.t(...titles[event]) : event;
  }
  protected target(notice: Notice): string[] | null {
    if (notice.category === 'ai') return ['/admin/ai-operations'];
    if (!notice.entityId) return null;
    if (notice.category === 'support') return ['/admin/support', notice.entityId];
    const destination: Record<string, string> = { invoice: 'invoices', payment: 'payments', customer: 'customers',
      restaurant: 'restaurants', subscription: 'subscriptions', 'finance.CreditNote': 'invoices', 'finance.Refund': 'payments' };
    const route = destination[notice.event] ?? destination[notice.event.split('.')[0]];
    return route ? ['/admin', route, notice.entityId] : null;
  }
  protected load(index = this.index): void {
    if (this.busy()) return;
    this.index = index;
    let params = new HttpParams().set('page', index).set('archived', this.archived);
    for (const [key, value] of Object.entries({ category: this.category, severity: this.severity, search: this.search,
      unread: this.unread ? 'true' : '', since: this.from ? new Date(this.from + 'T00:00:00').toISOString() : '',
      until: this.through ? new Date(new Date(this.through + 'T00:00:00').setDate(new Date(this.through + 'T00:00:00').getDate() + 1)).toISOString() : '' }))
      if (value) params = params.set(key, value);
    this.run(this.http.get<Page>(api, { params }), data => this.page.set(data));
  }
  protected loadPreferences(): void {
    this.http.get<Preferences>(api + '/preferences').pipe(takeUntilDestroyed(this.destroy))
      .subscribe({ next: prefs => this.preferences.set(prefs), error: () => this.failed.set(true) });
  }
  protected save(prefs: Preferences): void { this.run(this.http.post(api + '/preferences', prefs, this.mutation), () => this.changed()); }
  protected mark(id: string | null, archive: boolean): void {
    this.run(this.http.post(api + '/read', { id, archive }, this.mutation), () => this.changed());
  }
  private changed(): void { this.refresh.changed.next(); this.load(); }
  private run<T>(request: import('rxjs').Observable<T>, next: (data: T) => void): void {
    if (this.busy()) return;
    this.busy.set(true);
    this.failed.set(false);
    request.pipe(takeUntilDestroyed(this.destroy), finalize(() => this.busy.set(false))).subscribe({
      next: data => queueMicrotask(() => next(data)), error: () => this.failed.set(true),
    });
  }
}
