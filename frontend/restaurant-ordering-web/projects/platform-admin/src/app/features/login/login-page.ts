import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { PlatformAuthentication } from '../../core/auth/platform-access';
import { PlatformLocale } from '../../core/localization/platform-locale';

@Component({
  imports: [FormsModule, RouterLink],
  template: `
    <section class="platform-panel">
      <h1>{{ locale.text().login }}</h1>
      <form (ngSubmit)="login()">
        <label for="platform-email">{{ locale.language() === 'ar' ? 'البريد الإلكتروني' : 'Email' }}</label>
        <input id="platform-email" type="email" name="email" [(ngModel)]="email" autocomplete="username" required />
        <label for="platform-password">{{ locale.language() === 'ar' ? 'كلمة المرور' : 'Password' }}</label>
        <input id="platform-password" type="password" name="password" [(ngModel)]="password" autocomplete="current-password" required />
        <button type="submit" [disabled]="pending() || !email || !password">{{ locale.text().login }}</button>
        @if (error()) { <p role="alert">{{ error() }}</p> }
      </form>
      <a routerLink="/">{{ locale.text().home }}</a>
    </section>
  `,
})
export class LoginPage {
  protected readonly locale = inject(PlatformLocale);
  private readonly auth = inject(PlatformAuthentication);
  private readonly router = inject(Router);
  protected readonly pending = signal(false);
  protected readonly error = signal('');
  protected email = '';
  protected password = '';

  protected async login(): Promise<void> {
    this.pending.set(true);
    this.error.set('');
    try {
      await this.auth.login(this.email, this.password);
      const dashboard = this.auth.user()?.permissions.includes('platform.dashboard.view');
      await this.router.navigate(['/admin', dashboard ? 'dashboard' : 'profile']);
    } catch (error) {
      const limited = error instanceof HttpErrorResponse && error.status === 429;
      const isArabic = this.locale.language() === 'ar';
      this.error.set(limited
        ? (isArabic ? 'محاولات كثيرة. حاول لاحقاً.' : 'Too many attempts. Try again later.')
        : (isArabic ? 'تعذّر تسجيل الدخول.' : 'Unable to sign in.'));
    } finally {
      this.password = '';
      this.pending.set(false);
    }
  }
}
