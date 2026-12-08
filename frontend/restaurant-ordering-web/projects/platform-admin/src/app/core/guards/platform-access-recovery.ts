import { Injectable, signal } from '@angular/core';
import { UrlTree } from '@angular/router';
import { AccessFailure } from '../http/platform-access-check';

@Injectable({ providedIn: 'root' })
export class PlatformAccessRecovery {
  private readonly failure = signal<{ reason: AccessFailure; target: UrlTree } | null>(null);
  readonly issue = this.failure.asReadonly();

  report(reason: AccessFailure, target: UrlTree): void {
    this.failure.set({ reason, target });
  }

  clear(): void {
    this.failure.set(null);
  }
}
