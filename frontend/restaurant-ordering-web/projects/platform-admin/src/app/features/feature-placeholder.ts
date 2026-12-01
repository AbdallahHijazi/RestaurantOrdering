import { Component, inject, input } from '@angular/core';
import { PlatformLocale } from '../core/localization/platform-locale';
import { platformFeatures } from './platform-features';

@Component({
  template: '<h1>{{ feature()[locale.language()] }}</h1>',
})
export class FeaturePlaceholder {
  readonly feature = input.required<(typeof platformFeatures)[number]>();
  protected readonly locale = inject(PlatformLocale);
}
