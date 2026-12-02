import { Component, Directive, computed, input, output, viewChild, ElementRef } from '@angular/core';

@Directive({
  selector: 'button[platformButton], a[platformButton]',
  host: {
    '[class.platform-button]': 'true',
    '[class.platform-button--primary]': "variant() === 'primary'",
    '[class.platform-button--danger]': "variant() === 'danger'",
    '[class.platform-button--compact]': 'compact()',
  },
})
export class PlatformButton {
  readonly variant = input<'primary' | 'secondary' | 'danger'>('secondary', { alias: 'platformButton' });
  readonly compact = input(false);
}

@Directive({ selector: '[platformField]', host: { class: 'platform-field' } })
export class PlatformField {}

@Directive({ selector: '[platformCard]', host: { class: 'platform-card' } })
export class PlatformCard {}

@Directive({ selector: 'table[platformTable]', host: { class: 'platform-table' } })
export class PlatformTable {}

@Directive({
  selector: '[platformBadge]',
  host: { '[class]': "'platform-badge platform-badge--' + tone()" },
})
export class PlatformBadge {
  readonly tone = input<'neutral' | 'success' | 'warning' | 'danger' | 'info' | 'usd' | 'eur' | 'sar'>(
    'neutral', { alias: 'platformBadge' },
  );
}

@Component({
  selector: 'platform-notice',
  host: {
    '[class]': "'platform-notice platform-notice--' + tone()",
    '[attr.role]': "tone() === 'danger' ? 'alert' : 'status'",
  },
  template: '<ng-content />',
})
export class PlatformNotice {
  readonly tone = input<'success' | 'warning' | 'danger' | 'info'>('info');
}

@Component({
  selector: 'platform-state',
  host: {
    '[class]': "'platform-state platform-state--' + kind()",
    '[attr.role]': "kind() === 'error' ? 'alert' : 'status'",
  },
  template: `
    @if (kind() === 'loading') { <span class="platform-spinner" aria-hidden="true"></span> }
    <strong>{{ label() }}</strong>
    <ng-content />
  `,
})
export class PlatformState {
  readonly kind = input.required<'loading' | 'empty' | 'error'>();
  readonly label = input.required<string>();
}

@Component({
  selector: 'platform-dialog',
  template: `
    <dialog #dialog class="platform-dialog" [attr.aria-label]="label()" (close)="closed.emit()">
      <h2>{{ label() }}</h2>
      <ng-content />
      <form method="dialog" class="platform-actions"><button type="submit">{{ closeLabel() }}</button></form>
    </dialog>
  `,
})
export class PlatformDialog {
  readonly label = input.required<string>();
  readonly closeLabel = input.required<string>();
  readonly closed = output<void>();
  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dialog');

  open(): void {
    const dialog = this.dialog().nativeElement;
    if (!dialog.open) dialog.showModal();
  }

  close(): void {
    this.dialog().nativeElement.close();
  }
}

@Component({
  selector: 'platform-dropdown',
  host: { '(document:click)': 'dismissOutside($event)', '(keydown.escape)': 'dismissWithKeyboard($event)' },
  template: `
    <details #details class="platform-dropdown">
      <summary #trigger class="platform-button" [attr.aria-label]="accessibleLabel()">{{ label() }}</summary>
      <div class="platform-dropdown__content"><ng-content /></div>
    </details>
  `,
})
export class PlatformDropdown {
  readonly label = input.required<string>();
  readonly accessibleLabel = input<string>();
  private readonly details = viewChild.required<ElementRef<HTMLDetailsElement>>('details');
  private readonly trigger = viewChild.required<ElementRef<HTMLElement>>('trigger');

  close(): void {
    this.details().nativeElement.open = false;
  }

  protected dismissOutside(event: MouseEvent): void {
    const details = this.details().nativeElement;
    if (details.open && !event.composedPath().includes(details)) this.close();
  }

  protected dismissWithKeyboard(event: Event): void {
    if (!this.details().nativeElement.open) return;
    event.stopPropagation();
    event.preventDefault();
    this.close();
    this.trigger().nativeElement.focus();
  }
}

@Component({
  selector: 'platform-pagination',
  template: `
    <nav class="platform-actions platform-pagination" [attr.aria-label]="label()">
      <button type="button" [disabled]="current() <= 1" (click)="change(-1)">{{ previousLabel() }}</button>
      <span aria-live="polite">{{ pageLabel() }}</span>
      <button type="button" [disabled]="current() >= count()" (click)="change(1)">{{ nextLabel() }}</button>
    </nav>
  `,
})
export class PlatformPagination {
  readonly label = input.required<string>();
  readonly previousLabel = input.required<string>();
  readonly nextLabel = input.required<string>();
  readonly pageLabel = input.required<string>();
  readonly page = input.required<number>();
  readonly pages = input.required<number>();
  readonly pageChange = output<number>();
  protected readonly count = computed(() => Math.max(1, this.pages()));
  protected readonly current = computed(() => Math.min(this.count(), Math.max(1, this.page())));

  protected change(delta: number): void {
    const next = this.current() + delta;
    if (next >= 1 && next <= this.count()) this.pageChange.emit(next);
  }
}
