import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { createEnvironmentInjector, EnvironmentInjector } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router, UrlSegment, UrlTree } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { PlatformAuthentication, platformAuthUrl } from '../auth/platform-access';
import { platformAccessGuard, platformPermissionGuard } from '../guards/platform-access.guard';
import { platformInterceptor } from './platform-http';

const user = {
  id: 'test-user',
  email: 'test@example.test',
  roles: ['PlatformAuditor'],
  permissions: ['platform.profile.read'],
};
const session = (accessToken: string) => ({
  accessToken, user, expiresAtUtc: new Date(Date.now() + 300_000).toISOString(),
});
const me = platformAuthUrl + '/me';

describe('Platform authentication guards and interceptor', () => {
  let http: HttpTestingController;
  let client: HttpClient;
  let auth: PlatformAuthentication;
  let router: Router;

  beforeEach(() => {
    let queue = Promise.resolve();
    vi.stubGlobal('navigator', {
      locks: {
        request: (_name: string, operation: () => Promise<unknown>) => {
          const pending = queue.then(operation);
          queue = pending.then(() => undefined, () => undefined);
          return pending;
        },
      },
    });
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(withInterceptors([platformInterceptor])), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    client = TestBed.inject(HttpClient);
    auth = TestBed.inject(PlatformAuthentication);
    router = TestBed.inject(Router);
    vi.spyOn(router, 'navigate').mockResolvedValue(true);
  });

  afterEach(() => {
    http.verify();
    vi.restoreAllMocks();
    vi.unstubAllGlobals();
  });

  const tick = async () => { await new Promise(resolve => setTimeout(resolve, 0)); };

  async function signIn(): Promise<void> {
    const pending = auth.login(user.email, 'test-password');
    await tick();
    const login = http.expectOne(platformAuthUrl + '/login');
    expect(login.request.headers.has('Authorization')).toBe(false);
    expect(login.request.headers.get('X-Platform-Request')).toBe('1');
    login.flush(session('first'));
    await pending;
  }

  function runGuard(guard: typeof platformAccessGuard) {
    return TestBed.runInInjectionContext(() => guard({ path: 'admin' }, [] as UrlSegment[], {} as never));
  }

  it('redirects an anonymous visitor to login and restores a valid cookie session', async () => {
    const anonymous = runGuard(platformAccessGuard);
    await tick();
    http.expectOne(platformAuthUrl + '/refresh').flush(null, { status: 401, statusText: 'Unauthorized' });
    expect(router.serializeUrl(await anonymous as UrlTree)).toBe('/login');

    const restored = runGuard(platformAccessGuard);
    await tick();
    http.expectOne(platformAuthUrl + '/refresh').flush(session('restored'));
    expect(await restored).toBe(true);
    expect(auth.user()).toEqual(user);
  });

  it('checks current permissions and redirects insufficient access to 403', async () => {
    await signIn();
    const denied = runGuard(platformPermissionGuard('platform.dashboard.view'));
    await tick();
    const request = http.expectOne(me);
    expect(request.request.headers.get('Authorization')).toBe('Bearer first');
    request.flush(user);
    expect(router.serializeUrl(await denied as UrlTree)).toBe('/403');

    const allowed = runGuard(platformPermissionGuard('platform.profile.read'));
    await tick();
    http.expectOne(me).flush(user);
    expect(await allowed).toBe(true);
  });

  it.each([
    ['network', new ProgressEvent('error'), 0],
    ['timeout', new DOMException('Timed out', 'TimeoutError'), 0],
    ['server', null, 500],
    ['server', null, 503],
  ])('fails closed for %s errors from the profile access check', async (_kind, cause, status) => {
    await signIn();
    const pending = runGuard(platformPermissionGuard('platform.profile.read'));
    await tick();
    const request = http.expectOne(me);
    expect(request.request.timeout).toBe(10_000);
    if (cause) request.error(cause as ProgressEvent);
    else request.flush(null, { status, statusText: 'Unavailable' });
    expect(router.serializeUrl(await pending as UrlTree)).toBe('/access-unavailable');
    expect(router.navigate).not.toHaveBeenCalled();
  });

  it('preserves transport failure from session restoration during navigation', async () => {
    const pending = runGuard(platformAccessGuard);
    await tick();
    http.expectOne(platformAuthUrl + '/refresh').flush(null, { status: 503, statusText: 'Unavailable' });
    expect(router.serializeUrl(await pending as UrlTree)).toBe('/access-unavailable');
    expect(auth.user()).toBeNull();
  });

  it('bounds navigation while sharing a background renewal without issuing another request', async () => {
    const background = auth.renew();
    await tick();
    const refresh = http.expectOne(platformAuthUrl + '/refresh');
    vi.useFakeTimers();
    try {
      const navigation = runGuard(platformAccessGuard);
      await vi.advanceTimersByTimeAsync(10_000);
      expect(router.serializeUrl(await navigation as UrlTree)).toBe('/access-unavailable');
      http.expectNone(platformAuthUrl + '/refresh');
      refresh.flush(session('restored'));
      expect(await background).toBe(true);
    } finally {
      vi.useRealTimers();
    }
  });

  it('sends a rejected renewal to login once without interceptor navigation', async () => {
    await signIn();
    const pending = runGuard(platformPermissionGuard('platform.profile.read'));
    await tick();
    http.expectOne(me).flush(null, { status: 401, statusText: 'Unauthorized' });
    await tick();
    http.expectOne(platformAuthUrl + '/refresh').flush(null, { status: 401, statusText: 'Unauthorized' });
    expect(router.serializeUrl(await pending as UrlTree)).toBe('/login');
    expect(router.navigate).not.toHaveBeenCalled();
    expect(auth.user()).toBeNull();
  });

  it('renews an expired access token before requesting a protected resource', async () => {
    await signIn();
    vi.spyOn(Date, 'now').mockReturnValue(Date.now() + 301_000);
    const pending = firstValueFrom(client.get(me));
    await tick();
    http.expectNone(me);
    http.expectOne(platformAuthUrl + '/refresh').flush(session('fresh'));
    await tick();
    const profile = http.expectOne(me);
    expect(profile.request.headers.get('Authorization')).toBe('Bearer fresh');
    profile.flush(user);
    expect(await pending).toEqual(user);
  });

  it('attaches tokens only to relative platform URLs', async () => {
    await signIn();
    const requests = ['/api/v1/auth/login', 'https://other.example.test/api/v1/platform/auth/me'];
    for (const url of requests) {
      const pending = firstValueFrom(client.get(url));
      const request = http.expectOne(url);
      expect(request.request.headers.has('Authorization')).toBe(false);
      request.flush({});
      await pending;
    }
  });

  it('renews only once on concurrent 401 responses and retries with the new token', async () => {
    await signIn();
    const requests = [firstValueFrom(client.get(me)), firstValueFrom(client.get(me))];
    await tick();
    const original = http.match(me);
    expect(original).toHaveLength(2);
    original.forEach(request => request.flush(null, { status: 401, statusText: 'Unauthorized' }));
    await tick();
    http.expectOne(platformAuthUrl + '/refresh').flush(session('rotated'));
    await tick();
    const retries = http.match(me);
    expect(retries).toHaveLength(2);
    retries.forEach(request => {
      expect(request.request.headers.get('Authorization')).toBe('Bearer rotated');
      request.flush(user);
    });
    expect(await Promise.all(requests)).toEqual([user, user]);
  });

  it('serializes refresh requests from two tabs sharing the cookie', async () => {
    const parent = TestBed.inject(EnvironmentInjector);
    const secondTab = createEnvironmentInjector([PlatformAuthentication], parent);
    try {
      const first = auth.ensureSession();
      const second = secondTab.get(PlatformAuthentication).ensureSession();
      await tick();
      const firstRequest = http.expectOne(platformAuthUrl + '/refresh');
      http.expectNone(platformAuthUrl + '/refresh');
      firstRequest.flush(session('tab-one'));
      expect(await first).toBe(true);
      await tick();
      http.expectOne(platformAuthUrl + '/refresh').flush(session('tab-two'));
      expect(await second).toBe(true);
      expect(auth.accessToken()).toBe('tab-one');
      expect(secondTab.get(PlatformAuthentication).accessToken()).toBe('tab-two');
    } finally {
      secondTab.destroy();
    }
  });

  it('requires a new login when safe cross-tab renewal is unavailable', async () => {
    vi.stubGlobal('navigator', {});
    expect(await auth.ensureSession()).toBe(false);
    http.expectNone(platformAuthUrl + '/refresh');
  });

  it('handles a 403 without refreshing and clears the session on logout', async () => {
    await signIn();
    const denied = firstValueFrom(client.get('/api/v1/platform/dashboard')).catch(error => error);
    await tick();
    http.expectOne('/api/v1/platform/dashboard').flush(null, { status: 403, statusText: 'Forbidden' });
    expect((await denied).status).toBe(403);
    http.expectNone(platformAuthUrl + '/refresh');
    expect(router.navigate).toHaveBeenCalledWith(['/403']);

    const logout = auth.logout();
    await tick();
    const request = http.expectOne(platformAuthUrl + '/logout');
    expect(request.request.headers.get('Authorization')).toBe('Bearer first');
    request.flush(null, { status: 204, statusText: 'No Content' });
    await logout;
    expect(auth.user()).toBeNull();
    expect(await auth.ensureSession()).toBe(false);
  });

  it('clears state and sends the user to login when renewal is rejected', async () => {
    await signIn();
    const pending = firstValueFrom(client.get(me)).catch(error => error);
    await tick();
    http.expectOne(me).flush(null, { status: 401, statusText: 'Unauthorized' });
    await tick();
    http.expectOne(platformAuthUrl + '/refresh').flush(null, { status: 401, statusText: 'Unauthorized' });
    expect((await pending).status).toBe(401);
    expect(auth.user()).toBeNull();
    expect(router.navigate).toHaveBeenCalledWith(['/login']);
  });
});
