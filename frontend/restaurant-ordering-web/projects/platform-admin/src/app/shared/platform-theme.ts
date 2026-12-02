import { DOCUMENT } from '@angular/common';
import { Injectable, inject, signal } from '@angular/core';

@Injectable({ providedIn: 'root' })
export class PlatformTheme {
  private readonly root = inject(DOCUMENT).documentElement;
  private readonly selection = signal(this.root.dataset['theme'] ?? 'system');
  readonly current = this.selection.asReadonly();

  set(theme: string): void {
    if (theme !== 'system' && theme !== 'light' && theme !== 'dark') return;
    this.root.dataset['theme'] = theme;
    this.selection.set(theme);
  }
}
