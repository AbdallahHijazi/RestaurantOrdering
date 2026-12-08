import { HttpErrorResponse } from '@angular/common/http';
import { afterNextRender, Component, computed, ElementRef, inject, signal, viewChild } from '@angular/core';
import { Router } from '@angular/router';
import { PlatformAuthentication } from '../../core/auth/platform-access';
import { PlatformLocale } from '../../core/localization/platform-locale';
import { PlatformBadge, PlatformButton, PlatformCard, PlatformState } from '../../shared/design/platform-ui';

const copy = {
  en: {
    title: 'My profile', intro: 'Your Platform Admin account and access.', account: 'Account',
    email: 'Email address', roles: 'Administrative roles', permissions: 'Permissions',
    noRoles: 'No administrative roles are assigned.', noPermissions: 'No permissions are assigned.',
    empty: 'No profile data is available.', refresh: 'Refresh profile', retry: 'Try again',
    loading: 'Refreshing profile…', stale: 'Showing the last loaded profile.',
    network: 'Could not reach the platform. Check your connection and try again.',
    error: 'The profile could not be refreshed. Try again.',
  },
  ar: {
    title: 'ملفي الشخصي', intro: 'حسابك في إدارة المنصة والصلاحيات الممنوحة له.', account: 'الحساب',
    email: 'البريد الإلكتروني', roles: 'الأدوار الإدارية', permissions: 'الصلاحيات',
    noRoles: 'لا توجد أدوار إدارية معيّنة.', noPermissions: 'لا توجد صلاحيات معيّنة.',
    empty: 'لا تتوفر بيانات للملف الشخصي.', refresh: 'تحديث الملف الشخصي', retry: 'إعادة المحاولة',
    loading: 'جارٍ تحديث الملف الشخصي…', stale: 'تُعرض آخر بيانات تم تحميلها.',
    network: 'تعذر الاتصال بالمنصة. تحقّق من الاتصال وأعد المحاولة.',
    error: 'تعذر تحديث الملف الشخصي. حاول مجدداً.',
  },
};

@Component({
  imports: [PlatformBadge, PlatformButton, PlatformCard, PlatformState],
  templateUrl: './platform-profile-page.html',
  styleUrl: './platform-profile-page.scss',
})
export class PlatformProfilePage {
  private readonly auth = inject(PlatformAuthentication);
  private readonly router = inject(Router);
  private readonly locale = inject(PlatformLocale);
  private readonly heading = viewChild.required<ElementRef<HTMLElement>>('heading');
  protected readonly text = computed(() => copy[this.locale.language()]);
  protected readonly user = this.auth.user;
  protected readonly state = signal<'idle' | 'loading' | 'network' | 'error'>('idle');

  constructor() {
    afterNextRender(() => this.heading().nativeElement.focus());
  }

  protected async refresh(): Promise<void> {
    if (this.state() === 'loading') return;
    this.state.set('loading');
    try {
      const user = await this.auth.loadCurrentUser();
      if (!user.permissions.includes('platform.profile.read')) void this.router.navigate(['/403']);
      this.state.set('idle');
    } catch (error: unknown) {
      // The interceptor already redirects after a final 401 or 403.
      const status = error instanceof HttpErrorResponse ? error.status : undefined;
      if (status === 401 || status === 403) this.state.set('idle');
      else this.state.set(status === 0 ? 'network' : 'error');
    }
  }
}
