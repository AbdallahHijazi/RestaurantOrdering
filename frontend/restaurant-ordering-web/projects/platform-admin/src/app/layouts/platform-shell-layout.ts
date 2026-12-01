import { Component, inject } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { PlatformLocale } from '../core/localization/platform-locale';
import { platformFeatures } from '../features/platform-features';

@Component({
  imports: [RouterLink, RouterLinkActive, RouterOutlet],
  template: `
    <div class="platform-main platform-shell">
      <nav [attr.aria-label]="locale.text().title">
        @for (feature of features; track feature.path) {
          <a [routerLink]="[feature.path]" routerLinkActive="current" ariaCurrentWhenActive="page">
            {{ feature[locale.language()] }}
          </a>
        }
      </nav>
      <main><router-outlet /></main>
    </div>
  `,
})
export class PlatformShellLayout {
  protected readonly locale = inject(PlatformLocale);
  protected readonly features = platformFeatures;
}
