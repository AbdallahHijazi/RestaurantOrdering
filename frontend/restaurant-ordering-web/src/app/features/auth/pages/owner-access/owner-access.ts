import { HttpClient } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { API_BASE_URL } from '../../../../core/config/api-config';
import { LocaleService } from '../../../../core/localization/locale';

@Component({
  imports: [FormsModule, RouterLink],
  templateUrl: './owner-access.html',
  styles: ['main { max-inline-size: 30rem; margin: 2rem auto; padding: 1rem; } form, label { display: grid; gap: .6rem; } form { gap: 1rem; }'],
})
export class OwnerAccess {
  private readonly http = inject(HttpClient);
  readonly locale = inject(LocaleService);
  readonly pending = signal(false);
  readonly failed = signal(false);
  readonly completed = signal(false);
  userId = '';
  code = '';
  password = '';
  t(ar: string, en: string) { return this.locale.locale() === 'ar' ? ar : en; }

  submit() {
    if (this.pending()) return;
    this.pending.set(true);
    this.failed.set(false);
    this.http.post(API_BASE_URL + '/api/v1/auth/restaurant-owner-access', {
      userId: this.userId.trim(), code: this.code.trim(), password: this.password,
    }).pipe(finalize(() => this.pending.set(false))).subscribe({
      next: () => { this.code = ''; this.password = ''; this.completed.set(true); },
      error: () => { this.password = ''; this.failed.set(true); },
    });
  }
}

