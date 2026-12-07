import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { PlatformAuthentication, PlatformUser } from '../core/auth/platform-access';
import { PlatformLocale } from '../core/localization/platform-locale';
import { PlatformShellLayout } from './platform-shell-layout';

@Component({ template: '<h1>Route content</h1>' })
class RouteContent {}

describe('Platform Admin application shell', () => {
  const owner: PlatformUser = {
    id: 'test-id', email: 'owner@example.test', roles: ['PlatformOwner'],
    permissions: ['platform.dashboard.view', 'platform.profile.read', 'platform.notifications.read'],
  };
  const originalWidth = Object.getOwnPropertyDescriptor(window, 'innerWidth')!;
  const originalTheme = document.documentElement.dataset['theme'];
  const originalLanguage = document.documentElement.lang;
  const originalDirection = document.documentElement.dir;
  let user: ReturnType<typeof signal<PlatformUser | null>>;
  let logout: ReturnType<typeof vi.fn>;
  let harness: RouterTestingHarness;
  let root: HTMLElement;

  const resize = (width: number) => {
    Object.defineProperty(window, 'innerWidth', { configurable: true, value: width });
    window.dispatchEvent(new Event('resize'));
  };

  beforeEach(async () => {
    resize(1366);
    user = signal(owner);
    logout = vi.fn(async () => { user.set(null); });
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          {
            path: 'admin', component: PlatformShellLayout,
            children: [{ path: 'dashboard', component: RouteContent }, { path: 'profile', component: RouteContent }],
          },
          { path: 'login', component: RouteContent },
        ]),
        { provide: PlatformAuthentication, useValue: { user, logout } },
      ],
    });
    TestBed.inject(PlatformLocale).setLanguage('en');
    harness = await RouterTestingHarness.create('/admin/dashboard');
    root = harness.routeNativeElement!;
  });

  afterEach(() => {
    Object.defineProperty(window, 'innerWidth', originalWidth);
    if (originalTheme === undefined) delete document.documentElement.dataset['theme'];
    else document.documentElement.dataset['theme'] = originalTheme;
    document.documentElement.lang = originalLanguage;
    document.documentElement.dir = originalDirection;
  });

  it('links the dashboard and notifications and keeps unavailable destinations disabled', () => {
    const sidebar = root.querySelector('.shell-sidebar')!;
    expect(sidebar.querySelectorAll('.shell-navigation__group')).toHaveLength(5);
    expect(sidebar.querySelectorAll('.shell-destination')).toHaveLength(14);
    expect(sidebar.querySelectorAll('[aria-disabled=true]')).toHaveLength(12);
    expect(sidebar.querySelector('a[href="/admin/notifications"]')).not.toBeNull();
    expect(sidebar.querySelector('a[aria-current=page]')?.getAttribute('href')).toBe('/admin/dashboard');
    expect(sidebar.querySelector('[aria-disabled=true][href]')).toBeNull();
    expect(root.querySelector('.shell-breadcrumb [aria-current=page]')?.textContent).toBe('Dashboard');
  });

  it('keeps dashboard and profile destinations unavailable without their permissions', () => {
    user.set({ ...owner, permissions: [] });
    harness.detectChanges();
    expect(root.querySelector('.shell-sidebar a')).toBeNull();
    expect(root.querySelector('.shell-account a')).toBeNull();
    expect(root.querySelector('.shell-sidebar [aria-disabled=true]')?.getAttribute('aria-label')).toContain('Dashboard');
  });

  it('collapses and expands desktop navigation and defaults to the rail at tablet widths', () => {
    const toggle = root.querySelector<HTMLButtonElement>('.shell-toggle')!;
    resize(820);
    harness.detectChanges();
    expect(toggle.getAttribute('aria-expanded')).toBe('false');
    toggle.click();
    harness.detectChanges();
    expect(toggle.getAttribute('aria-expanded')).toBe('true');
    toggle.click();
    harness.detectChanges();
    expect(root.querySelector('.platform-admin-shell')?.classList.contains('is-collapsed')).toBe(true);
  });

  it('opens and closes the mobile dialog and restores focus to the navigation trigger', () => {
    resize(390);
    harness.detectChanges();
    const trigger = root.querySelector<HTMLButtonElement>('.shell-toggle')!;
    const drawer = root.querySelector<HTMLDialogElement>('dialog')!;
    drawer.showModal = vi.fn(() => { drawer.open = true; });
    drawer.close = vi.fn(() => { drawer.open = false; drawer.dispatchEvent(new Event('close')); });
    trigger.click();
    harness.detectChanges();
    expect(drawer.showModal).toHaveBeenCalledOnce();
    expect(trigger.getAttribute('aria-expanded')).toBe('true');
    drawer.querySelector('button')!.click();
    harness.detectChanges();
    expect(drawer.close).toHaveBeenCalledOnce();
    expect(trigger.getAttribute('aria-expanded')).toBe('false');
    expect(document.activeElement).toBe(trigger);
  });

  it('shows the current account and updates the active page after profile navigation', async () => {
    const account = root.querySelector('.shell-account')!;
    expect(account.querySelector('summary')?.textContent).toBe('OW');
    expect(account.querySelector('summary')?.getAttribute('aria-label')).toBe('Account');
    expect(account.querySelector('.shell-account__identity bdi')?.textContent).toBe(owner.email);
    expect(account.querySelector('.shell-account__identity')?.textContent).toContain('PlatformOwner');
    expect(account.querySelector('a')?.getAttribute('href')).toBe('/admin/profile');
    await harness.navigateByUrl('/admin/profile');
    harness.detectChanges();
    expect(root.querySelector('.shell-breadcrumb strong')?.textContent).toBe('Account');
    expect(root.querySelector('.shell-account a')?.getAttribute('aria-current')).toBe('page');
    expect(root.querySelector('.shell-sidebar a')?.getAttribute('aria-current')).toBeNull();
  });

  it('switches locale and theme through the shell controls', () => {
    const [language, theme] = Array.from(root.querySelectorAll('select'));
    language.value = 'ar';
    language.dispatchEvent(new Event('change'));
    theme.value = 'dark';
    theme.dispatchEvent(new Event('change'));
    harness.detectChanges();
    expect(document.documentElement.dir).toBe('rtl');
    expect(document.documentElement.dataset['theme']).toBe('dark');
    expect(root.querySelector('.shell-breadcrumb strong')?.textContent).toBe('لوحة المعلومات');
  });

  it('calls the logout service and redirects to login when the session ends', async () => {
    root.querySelector<HTMLButtonElement>('.shell-account button')!.click();
    await harness.fixture.whenStable();
    expect(logout).toHaveBeenCalledOnce();
    expect(TestBed.inject(Router).url).toBe('/login');
  });
});
