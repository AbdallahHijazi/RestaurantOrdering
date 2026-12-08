import { Component, signal } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { PlatformAuthentication, PlatformUser } from '../../core/auth/platform-access';
import { PlatformLocale } from '../../core/localization/platform-locale';
import { platformRoutes } from '../platform.routes';
import { DashboardPage } from './dashboard-page';

@Component({ template: 'Access denied' })
class DeniedPage {}

describe('DashboardPage', () => {
  it('marks all six KPIs and seven panels as unavailable without invented values or controls', () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    const fixture = TestBed.createComponent(DashboardPage);
    TestBed.inject(HttpTestingController).expectOne('/api/v1/platform/dashboard').flush(null, { status: 204, statusText: 'No Content' });
    TestBed.inject(PlatformLocale).setLanguage('en');
    fixture.detectChanges();
    const page: HTMLElement = fixture.nativeElement;
    const kpis = [...page.querySelectorAll('.dashboard-metric')];
    expect(kpis).toHaveLength(6);
    expect(kpis.map(kpi => kpi.querySelector('[platformBadge]')?.textContent)).toEqual(Array(6).fill('Unavailable'));
    expect(page.querySelectorAll('.dashboard-panel .dashboard-unavailable')).toHaveLength(7);
    expect(page.querySelector('canvas, svg, button, select, table, [role="progressbar"]')).toBeNull();
    expect(page.textContent).not.toMatch(/\d|%|\$|€|operational/i);
    TestBed.inject(PlatformLocale).setLanguage('ar');
    fixture.detectChanges();
    expect(page.querySelector('h1')?.textContent).toBe('لوحة التحكم التنفيذية والعمليات العامة');
    expect(page.querySelector('.dashboard-plot')?.textContent).toBe('سجل الإيرادات غير متاح.');
  });

  it('requires local permission and a successful platform access check before displaying the dashboard', async () => {
    const user = signal<PlatformUser>({
      id: 'test', email: 'owner@example.test', roles: [], permissions: [],
    });
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          ...platformRoutes.filter(route => route.path === 'dashboard'),
          { path: '403', component: DeniedPage },
        ]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: PlatformAuthentication, useValue: {
          user, verifySession: async () => ({ authenticated: true }), loadCurrentUser: async () => user(),
        } },
      ],
    });
    const http = TestBed.inject(HttpTestingController);
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/dashboard', DeniedPage);
    http.expectNone('/api/v1/platform/dashboard');

    user.update(current => ({ ...current, permissions: ['platform.dashboard.view'] }));
    const denied = harness.navigateByUrl('/dashboard', DeniedPage);
    await vi.waitFor(() => http.expectOne('/api/v1/platform/dashboard').flush(null, { status: 403, statusText: 'Forbidden' }));
    await denied;

    const allowed = harness.navigateByUrl('/dashboard', DashboardPage);
    await vi.waitFor(() => http.expectOne('/api/v1/platform/dashboard').flush(null, { status: 204, statusText: 'No Content' }));
    await allowed;
    http.expectOne('/api/v1/platform/dashboard').flush(null, { status: 204, statusText: 'No Content' });
    expect(harness.routeNativeElement?.querySelector('.dashboard')).toBeTruthy();
    http.verify();
  });
});
