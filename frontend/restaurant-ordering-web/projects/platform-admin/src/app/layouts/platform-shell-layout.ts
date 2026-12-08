import { DOCUMENT, NgTemplateOutlet } from '@angular/common';
import { Component, ElementRef, ViewEncapsulation, computed, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { filter, map } from 'rxjs';
import { PlatformAuthentication } from '../core/auth/platform-access';
import { PlatformLocale } from '../core/localization/platform-locale';
import { platformFeatures } from '../features/platform-features';
import { NotificationBell } from '../features/team/notification-page';
import { PlatformButton, PlatformDropdown, PlatformNotice } from '../shared/design/platform-ui';
import { PlatformTheme } from '../shared/platform-theme';
import { shellCopy, shellGroups, shellIcons } from './platform-shell-navigation';

@Component({
  selector: 'platform-shell-layout',
  imports: [NgTemplateOutlet, RouterLink, RouterLinkActive, RouterOutlet, PlatformButton, PlatformDropdown, PlatformNotice, NotificationBell],
  encapsulation: ViewEncapsulation.None,
  templateUrl: './platform-shell-layout.html',
  styleUrl: './platform-shell-layout.scss',
  host: { '(window:resize)': 'updateViewport()' },
})
export class PlatformShellLayout {
  protected readonly locale = inject(PlatformLocale);
  protected readonly theme = inject(PlatformTheme);
  private readonly auth = inject(PlatformAuthentication);
  private readonly router = inject(Router);
  private readonly window = inject(DOCUMENT).defaultView;
  private readonly drawer = viewChild.required<ElementRef<HTMLDialogElement>>('drawer');
  private readonly drawerClose = viewChild.required<ElementRef<HTMLButtonElement>>('drawerClose');
  private readonly trigger = viewChild.required<ElementRef<HTMLButtonElement>>('trigger');
  private readonly width = signal(this.window?.innerWidth ?? 1024);
  private readonly collapsedChoice = signal<boolean | undefined>(undefined);
  private readonly currentUrl = toSignal(
    this.router.events.pipe(filter(event => event instanceof NavigationEnd), map(event => event.urlAfterRedirects)),
    { initialValue: this.router.url },
  );

  protected readonly user = this.auth.user;
  protected readonly accountInitials = computed(() => {
    const localPart = this.user()?.email.split('@')[0] ?? '';
    return (localPart.match(/[\p{L}\p{N}]/gu) ?? []).slice(0, 2).join('').toUpperCase() || '•';
  });
  protected readonly drawerOpen = signal(false);
  protected readonly pending = signal(false);
  protected readonly failed = signal(false);
  protected readonly mobile = computed(() => this.width() < 768);
  protected readonly collapsed = computed(() => this.collapsedChoice() ?? this.width() < 1024);
  protected readonly canAiOperations = computed(() => this.user()?.permissions.includes('platform.ai.read') ?? false);
  protected readonly canNotifications = computed(() => this.user()?.permissions.includes('platform.notifications.read') ?? false);
  protected canUseCommercial(path: string): boolean {
    if (path === 'team-roles') return this.user()?.permissions.includes('platform.team.read') ?? false;
    if (path === 'support' || path === 'domains') return this.user()?.permissions.includes('platform.' + path + '.read') ?? false;
    if (path === 'notifications') return this.canNotifications();
    if (path === 'payments' || path === 'invoices') {
      return this.user()?.permissions.includes('platform.finance.read') ?? false;
    }
    return this.user()?.permissions.includes('platform.commercial.' + path) ?? false;
  }
  protected readonly canDashboard = computed(() => this.user()?.permissions.includes('platform.dashboard.view') ?? false);
  protected readonly canProfile = computed(() => this.user()?.permissions.includes('platform.profile.read') ?? false);
  protected readonly language = this.locale.language;
  protected readonly copy = computed(() => shellCopy[this.language()]);
  protected readonly page = computed(() => {
    const segment = this.router.parseUrl(this.currentUrl()).root.children['primary']?.segments[1]?.path;
    const feature = platformFeatures.find(item => item.path === segment);
    return feature?.[this.language()] ?? this.copy().account;
  });
  protected readonly groups = computed(() => shellGroups.map(group => ({
    key: group,
    features: platformFeatures.filter(feature => feature.group === group && (feature.path !== 'ai-operations' || this.canAiOperations())),
  })));
  protected readonly icons = shellIcons;

  constructor() {
    effect(() => {
      // An in-progress navigation already has a guard responsible for its outcome.
      if (!this.user() && !untracked(this.router.currentNavigation)) void this.router.navigate(['/login']);
    });
  }

  protected updateViewport(): void {
    this.width.set(this.window?.innerWidth ?? 1024);
    if (!this.mobile() && this.drawerOpen()) this.drawer().nativeElement.close();
  }

  protected toggleNavigation(): void {
    if (this.mobile()) {
      this.drawer().nativeElement.showModal();
      this.drawerClose().nativeElement.focus();
      this.drawerOpen.set(true);
    } else {
      this.collapsedChoice.set(!this.collapsed());
    }
  }

  protected closeDrawer(): void {
    if (this.drawer().nativeElement.open) this.drawer().nativeElement.close();
  }

  protected onDrawerClosed(): void {
    this.drawerOpen.set(false);
    this.trigger().nativeElement.focus();
  }

  protected async logout(): Promise<void> {
    if (this.pending()) return;
    this.pending.set(true);
    this.failed.set(false);
    try {
      await this.auth.logout();
    } catch {
      this.failed.set(true);
    } finally {
      this.pending.set(false);
    }
  }
}
