import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, inject } from '@angular/core';
import { PlatformLocale } from '../../core/localization/platform-locale';
import { PlatformBadge, PlatformCard } from '../../shared/design/platform-ui';
import { dashboardCopy } from './dashboard-copy';

@Component({
  imports: [NgTemplateOutlet, PlatformBadge, PlatformCard],
  templateUrl: './dashboard-page.html',
  styleUrl: './dashboard-page.scss',
})
export class DashboardPage {
  private readonly locale = inject(PlatformLocale);
  protected readonly copy = computed(() => dashboardCopy[this.locale.language()]);
}
