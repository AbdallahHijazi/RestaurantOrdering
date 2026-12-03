import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { ApplicationRoles, type ApplicationRole } from '../../../../core/auth/application-roles';
import { AuthService } from '../../../../core/auth/auth.service';
import { AuthSessionService } from '../../../../core/auth/auth-session.service';
import { createTestSession } from '../../../../core/auth/test-jwt.util';
import { API_BASE_URL } from '../../../../core/config/api-config';
import { LocaleService } from '../../../../core/localization/locale';
import { DashboardPage } from './dashboard-page';

const restaurantId = 'cccccccc-cccc-cccc-cccc-cccccccccccc';
const base = `${API_BASE_URL}/api/v1/admin/restaurants/${restaurantId}`;
const emptySummary = {
  restaurantId,
  currencyCode: 'USD',
  timeZone: 'UTC',
  dayStartUtc: '2026-11-15T00:00:00Z',
  dayEndUtc: '2026-11-16T00:00:00Z',
  todayOrders: 0,
  todayCancelledOrders: 0,
  activeOrders: 0,
  todaySales: 0,
  averageOrderValue: 0,
};

describe('DashboardPage', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<DashboardPage>;
  let root: HTMLElement;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [DashboardPage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(LocaleService).setLocale('en');
  });

  afterEach(() => {
    http.verify();
    TestBed.inject(AuthSessionService).clearSession();
    TestBed.inject(LocaleService).setLocale('ar');
  });

  function open(role: ApplicationRole = ApplicationRoles.RestaurantOwner) {
    TestBed.inject(AuthSessionService).saveSession(createTestSession(role, restaurantId));
    TestBed.inject(AuthService).restoreSessionFromStorage();
    fixture = TestBed.createComponent(DashboardPage);
    root = fixture.nativeElement;
    fixture.detectChanges();

    const summary = http.expectOne({ method: 'GET', url: `${base}/dashboard/summary` });
    const orders = http.expectOne(request =>
      request.method === 'GET' && request.url === `${base}/orders` &&
      request.params.get('pageSize') === '5',
    );
    const activity = http.expectOne({ method: 'GET', url: `${base}/dashboard/activity?days=7` });
    return { summary, orders, activity };
  }

  function flushOtherRequests({ orders, activity }: ReturnType<typeof open>) {
    orders.flush({ items: [], totalCount: 0, pageNumber: 1, pageSize: 5 });
    activity.flush({ restaurantId, currencyCode: 'USD', timeZone: 'UTC', days: [] });
    fixture.detectChanges();
  }

  const values = () => Array.from(root.querySelectorAll('[data-testid^="dashboard-stat-"]'))
    .map(element => element.textContent!.trim());

  it('shows the owner welcome and links to the current restaurant workflows', () => {
    const requests = open();
    requests.summary.flush(emptySummary);
    flushOtherRequests(requests);

    expect(root.querySelector('.admin-dashboard__hero h2')?.textContent?.trim())
      .toBe('Welcome to your restaurant dashboard');
    expect(root.querySelector('.admin-dashboard__role strong')?.textContent?.trim())
      .toBe('Restaurant owner');
    expect(Array.from(root.querySelectorAll('.quick-actions a')).map(link => link.getAttribute('href')))
      .toEqual(['/admin/menu', '/admin/orders', '/admin/tables', '/admin/staff']);
  });

  it('distinguishes loading statistics from confirmed zero values on an empty day', () => {
    const requests = open();
    const stats = root.querySelector('.admin-dashboard__stats')!;
    const refresh = root.querySelector<HTMLButtonElement>('[data-testid="dashboard-refresh"]')!;
    expect(stats.getAttribute('aria-busy')).toBe('true');
    expect(refresh.disabled).toBe(true);
    expect(values()).toEqual(['—', '—', '—', '—']);

    requests.summary.flush(emptySummary);
    flushOtherRequests(requests);
    expect(stats.getAttribute('aria-busy')).toBe('false');
    expect(refresh.disabled).toBe(false);
    expect(values()).toEqual(['0', '0', '$0.00', '$0.00']);
    expect(root.textContent).toContain('No recent orders');
    expect(root.textContent).toContain('No orders in the last 7 days.');
    expect(root.querySelector('[data-testid="dashboard-stats-error"]')).toBeNull();
  });

  it('updates all four statistics from the restaurant summary on refresh', () => {
    const initial = open();
    initial.summary.flush({ ...emptySummary, todayOrders: 17, activeOrders: 6, todaySales: 255, averageOrderValue: 15 });
    flushOtherRequests(initial);
    expect(values()).toEqual(['17', '6', '$255.00', '$15.00']);

    root.querySelector<HTMLButtonElement>('[data-testid="dashboard-refresh"]')!.click();
    fixture.detectChanges();
    const summary = http.expectOne({ method: 'GET', url: `${base}/dashboard/summary` });
    const orders = http.expectOne(request => request.url === `${base}/orders`);
    const activity = http.expectOne(`${base}/dashboard/activity?days=7`);
    summary.flush({ ...emptySummary, todayOrders: 18, activeOrders: 7, todaySales: 288, averageOrderValue: 16 });
    flushOtherRequests({ summary, orders, activity });
    expect(values()).toEqual(['18', '7', '$288.00', '$16.00']);
  });

  it('identifies the restaurant manager without rendering a profile CTA', () => {
    const requests = open(ApplicationRoles.RestaurantManager);
    requests.summary.flush(emptySummary);
    flushOtherRequests(requests);
    expect(root.querySelector('.admin-dashboard__role strong')?.textContent?.trim())
      .toBe('Restaurant manager');
    expect(root.querySelector('a[href="/admin/restaurant-profile"]')).toBeNull();
  });
});
