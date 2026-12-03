import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { PlatformLocale } from '../../core/localization/platform-locale';

@Component({
  imports: [RouterLink],
  template: `
    <main class="platform-main">
      <section class="platform-panel">
        <h1>{{ locale.text().foundation }}</h1>
        <p>{{ locale.text().foundationDescription }}</p>
        <a routerLink="/login">{{ locale.text().login }}</a>
      </section>
    </main>
  `,
})
export class FoundationPage {
  protected readonly locale = inject(PlatformLocale);
}
