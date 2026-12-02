import { afterNextRender, Component, computed, DestroyRef, ElementRef, inject, signal, viewChild } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { PlatformAccessRecovery } from '../core/guards/platform-access-recovery';
import { PlatformLocale } from '../core/localization/platform-locale';
import { PlatformButton, PlatformCard, PlatformState } from './design/platform-ui';

const messages = {
  en: {
    title: 'Unable to verify access', network: 'Could not reach the platform. Check your connection.',
    timeout: 'The connection timed out. Try again in a moment.',
    server: 'The platform could not verify access. Try again in a moment.',
    checking: 'Verifying access…', retry: 'Try again',
  },
  ar: {
    title: 'تعذر التحقق من الوصول', network: 'تعذر الاتصال بالمنصة. تحقّق من اتصالك.',
    timeout: 'انتهت مهلة الاتصال. حاول مجدداً بعد قليل.',
    server: 'تعذر التحقق من الوصول عبر المنصة. حاول مجدداً بعد قليل.',
    checking: 'جارٍ التحقق من الوصول…', retry: 'إعادة المحاولة',
  },
};

@Component({
  imports: [RouterLink, PlatformButton, PlatformCard, PlatformState],
  template: `
    <main class="platform-main">
      <section platformCard class="access-card">
        <h1 #heading tabindex="-1">{{ text().title }}</h1>
        @if (pending()) {
          <platform-state kind="loading" [label]="text().checking" />
        } @else {
          <platform-state kind="error" [label]="text()[issue()?.reason ?? 'server']" />
        }
        <div class="platform-actions">
          @if (issue()) {
            <button platformButton="primary" type="button" [attr.aria-disabled]="pending() ? 'true' : null"
              (click)="retry()">{{ text().retry }}</button>
          }
          <a platformButton="secondary" routerLink="/">{{ locale.text().home }}</a>
        </div>
      </section>
    </main>
  `,
  styles: `
    .access-card {
      display: grid;
      gap: var(--platform-space-md);
      max-inline-size: 32rem;
      margin: clamp(2rem, 10vh, 6rem) auto;
      overflow-wrap: anywhere;
    }
    h1 { margin: 0; font-size: clamp(1.5rem, 2.5vw, 2rem); }
  `,
})
export class PlatformAccessUnavailablePage {
  protected readonly locale = inject(PlatformLocale);
  private readonly recovery = inject(PlatformAccessRecovery);
  private readonly router = inject(Router);
  private readonly heading = viewChild.required<ElementRef<HTMLElement>>('heading');
  protected readonly issue = this.recovery.issue;
  protected readonly pending = signal(false);
  protected readonly text = computed(() => messages[this.locale.language()]);

  constructor() {
    afterNextRender(() => this.heading().nativeElement.focus());
    inject(DestroyRef).onDestroy(() => this.recovery.clear());
  }

  protected async retry(): Promise<void> {
    const issue = this.issue();
    if (!issue || this.pending()) return;
    this.pending.set(true);
    try {
      await this.router.navigateByUrl(issue.target);
    } finally {
      this.pending.set(false);
    }
  }
}
