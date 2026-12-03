import { Component, input, signal } from '@angular/core';
import {
  PlatformBadge, PlatformButton, PlatformCard, PlatformDialog, PlatformDropdown,
  PlatformField, PlatformNotice, PlatformPagination, PlatformState, PlatformTable,
} from './platform-ui';

const copy = {
  en: {
    title: 'Platform design system', controls: 'Form controls', search: 'Search', option: 'Status',
    all: 'All statuses', action: 'Apply', secondary: 'Cancel', danger: 'Remove',
    states: 'States', loading: 'Loading', empty: 'No results', error: 'Unable to load',
    ready: 'Saved', warning: 'Review required', dialog: 'Confirmation', close: 'Close',
    menu: 'Actions', details: 'Details', table: 'Status styles', label: 'Label', status: 'Status',
    pages: 'Pagination', next: 'Next', previous: 'Previous', page: 'Page',
  },
  ar: {
    title: 'نظام تصميم المنصة', controls: 'عناصر النموذج', search: 'بحث', option: 'الحالة',
    all: 'كل الحالات', action: 'تطبيق', secondary: 'إلغاء', danger: 'إزالة',
    states: 'حالات العرض', loading: 'جارٍ التحميل', empty: 'لا توجد نتائج', error: 'تعذّر التحميل',
    ready: 'تم الحفظ', warning: 'تتطلب المراجعة', dialog: 'تأكيد', close: 'إغلاق',
    menu: 'الإجراءات', details: 'التفاصيل', table: 'أنماط الحالات', label: 'التسمية', status: 'الحالة',
    pages: 'الصفحات', next: 'التالي', previous: 'السابق', page: 'صفحة',
  },
} as const;

// Shared by component tests and the local screenshot harness.
@Component({
  selector: 'platform-design-fixture',
  imports: [
    PlatformBadge, PlatformButton, PlatformCard, PlatformDialog, PlatformDropdown,
    PlatformField, PlatformNotice, PlatformPagination, PlatformState, PlatformTable,
  ],
  template: `
    @let text = messages[language()];
    <main class="platform-main">
      <h1>{{ text.title }}</h1>
      <div class="platform-grid">
        <section platformCard>
          <h2>{{ text.controls }}</h2>
          <div platformField>
            <label for="fixture-search">{{ text.search }}</label>
            <input id="fixture-search" type="search" [placeholder]="text.search" />
          </div>
          <div platformField>
            <label for="fixture-status">{{ text.option }}</label>
            <select id="fixture-status">
              <option>{{ text.all }}</option><option>{{ text.ready }}</option>
            </select>
          </div>
          <div class="platform-actions">
            <button platformButton="primary" type="button" (click)="dialog.open()">{{ text.action }}</button>
            <button platformButton="secondary" type="button">{{ text.secondary }}</button>
            <button platformButton="danger" type="button">{{ text.danger }}</button>
          </div>
          <platform-dropdown #dropdown [label]="text.menu">
            <button type="button" (click)="dropdown.close(); dialog.open()">{{ text.details }}</button>
          </platform-dropdown>
        </section>
        <section platformCard>
          <h2>{{ text.states }}</h2>
          <platform-notice tone="success">{{ text.ready }}</platform-notice>
          <platform-notice tone="warning">{{ text.warning }}</platform-notice>
          <platform-state kind="loading" [label]="text.loading" />
          <platform-state kind="empty" [label]="text.empty" />
          <platform-state kind="error" [label]="text.error" />
        </section>
        <section platformCard>
          <div class="platform-table-region" tabindex="0" role="region" [attr.aria-label]="text.table">
            <table platformTable>
              <caption>{{ text.table }}</caption>
              <thead><tr><th scope="col">{{ text.label }}</th><th scope="col">{{ text.status }}</th></tr></thead>
              <tbody>
                <tr><th scope="row">{{ text.ready }}</th><td><span platformBadge="success">{{ text.ready }}</span></td></tr>
                <tr><th scope="row">{{ text.warning }}</th><td><span platformBadge="warning">{{ text.warning }}</span></td></tr>
                <tr><th scope="row">{{ text.error }}</th><td><span platformBadge="danger">{{ text.error }}</span></td></tr>
              </tbody>
            </table>
          </div>
          <div class="platform-actions" dir="ltr">
            <bdi platformBadge="usd">USD</bdi><bdi platformBadge="eur">EUR</bdi><bdi platformBadge="sar">SAR</bdi>
          </div>
          <platform-pagination [page]="page()" [pages]="2" [label]="text.pages"
            [pageLabel]="text.page + ' ' + page()" [previousLabel]="text.previous" [nextLabel]="text.next"
            (pageChange)="page.set($event)" />
        </section>
      </div>
      <platform-dialog #dialog [label]="text.dialog" [closeLabel]="text.close">
        <p>{{ text.details }}</p>
      </platform-dialog>
    </main>
  `,
  styles: `
    section { display: flex; flex-direction: column; gap: var(--platform-space-md); }
    h2 { margin: 0; }
    platform-state { padding-block: var(--platform-space-sm); }
    platform-state[kind='empty'], platform-state[kind='error'] { padding-block: var(--platform-space-lg); }
  `,
})
export class PlatformDesignFixture {
  readonly language = input<'ar' | 'en'>('en');
  protected readonly messages = copy;
  protected readonly page = signal(1);
}
