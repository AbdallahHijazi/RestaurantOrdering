import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { PlatformLocale } from '../../core/localization/platform-locale';
import { FoundationPage } from './foundation-page';

describe('Platform Admin public page', () => {
  it.each([
    ['ar', 'سجّل الدخول بحساب إدارة المنصة للوصول إلى لوحة التحكم.', 'تسجيل الدخول'],
    ['en', 'Sign in with your Platform Admin account to access the dashboard.', 'Sign in'],
  ] as const)('shows current sign-in guidance in %s', (lang, guidance, action) => {
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
    const locale = TestBed.inject(PlatformLocale);
    const original = locale.language();
    try {
      locale.setLanguage(lang);
      const fixture = TestBed.createComponent(FoundationPage);
      fixture.detectChanges();
      const page: HTMLElement = fixture.nativeElement;
      expect(page.querySelector('main p')?.textContent?.trim()).toBe(guidance);
      const link = page.querySelector('main a');
      expect(link?.getAttribute('href')).toBe('/login');
      expect(link?.textContent?.trim()).toBe(action);
    } finally {
      locale.setLanguage(original);
    }
  });
});
