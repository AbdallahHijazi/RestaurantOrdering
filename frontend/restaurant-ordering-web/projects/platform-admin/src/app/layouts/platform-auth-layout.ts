import { Component, ViewEncapsulation, inject } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { PlatformLocale } from '../core/localization/platform-locale';
import { PlatformTheme } from '../shared/platform-theme';

@Component({
  selector: 'platform-auth-layout',
  imports: [RouterOutlet],
  encapsulation: ViewEncapsulation.None,
  styleUrl: './platform-auth-layout.scss',
  template: `
    <main class="platform-login-layout">
      <div class="platform-login-art" aria-hidden="true">
        <div class="platform-login-art__stack">
          <div class="platform-login-art__sheet">
            <span class="platform-login-art__tile"></span>
            <div class="platform-login-art__lines"><i></i><i></i><i></i></div>
          </div>
          <span class="platform-login-art__chip"></span>
        </div>
      </div>
      <section class="platform-login-layout__content">
        <div class="platform-login-layout__preferences">
          <select #language [attr.aria-label]="locale.language() === 'ar' ? 'اللغة' : 'Language'"
            [value]="locale.language()" (change)="locale.setLanguage(language.value === 'en' ? 'en' : 'ar')">
            <option value="ar" lang="ar">العربية</option>
            <option value="en" lang="en">English</option>
          </select>
          <select #appearance [attr.aria-label]="locale.text().theme" [value]="theme.current()"
            (change)="theme.set(appearance.value)">
            <option value="system">{{ locale.text().system }}</option>
            <option value="light">{{ locale.text().light }}</option>
            <option value="dark">{{ locale.text().dark }}</option>
          </select>
        </div>
        <router-outlet />
      </section>
    </main>
  `,
})
export class PlatformAuthLayout {
  protected readonly locale = inject(PlatformLocale);
  protected readonly theme = inject(PlatformTheme);
}
