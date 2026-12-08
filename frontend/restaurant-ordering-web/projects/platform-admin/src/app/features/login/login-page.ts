import { HttpErrorResponse } from '@angular/common/http';
import { Component, ElementRef, Injector, afterNextRender, inject, signal, viewChild } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router } from '@angular/router';
import { PlatformAuthentication } from '../../core/auth/platform-access';
import { PlatformLocale } from '../../core/localization/platform-locale';
import { PlatformButton, PlatformField, PlatformNotice } from '../../shared/design/platform-ui';

const copy = {
  ar: {
    title: 'إدارة المنصة',
    description: 'سجّل الدخول بحساب المسؤول للوصول إلى لوحة إدارة مؤسستك.',
    email: 'البريد الإلكتروني', password: 'كلمة المرور',
    show: 'إظهار كلمة المرور', hide: 'إخفاء كلمة المرور',
    emailRequired: 'أدخل بريدك الإلكتروني.', emailInvalid: 'أدخل عنوان بريد إلكتروني صالحاً.',
    passwordRequired: 'أدخل كلمة المرور.', pending: 'جارٍ تسجيل الدخول…',
    invalid: 'تعذّر تسجيل الدخول. تحقّق من بيانات الدخول وحاول مجدداً.',
    denied: 'حسابك غير مخوّل للوصول إلى إدارة المنصة.',
    limited: 'محاولات كثيرة. حاول لاحقاً.', offline: 'تعذّر الاتصال. تحقّق من الشبكة وحاول مجدداً.',
    unavailable: 'خدمة تسجيل الدخول غير متاحة حالياً. حاول مجدداً لاحقاً.',
  },
  en: {
    title: 'Platform Admin',
    description: "Sign in with your administrator credentials to access your organization's console.",
    email: 'Email address', password: 'Password',
    show: 'Show password', hide: 'Hide password',
    emailRequired: 'Enter your email address.', emailInvalid: 'Enter a valid email address.',
    passwordRequired: 'Enter your password.', pending: 'Signing in…',
    invalid: 'Unable to sign in. Check your credentials and try again.',
    denied: 'Your account does not have access to Platform Admin.',
    limited: 'Too many attempts. Try again later.', offline: 'Connection failed. Check your network and try again.',
    unavailable: 'Sign-in is temporarily unavailable. Try again later.',
  },
};

type LoginError = 'invalid' | 'denied' | 'limited' | 'offline' | 'unavailable';

@Component({
  imports: [ReactiveFormsModule, PlatformButton, PlatformField, PlatformNotice],
  templateUrl: './login-page.html',
  styleUrl: './login-page.scss',
})
export class LoginPage {
  protected readonly locale = inject(PlatformLocale);
  private readonly auth = inject(PlatformAuthentication);
  private readonly router = inject(Router);
  private readonly injector = inject(Injector);
  private readonly emailInput = viewChild.required<ElementRef<HTMLInputElement>>('email');
  private readonly passwordInput = viewChild.required<ElementRef<HTMLInputElement>>('password');
  private readonly feedback = viewChild('feedback', { read: ElementRef<HTMLElement> });

  protected readonly pending = signal(false);
  protected readonly passwordVisible = signal(false);
  protected readonly error = signal<LoginError | null>(null);
  protected readonly form = new FormGroup({
    email: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.email] }),
    password: new FormControl('', { nonNullable: true, validators: [Validators.required] }),
    code: new FormControl('', { nonNullable: true, validators: [Validators.maxLength(32)] }),
  });

  protected get text() { return copy[this.locale.language()]; }
  protected get mfaLabel() {
    return this.locale.language() === 'ar' ? 'رمز المصادقة أو الاستعادة، إن كانت مفعّلة' : 'Authenticator or recovery code, if enabled';
  }

  protected async login(): Promise<void> {
    if (this.pending()) return;
    this.error.set(null);
    const { email, password } = this.form.controls;
    email.setValue(email.value.trim());
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      (email.invalid ? this.emailInput() : this.passwordInput()).nativeElement.focus();
      return;
    }

    this.pending.set(true);
    try {
      const code = this.form.controls.code.value.trim();
      if (code) await this.auth.login(email.value, password.value, code);
      else await this.auth.login(email.value, password.value);
      const target = this.auth.user()?.permissions.includes('platform.dashboard.view') ? 'dashboard' : 'profile';
      await this.router.navigate(['/admin', target]);
    } catch (error) {
      this.error.set(this.errorKind(error));
      afterNextRender(() => this.feedback()?.nativeElement.focus(), { injector: this.injector });
    } finally {
      password.reset();
      this.form.controls.code.reset();
      this.passwordVisible.set(false);
      this.pending.set(false);
    }
  }

  private errorKind(error: unknown): LoginError {
    if (!(error instanceof HttpErrorResponse)) return 'unavailable';
    switch (error.status) {
      case 0: return 'offline';
      case 401: return 'invalid';
      case 403: return 'denied';
      case 429: return 'limited';
      default: return 'unavailable';
    }
  }
}
