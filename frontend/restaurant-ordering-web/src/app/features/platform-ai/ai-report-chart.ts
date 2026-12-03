import { Component, computed, input } from '@angular/core';
import type { SeriesPoint } from './ai-operations-api';

@Component({
  selector: 'app-ai-report-chart',
  template: `
    <figure>
      <figcaption>{{ title() }}</figcaption>
      @if (series().length) {
        <ul [attr.aria-label]="title()">
          @for (point of series(); track $index) {
            <li>
              <span class="label"><bdi>{{ point.label }}</bdi></span>
              <span class="track" aria-hidden="true">
                <span class="bar" [style.inline-size.%]="point.percent"></span>
              </span>
              <span class="value" [attr.title]="point.label + ' · ' + point.value">
                <bdi>{{ point.value }}</bdi>
              </span>
            </li>
          }
        </ul>
      } @else {
        <p>{{ emptyText() }}</p>
      }
    </figure>
  `,
  styles: `
    :host { display: block; min-inline-size: 0; }
    figure { margin: 0; padding: 1.15rem; border: 1px solid var(--restaurant-border);
      border-radius: 1rem; background: var(--restaurant-surface); }
    figcaption { font-size: 1.15rem; font-weight: 700; margin-block-end: .9rem; }
    ul { list-style: none; padding: 0; margin: 0; max-block-size: 19rem; overflow: auto; }
    li { display: grid; grid-template-columns: minmax(5rem, 1fr) minmax(2.5rem, 1.4fr) minmax(3rem, auto);
      gap: .65rem; align-items: center; padding-block: .32rem; font-size: .84rem; }
    .label, .value { overflow-wrap: anywhere; }
    .value { text-align: end; font-variant-numeric: tabular-nums; }
    .track { display: block; border-radius: .5rem; block-size: .5rem; background: var(--restaurant-surface-muted); }
    .bar { display: block; border-radius: inherit; background: var(--restaurant-olive); block-size: 100%; }
    p { margin: 0; color: var(--restaurant-muted-text); }
  `,
})
export class AiReportChart {
  readonly title = input.required<string>();
  readonly points = input.required<SeriesPoint[]>();
  readonly metric = input.required<'estimatedCost' | 'tokens' | 'operations' | 'unknownCost' | 'uncertain'>();
  readonly currency = input<string | null>(null);
  readonly locale = input.required<string>();
  readonly emptyText = input.required<string>();

  readonly series = computed(() => {
    const points = this.points();
    const metric = this.metric();
    const currency = this.currency();
    const format = new Intl.NumberFormat(this.locale(), metric === 'estimatedCost' && currency
      ? { style: 'currency', currency, currencyDisplay: 'code', maximumFractionDigits: 12 }
      : { maximumFractionDigits: 0 });
    const maximum = Math.max(1e-12, ...points.map((point) => point.totals[metric] ?? 0));
    return points.map((point) => {
      const value = point.totals[metric];
      const label = /^\d{4}-\d{2}-\d{2}$/.test(point.label) ? new Intl.DateTimeFormat(this.locale(), {
        dateStyle: 'medium', timeZone: 'UTC',
      }).format(new Date(point.label)) : this.locale() === 'ar' ? point.labelAr ?? point.label : point.label;
      return { label, value: value == null ? '—' : format.format(value),
        percent: value == null ? 0 : value / maximum * 100 };
    });
  });
}
