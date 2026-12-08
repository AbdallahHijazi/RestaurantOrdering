import { Component, inject } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { PlatformLocale } from './core/localization/platform-locale';
import { PlatformHeader } from './shared/platform-header';

@Component({
  selector: 'platform-root',
  imports: [RouterOutlet, PlatformHeader],
  template: `
    <platform-header />
    <router-outlet />
  `,
})
export class PlatformApp {
  constructor() {
    inject(PlatformLocale);
  }
}
