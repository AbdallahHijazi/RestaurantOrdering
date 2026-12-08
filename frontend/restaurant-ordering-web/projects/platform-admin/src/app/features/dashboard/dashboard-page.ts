import { HttpClient } from '@angular/common/http';
import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, inject, signal, DestroyRef } from '@angular/core';
import { PlatformLocale } from '../../core/localization/platform-locale';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { PlatformBadge, PlatformCard, PlatformState } from '../../shared/design/platform-ui';
import { dashboardCopy } from './dashboard-copy';
import { AiOperationsApi, Dashboard as AiDashboard } from '../ai-operations/ai-operations-api';
import { PlatformAuthentication } from '../../core/auth/platform-access';

interface Amount { currency: string; amount: number }
interface CommercialMetrics {
  restaurants: number; activeRestaurants: number; customers: number; activeSubscriptions: number;
  trialSubscriptions: number; expiringSubscriptions: number; expiredSubscriptions: number;
  plans: { id: string; name: string; count: number }[];
  collected: Amount[] | null; mrr: Amount[] | null;
  arr?: Amount[];
  financialTotals?: { currency: string; outstanding: number; overdue: number; refunded: number; netReceipts: number }[];
}

@Component({
  imports: [NgTemplateOutlet, PlatformBadge, PlatformCard, PlatformState],
  templateUrl: './dashboard-page.html',
  styleUrl: './dashboard-page.scss',
})
export class DashboardPage {
  private readonly http = inject(HttpClient);
  private readonly destroy = inject(DestroyRef);
  private readonly aiApi = inject(AiOperationsApi);
  private readonly auth = inject(PlatformAuthentication);
  protected readonly metrics = signal<CommercialMetrics | null>(null);
  protected readonly loading = signal(false);
  protected readonly failed = signal(false);
  protected readonly ai = signal<AiDashboard | null>(null);
  protected readonly aiLoading = signal(false);
  protected readonly aiFailed = signal(false);
  protected readonly mayReadAi = computed(() => this.auth.user()?.permissions.includes('platform.ai.read') ?? false);
  protected readonly extra = computed(() => {
    const metrics = this.metrics();
    return metrics ? [
      [this.t('المطاعم النشطة', 'Active restaurants'), metrics.activeRestaurants],
      [this.t('العملاء التجاريون', 'Commercial customers'), metrics.customers],
      [this.t('الاشتراكات القريبة من الانتهاء', 'Subscriptions expiring within 30 days'), metrics.expiringSubscriptions],
      [this.t('الاشتراكات المنتهية', 'Expired subscriptions'), metrics.expiredSubscriptions],
    ] as const : [];
  });
  constructor() {
    this.load();
    if (this.mayReadAi()) this.loadAi();
  }

  protected loadAi(): void {
    if (!this.mayReadAi() || this.aiLoading()) return;
    this.aiLoading.set(true);
    this.aiFailed.set(false);
    const now = new Date();
    const from = new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth(), 1)).toISOString().slice(0, 10);
    const to = new Date(now.getTime() + 86400000).toISOString().slice(0, 10);
    this.aiApi.overview({ from, to, restaurantId: '', provider: '', model: '', category: '', outcome: '', financialState: '' })
      .pipe(takeUntilDestroyed(this.destroy)).subscribe({
        next: value => { this.ai.set(value); this.aiLoading.set(false); },
        error: () => { this.aiFailed.set(true); this.aiLoading.set(false); },
      });
  }
  protected load() {
    if (this.loading()) return;
    this.loading.set(true);
    this.failed.set(false);
    this.http.get<CommercialMetrics | null>('/api/v1/platform/dashboard').pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: result => { this.metrics.set(result); this.loading.set(false); },
        error: () => { this.failed.set(true); this.loading.set(false); },
      });
  }
  protected t(ar: string, en: string) { return this.locale.language() === 'ar' ? ar : en; }
  protected number(value: number) { return new Intl.NumberFormat(this.locale.language()).format(value); }
  protected money(value: Amount) {
    return new Intl.NumberFormat(this.locale.language(), { style: 'currency', currency: value.currency,
      maximumFractionDigits: 4 }).format(value.amount);
  }
  protected metricValue(index: number): string | null {
    const m = this.metrics();
    if (!m) return null;
    if (index === 0) return this.number(m.restaurants);
    if (index === 1) return this.number(m.activeSubscriptions);
    if (index === 2) return m.mrr?.length ? m.mrr.map(money => this.money(money)).join(' · ') : null;
    if (index === 4) return this.number(m.trialSubscriptions);
    return null;
  }
  private readonly locale = inject(PlatformLocale);
  protected readonly copy = computed(() => dashboardCopy[this.locale.language()]);
}
