import { DOCUMENT } from '@angular/common';
import { computed, inject, Injectable, signal } from '@angular/core';

const copy = {
  ar: {
    title: 'إدارة المنصة',
    home: 'الصفحة الرئيسية',
    login: 'تسجيل الدخول',
    foundation: 'تأسيس لوحة الإدارة',
    foundationDescription: 'تعمل واجهة المنصة بشكل مستقل. تتاح لوحة الإدارة بعد تفعيل مصادقة المنصة.',
    loginDescription: 'تسجيل دخول فريق المنصة غير متاح حالياً.',
    forbidden: 'الوصول غير متاح',
    forbiddenDescription: 'تتطلب هذه الصفحة جلسة مصادقاً عليها لإدارة المنصة.',
    notFound: 'الصفحة غير موجودة',
    dashboard: 'لوحة المعلومات',
    theme: 'المظهر',
    system: 'النظام',
    light: 'فاتح',
    dark: 'داكن',
  },
  en: {
    title: 'Platform Admin',
    home: 'Home',
    login: 'Sign in',
    foundation: 'Platform Admin Foundation',
    foundationDescription: 'The platform app runs independently. Admin pages become available when platform authentication is enabled.',
    loginDescription: 'Platform team sign-in is currently unavailable.',
    forbidden: 'Access unavailable',
    forbiddenDescription: 'This page requires an authenticated platform session.',
    notFound: 'Page not found',
    dashboard: 'Dashboard',
    theme: 'Theme',
    system: 'System',
    light: 'Light',
    dark: 'Dark',
  },
};

@Injectable({ providedIn: 'root' })
export class PlatformLocale {
  private readonly document = inject(DOCUMENT);
  private readonly current = signal<'ar' | 'en'>('ar');
  readonly language = this.current.asReadonly();
  readonly text = computed(() => copy[this.current()]);

  constructor() {
    this.setLanguage(this.language());
  }

  setLanguage(language: 'ar' | 'en'): void {
    this.current.set(language);
    this.document.documentElement.lang = language;
    this.document.documentElement.dir = language === 'ar' ? 'rtl' : 'ltr';
    this.document.title = this.text().title;
  }
}
