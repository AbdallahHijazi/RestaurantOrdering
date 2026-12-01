import { Component, inject } from '@angular/core';
import { PlatformLocale } from '../../core/localization/platform-locale';

@Component({
  template: '<h1>{{ locale.text().dashboard }}</h1>',
})
export class DashboardPage {
  protected readonly locale = inject(PlatformLocale);
}
