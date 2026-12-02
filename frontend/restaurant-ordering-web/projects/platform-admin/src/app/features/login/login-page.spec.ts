import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { PlatformLocale } from '../../core/localization/platform-locale';
import { LoginPage } from './login-page';

describe('Platform Admin login page', () => {
  const endpoint = '/api/v1/platform/auth/login';
  let fixture: ComponentFixture<LoginPage>;
  let root: HTMLElement;
  let http: HttpTestingController;
  let navigate: ReturnType<typeof vi.spyOn>;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    TestBed.inject(PlatformLocale).setLanguage('en');
    navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(LoginPage);
    root = fixture.nativeElement;
    fixture.detectChanges();
  });

  afterEach(() => {
    http.verify();
    vi.restoreAllMocks();
  });

  const tick = () => new Promise(resolve => setTimeout(resolve, 0));

  function enter(selector: string, value: string): HTMLInputElement {
    const input = root.querySelector<HTMLInputElement>(selector)!;
    input.value = value;
    input.dispatchEvent(new Event('input', { bubbles: true }));
    fixture.detectChanges();
    return input;
  }

  function submit(): void {
    root.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    fixture.detectChanges();
  }

  it('validates empty and malformed fields and focuses the first invalid input', () => {
    submit();
    expect(document.activeElement?.id).toBe('platform-email');
    expect(root.querySelector('#platform-email-error')?.textContent).toContain('Enter your email');
    expect(root.querySelector('#platform-password-error')?.textContent).toContain('Enter your password');
    enter('#platform-email', 'invalid');
    submit();
    expect(root.querySelector('#platform-email-error')?.textContent).toContain('valid email');
    enter('#platform-email', 'admin@example.test');
    submit();
    expect(document.activeElement?.id).toBe('platform-password');
    http.expectNone(endpoint);
  });

  it('reveals and conceals the password without submitting', () => {
    const input = enter('#platform-password', 'Example123!');
    const toggle = root.querySelector<HTMLButtonElement>('.login__reveal')!;
    expect(toggle.type).toBe('button');
    toggle.click();
    fixture.detectChanges();
    expect(input.type).toBe('text');
    expect(toggle.getAttribute('aria-label')).toBe('Hide password');
    expect(input.value).toBe('Example123!');
    toggle.click();
    fixture.detectChanges();
    expect(input.type).toBe('password');
    http.expectNone(endpoint);
  });

  it.each([
    [['platform.dashboard.view', 'platform.profile.read'], 'dashboard'],
    [['platform.profile.read'], 'profile'],
  ])('uses the real authentication service and routes by granted permissions', async (permissions, route) => {
    const submitButton = root.querySelector('button[type=submit]')!;
    enter('#platform-email', 'admin@example.test');
    enter('#platform-password', 'Example123!');
    submit();
    submit();
    await tick();
    const request = http.expectOne(endpoint);
    expect(request.request.body).toEqual({ email: 'admin@example.test', password: 'Example123!' });
    expect(request.request.headers.get('X-Platform-Request')).toBe('1');
    expect(root.querySelector('form')?.getAttribute('aria-busy')).toBe('true');
    expect(submitButton.getAttribute('aria-disabled')).toBe('true');
    request.flush({
      accessToken: 'test-access', expiresAtUtc: new Date(Date.now() + 60_000).toISOString(),
      user: { id: 'test-user', email: 'admin@example.test', roles: [], permissions },
    });
    await tick();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(navigate).toHaveBeenCalledOnce();
    expect(navigate).toHaveBeenCalledWith(['/admin', route]);
    expect(root.querySelector('form')?.getAttribute('aria-busy')).toBe('false');
  });

  it.each([
    [401, 'Check your credentials'],
    [403, 'does not have access'],
    [429, 'Too many attempts'],
    [0, 'Connection failed'],
    [503, 'temporarily unavailable'],
  ])('shows a localized actionable error and permits retries for status %i', async (status, message) => {
    enter('#platform-email', 'admin@example.test');
    const password = enter('#platform-password', 'Example123!');
    submit();
    await tick();
    const request = http.expectOne(endpoint);
    if (status === 0) request.error(new ProgressEvent('error'));
    else request.flush({}, { status, statusText: 'Rejected' });
    await tick();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(root.querySelector('[role=alert]')?.textContent).toContain(message);
    expect(password.value).toBe('');
    expect(root.querySelector('form')?.getAttribute('aria-busy')).toBe('false');
    expect(navigate).not.toHaveBeenCalled();
  });
});
