import { afterNextRender, Component, ElementRef, inject, input, viewChild } from '@angular/core';
import { RouterLink } from '@angular/router';
import { PlatformAuthentication } from '../core/auth/platform-access';
import { PlatformLocale } from '../core/localization/platform-locale';
import { PlatformButton, PlatformCard } from './design/platform-ui';

@Component({
  imports: [RouterLink, PlatformButton, PlatformCard],
  template: `
    <main class="platform-main status-page">
      <section platformCard class="status-card">
        <svg aria-hidden="true" viewBox="0 0 24 24">
          @if (code() === '403') {
            <path d="M6 11h12v10H6z M8 11V7a4 4 0 0 1 8 0v4 M12 15v3" />
          } @else {
            <path d="M14 3H6v18h12V7z M14 3v4h4 M9 13h6 M9 17h4" />
          }
        </svg>
        <span class="status-code">{{ code() }}</span>
        <h1 #heading tabindex="-1">{{ code() === '403' ? locale.text().forbidden : locale.text().notFound }}</h1>
        <p>
          @if (code() === '403') {
            {{ locale.language() === 'ar' ? 'صلاحيات حسابك لا تتيح الوصول إلى هذه الصفحة.' : 'Your account does not have permission to access this page.' }}
          } @else {
            {{ locale.language() === 'ar' ? 'قد يكون الرابط غير صحيح أو لم تعد الصفحة متاحة.' : 'The link may be incorrect or the page may no longer be available.' }}
          }
        </p>
        @if (code() === '403' && !user()) {
          <a platformButton="primary" routerLink="/login">{{ locale.text().login }}</a>
        } @else {
          <a platformButton="primary" routerLink="/">{{ locale.text().home }}</a>
        }
      </section>
    </main>
  `,
  styles: `
    .status-page { display: grid; justify-items: center; padding-block: clamp(2rem, 10vh, 6rem); }
    .status-card {
      inline-size: min(100%, 32rem);
      display: grid;
      justify-items: center;
      gap: var(--platform-space-md);
      padding: clamp(1rem, 5vw, 2rem);
      text-align: center;
      overflow-wrap: anywhere;
    }
    svg {
      inline-size: 2.75rem;
      block-size: 2.75rem;
      padding: var(--platform-space-sm);
      border-radius: var(--platform-radius);
      background: var(--platform-muted);
      color: var(--platform-accent);
      fill: none;
      stroke: currentColor;
      stroke-width: 1.5;
      stroke-linecap: round;
      stroke-linejoin: round;
    }
    .status-code { color: var(--platform-accent); font-family: var(--platform-mono); }
    h1, p { margin: 0; }
    h1 { font-size: clamp(1.5rem, 2.5vw, 2rem); }
    p { color: var(--platform-secondary); }
  `,
})
export class StatusPage {
  readonly code = input.required<'403' | '404'>();
  protected readonly locale = inject(PlatformLocale);
  protected readonly user = inject(PlatformAuthentication).user;
  private readonly heading = viewChild.required<ElementRef<HTMLElement>>('heading');

  constructor() {
    afterNextRender(() => this.heading().nativeElement.focus());
  }
}
