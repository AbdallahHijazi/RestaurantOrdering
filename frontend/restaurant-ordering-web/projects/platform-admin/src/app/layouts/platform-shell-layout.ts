import { Component, effect, inject, signal } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { PlatformAuthentication } from '../core/auth/platform-access';
import { PlatformLocale } from '../core/localization/platform-locale';

@Component({
  imports: [RouterLink, RouterLinkActive, RouterOutlet],
  template: `
    <div class="platform-main platform-shell">
      <nav [attr.aria-label]="locale.text().title">
        @if (auth.user()?.permissions?.includes('platform.dashboard.view')) {
          <a routerLink="dashboard" routerLinkActive="current" ariaCurrentWhenActive="page">{{ locale.text().dashboard }}</a>
        }
        <a routerLink="profile" routerLinkActive="current" ariaCurrentWhenActive="page">
          {{ locale.language() === 'ar' ? 'الحساب' : 'Account' }}
        </a>
        <button type="button" [disabled]="pending()" (click)="logout()">
          {{ locale.language() === 'ar' ? 'تسجيل الخروج' : 'Sign out' }}
        </button>
        @if (failed()) {
          <p role="alert">{{ locale.language() === 'ar' ? 'تعذّر تسجيل الخروج.' : 'Unable to sign out.' }}</p>
        }
      </nav>
      <main><router-outlet /></main>
    </div>
  `,
})
export class PlatformShellLayout {
  protected readonly locale = inject(PlatformLocale);
  protected readonly auth = inject(PlatformAuthentication);
  protected readonly pending = signal(false);
  protected readonly failed = signal(false);
  private readonly router = inject(Router);

  constructor() {
    effect(() => {
      if (!this.auth.user()) void this.router.navigate(['/login']);
    });
  }

  protected async logout(): Promise<void> {
    this.pending.set(true);
    this.failed.set(false);
    try {
      await this.auth.logout();
    } catch {
      this.failed.set(true);
    } finally {
      this.pending.set(false);
    }
  }
}
