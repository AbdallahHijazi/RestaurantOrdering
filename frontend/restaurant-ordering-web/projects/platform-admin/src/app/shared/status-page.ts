import { Component, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { PlatformAuthentication } from '../core/auth/platform-access';
import { PlatformLocale } from '../core/localization/platform-locale';

@Component({
  imports: [RouterLink],
  template: `
    <main class="platform-main">
      <section class="platform-panel">
        <h1>{{ code() }} · {{ code() === '403' ? locale.text().forbidden : locale.text().notFound }}</h1>
        @if (code() === '403') {
          <p>{{ locale.language() === 'ar' ? 'صلاحيات حسابك لا تتيح هذه الصفحة.' : 'Your account does not have permission to access this page.' }}</p>
          @if (user()) {
            <a routerLink="/admin/profile">{{ locale.language() === 'ar' ? 'الحساب' : 'Account' }}</a>
          } @else {
            <a routerLink="/login">{{ locale.text().login }}</a>
          }
        } @else {
          <a routerLink="/">{{ locale.text().home }}</a>
        }
      </section>
    </main>
  `,
})
export class StatusPage {
  readonly code = input.required<'403' | '404'>();
  protected readonly locale = inject(PlatformLocale);
  protected readonly user = inject(PlatformAuthentication).user;
}
