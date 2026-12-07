import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { PlatformAuthentication } from '../../core/auth/platform-access';
import { PlatformLocale } from '../../core/localization/platform-locale';
import { FinancePage } from './finance-page';

describe('Platform finance', () => {
  function setUp(kind: string, permissions: string[]) {
    const empty = convertToParamMap({});
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(),
        { provide: ActivatedRoute, useValue: { snapshot: { data: { financeKind: kind }, paramMap: empty }, queryParamMap: of(empty) } },
        { provide: PlatformAuthentication, useValue: { user: () => ({ permissions }) } }],
    });
    const locale = TestBed.inject(PlatformLocale);
    const previous = locale.language();
    locale.setLanguage('en');
    return { fixture: TestBed.createComponent(FinancePage), http: TestBed.inject(HttpTestingController),
      restore: () => locale.setLanguage(previous) };
  }

  it('renders two separate currencies and withholds financial writes from a reader', () => {
    const { fixture, http, restore } = setUp('invoices', ['platform.finance.read']);
    try {
      http.expectOne(request => request.url.endsWith('/finance/invoices')).flush({
        items: [{ id: '1', customerId: 'test', number: 'INV-1', total: 15, currency: 'USD' },
          { id: '2', customerId: 'test', number: 'INV-2', total: 500, currency: 'JPY' }],
        totalCount: 2, pageSize: 25,
      });
      fixture.detectChanges();
      const root: HTMLElement = fixture.nativeElement;
      const rows = root.querySelectorAll('tbody tr');
      expect(rows.length).toBe(2);
      expect(rows[0].textContent).toContain('$15.00');
      expect(rows[1].textContent).toMatch(/[¥]500/);
      expect(root.textContent).not.toContain('Create invoice');
      http.verify();
    } finally {
      restore();
    }
  });

  it('retries a failed report and keeps an empty report distinct from the error', () => {
    const { fixture, http, restore } = setUp('financial-reports', ['platform.finance.read']);
    try {
      const first = http.expectOne(request => request.url.endsWith('/finance/report'));
      expect(first.request.params.get('from')).toMatch(/^\d{4}-\d{2}-\d{2}$/);
      first.flush({}, { status: 503, statusText: 'Unavailable' });
      fixture.detectChanges();
      const root: HTMLElement = fixture.nativeElement;
      expect(root.querySelector('platform-state[role=alert]')?.textContent).toContain('Unable to load records');
      root.querySelector<HTMLButtonElement>('platform-state button')?.click();
      http.expectOne(request => request.url.endsWith('/finance/report')).flush([]);
      fixture.detectChanges();
      expect(root.querySelector('platform-state[role=status]')?.textContent).toContain('No transactions in this period');
      expect(root.textContent).not.toContain('Export CSV');
      http.verify();
    } finally {
      restore();
    }
  });
});
