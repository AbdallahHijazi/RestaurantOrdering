import { DOCUMENT } from '@angular/common';
import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { PlatformButton } from './design/platform-ui';
import { PlatformLocale } from '../core/localization/platform-locale';

@Component({
  selector: 'platform-header',
  imports: [RouterLink, PlatformButton],
  template: `
    <header class="platform-header">
      <a class="platform-brand" routerLink="/">{{ locale.text().title }}</a>
      <div class="platform-controls">
        <div class="platform-languages">
          <button platformButton="secondary" type="button" lang="ar" [attr.aria-pressed]="locale.language() === 'ar'"
            (click)="locale.setLanguage('ar')">العربية</button>
          <button platformButton="secondary" type="button" lang="en" [attr.aria-pressed]="locale.language() === 'en'"
            (click)="locale.setLanguage('en')">English</button>
        </div>
        <label>
          {{ locale.text().theme }}
          <select #theme (change)="setTheme(theme.value)">
            <option value="system">{{ locale.text().system }}</option>
            <option value="light">{{ locale.text().light }}</option>
            <option value="dark">{{ locale.text().dark }}</option>
          </select>
        </label>
      </div>
    </header>
  `,
})
export class PlatformHeader {
  private readonly document = inject(DOCUMENT);
  protected readonly locale = inject(PlatformLocale);

  protected setTheme(theme: string): void {
    this.document.documentElement.dataset['theme'] = theme;
  }
}
