import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { PlatformLocale } from '../../core/localization/platform-locale';

@Component({
  imports: [FormsModule, RouterLink],
  styleUrl: './team-page.scss',
  template: `
    <section class="platform-card panel">
      @if (accepting) {
        <h1>{{ t('إعداد كلمة المرور', 'Set your password') }}</h1>
        @if (token && !done()) {
          <form #setup="ngForm" (ngSubmit)="accept()">
            <label>{{ t('كلمة المرور الجديدة', 'New password') }}
              <input type="password" name="password" [(ngModel)]="password" autocomplete="new-password" required minlength="12" maxlength="128" />
            </label>
            <button [disabled]="busy() || setup.invalid">{{ t('حفظ كلمة المرور', 'Save password') }}</button>
          </form>
        } @else if (!done()) { <p role="alert">{{ t('رابط الإعداد غير صالح.', 'The setup link is invalid.') }}</p> }
      } @else {
        <h1>{{ t('المصادقة الثنائية', 'Multi-factor authentication') }}</h1>
        @if (state(); as settings) {
          <p>{{ settings.enabled ? t('مفعّلة', 'Enabled') : t('غير مفعّلة', 'Disabled') }}</p>
          @if (!done()) {
            @if (setupKey()) {
              <p>{{ t('أضف المفتاح يدوياً في تطبيق المصادقة ثم أدخل الرمز.', 'Enter this setup key in your authenticator, then provide the code.') }}</p>
              <p><bdi>{{ setupKey() }}</bdi></p>
            }
            <form #mfa="ngForm" (ngSubmit)="change(settings.enabled ? 'regenerate' : setupKey() ? 'confirm' : 'begin')">
              <label>{{ t('كلمة المرور الحالية', 'Current password') }}
                <input type="password" name="password" [(ngModel)]="password" autocomplete="current-password" required maxlength="256" />
              </label>
              @if (setupKey() || settings.enabled) {
                <label>{{ t('رمز المصادقة', 'Authenticator code') }}
                  <input name="code" inputmode="numeric" autocomplete="one-time-code" [(ngModel)]="code" required pattern="[0-9]{6}" maxlength="6" />
                </label>
              }
              <button [disabled]="busy() || mfa.invalid">{{ settings.enabled ? t('تجديد رموز الاستعادة', 'Regenerate recovery codes') :
                setupKey() ? t('تأكيد الإعداد', 'Confirm setup') : t('بدء الإعداد', 'Begin setup') }}</button>
              @if (settings.enabled && !settings.required) {
                <button type="button" [disabled]="busy() || mfa.invalid" (click)="change('disable')">{{ t('تعطيل', 'Disable') }}</button>
              }
            </form>
          }
        } @else if (!busy()) { <button type="button" (click)="load()">{{ t('إعادة المحاولة', 'Retry') }}</button> }
        @if (codes().length) {
          <h2>{{ t('رموز الاستعادة', 'Recovery codes') }}</h2>
          <p>{{ t('احفظها الآن في مكان آمن. يظهر كل رمز مرة واحدة.', 'Save these securely now. Each code is displayed once.') }}</p>
          <ul>@for (value of codes(); track value) { <li><bdi>{{ value }}</bdi></li> }</ul>
        }
      }
      @if (busy()) { <p role="status">{{ t('جارٍ التنفيذ', 'Working') }}</p> }
      @if (failed()) { <p role="alert">{{ t('تعذّر إكمال العملية.', 'Unable to complete the operation.') }}</p> }
      @if (done()) { <p role="status">{{ t('تم الحفظ. سجّل الدخول من جديد.', 'Saved. Sign in again.') }}</p> }
      <a routerLink="/login">{{ t('تسجيل الدخول', 'Sign in') }}</a>
    </section>
  `,
})
export class AccountSecurityPage {
  private readonly http = inject(HttpClient);
  private readonly locale = inject(PlatformLocale);
  private readonly destroy = inject(DestroyRef);
  private readonly route = inject(ActivatedRoute);
  protected readonly accepting = !!this.route.snapshot.data['accepting'];
  protected readonly busy = signal(false);
  protected readonly failed = signal(false);
  protected readonly done = signal(false);
  protected readonly setupKey = signal('');
  protected readonly codes = signal<string[]>([]);
  protected readonly state = signal<{ enabled: boolean; required: boolean } | null>(null);
  protected token = '';
  protected password = '';
  protected code = '';
  private readonly headers = { headers: { 'X-Platform-Request': '1' } };

  constructor() {
    if (this.accepting) {
      const fragment = this.route.snapshot.fragment;
      this.token = fragment && /^[A-F0-9]{64}$/.test(fragment) ? fragment : '';
      if (fragment) history.replaceState(history.state, '', location.pathname + location.search);
    } else this.load();
  }
  protected t(ar: string, en: string): string { return this.locale.language() === 'ar' ? ar : en; }
  protected load(): void {
    this.send(this.http.get<{ enabled: boolean; required: boolean }>('/api/v1/platform/mfa'), value => this.state.set(value));
  }
  protected accept(): void {
    this.send(this.http.post('/api/v1/platform/team/accept-password',
      { token: this.token, password: this.password }, this.headers), () => {
      this.token = '';
      this.done.set(true);
    });
  }
  protected change(action: string): void {
    if (action !== 'begin' && !window.confirm(this.t('يتطلب هذا الإجراء تسجيل الدخول من جديد. هل تريد المتابعة؟',
      'You will need to sign in again. Continue?'))) return;
    this.send(this.http.post<{ setupKey?: string; recoveryCodes?: string[] }>('/api/v1/platform/mfa/' + action,
      { password: this.password, code: this.code }, this.headers), value => {
      this.setupKey.set(value.setupKey ?? '');
      this.codes.set(value.recoveryCodes ?? []);
      if (action !== 'begin') this.done.set(true);
    });
  }
  private send<T>(request: import('rxjs').Observable<T>, next: (value: T) => void): void {
    if (this.busy()) return;
    this.busy.set(true);
    this.failed.set(false);
    request.pipe(takeUntilDestroyed(this.destroy), finalize(() => {
      this.busy.set(false);
      this.password = '';
      this.code = '';
    })).subscribe({ next, error: () => this.failed.set(true) });
  }
}
