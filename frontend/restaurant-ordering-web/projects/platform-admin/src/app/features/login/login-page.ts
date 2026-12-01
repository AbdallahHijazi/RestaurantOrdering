import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { PlatformLocale } from '../../core/localization/platform-locale';

@Component({
  imports: [RouterLink],
  template: `
    <section class="platform-panel">
      <h1>{{ locale.text().login }}</h1>
      <p>{{ locale.text().loginDescription }}</p>
      <a routerLink="/">{{ locale.text().home }}</a>
    </section>
  `,
})
export class LoginPage {
  protected readonly locale = inject(PlatformLocale);
}
