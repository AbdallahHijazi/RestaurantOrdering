import { HttpErrorResponse } from '@angular/common/http';
import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router, withComponentInputBinding } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { PlatformAuthentication, PlatformUser } from '../../core/auth/platform-access';
import { PlatformLocale } from '../../core/localization/platform-locale';
import { routes } from '../../app.routes';
import { platformRoutes } from '../platform.routes';
import { PlatformProfilePage } from './platform-profile-page';

@Component({ template: 'Destination' })
class Destination {}

describe('Platform profile and error states', () => {
  const account = {
    id: 'internal-id', email: 'owner@example.test', roles: ['PlatformOwner'],
    permissions: ['platform.profile.read'], accessToken: 'sensitive-fixture',
  };
  const user = signal<PlatformUser | null>(account);
  const loadCurrentUser = vi.fn<() => Promise<PlatformUser>>();
  const profile = platformRoutes.find(route => route.path === 'profile')!;

  beforeEach(() => {
    user.set(account);
    loadCurrentUser.mockReset().mockResolvedValue(account);
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          profile,
          ...routes.filter(route => route.path === '403' || route.path === '404'),
          { path: 'login', component: Destination },
          { path: '', pathMatch: 'full', component: Destination },
          routes.at(-1)!,
        ], withComponentInputBinding()),
        { provide: PlatformAuthentication, useValue: {
          user, loadCurrentUser, verifySession: async () => ({ authenticated: !!user() }),
        } },
      ],
    });
    TestBed.inject(PlatformLocale).setLanguage('en');
  });

  it('shows the API email and access only, focuses the heading and renders empty lists', async () => {
    const harness = await RouterTestingHarness.create('/profile');
    const page = harness.routeNativeElement!;
    expect(page.textContent).toContain(account.email);
    expect(page.textContent).toContain('PlatformOwner');
    expect(page.textContent).toContain('platform.profile.read');
    expect(page.textContent).not.toMatch(/internal-id|sensitive-fixture/);
    expect(document.activeElement).toBe(page.querySelector('h1'));
    user.set({ ...account, roles: [], permissions: [] });
    harness.detectChanges();
    expect(page.querySelectorAll('.platform-state--empty')).toHaveLength(2);
  });

  it('shows network and server errors separately and retries a single request at a time', async () => {
    const harness = await RouterTestingHarness.create('/profile');
    const page = harness.routeNativeElement!;
    const button = page.querySelector('button')!;
    let fail!: (error: HttpErrorResponse) => void;
    loadCurrentUser.mockImplementationOnce(() => new Promise((_, reject) => { fail = reject; }));
    button.click();
    button.click();
    harness.detectChanges();
    expect(loadCurrentUser).toHaveBeenCalledTimes(2);
    expect(page.querySelector('.platform-state--loading')).toBeTruthy();
    expect(button.getAttribute('aria-disabled')).toBe('true');
    fail(new HttpErrorResponse({ status: 0 }));
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(page.querySelector('[role=alert]')?.textContent).toContain('Could not reach');
    expect(button.textContent).toContain('Try again');
    loadCurrentUser.mockRejectedValueOnce(new HttpErrorResponse({ status: 500, error: 'internal stack trace' }));
    button.click();
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(page.querySelector('[role=alert]')?.textContent).toContain('could not be refreshed');
    expect(page.textContent).not.toContain('internal stack trace');
    button.click();
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(page.querySelector('[role=alert]')).toBeNull();
  });

  it('routes forbidden users to a safe home link and unauthenticated users to sign in', async () => {
    loadCurrentUser.mockResolvedValueOnce({ ...account, permissions: [] });
    const harness = await RouterTestingHarness.create('/profile');
    const router = TestBed.inject(Router);
    expect(router.url).toBe('/403');
    expect(harness.routeNativeElement?.querySelector('a')?.getAttribute('href')).toBe('/');
    expect(document.activeElement).toBe(harness.routeNativeElement?.querySelector('h1'));
    await harness.navigateByUrl('/');
    expect(router.url).toBe('/');
    user.set(null);
    await harness.navigateByUrl('/profile', Destination);
    expect(router.url).toBe('/login');
    await harness.navigateByUrl('/403');
    expect(harness.routeNativeElement?.querySelector('a')?.getAttribute('href')).toBe('/login');
  });

  it('renders a translated 404 and public home link for unknown routes', async () => {
    TestBed.inject(PlatformLocale).setLanguage('ar');
    const harness = await RouterTestingHarness.create('/unknown');
    expect(harness.routeNativeElement?.textContent).toContain('الصفحة غير موجودة');
    expect(harness.routeNativeElement?.querySelector('a')?.getAttribute('href')).toBe('/');
    expect(harness.routeNativeElement?.querySelectorAll('svg')).toHaveLength(1);
  });
});
