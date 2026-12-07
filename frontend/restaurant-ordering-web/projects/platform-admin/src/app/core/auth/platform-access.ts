import { HttpClient, HttpContext, HttpErrorResponse } from '@angular/common/http';
import { DestroyRef, inject, Injectable, signal } from '@angular/core';
import { firstValueFrom, from, timeout } from 'rxjs';
import { platformAccessCheck, platformAccessTimeout } from '../http/platform-access-check';

export const platformAuthUrl = '/api/v1/platform/auth';
const platformHeaders = { 'X-Platform-Request': '1' };

export interface PlatformUser {
  id: string;
  email: string;
  roles: string[];
  permissions: string[];
}

interface PlatformSession {
  accessToken: string;
  expiresAtUtc: string;
  user: PlatformUser;
}

type SessionCheck = { authenticated: true } | { authenticated: false; error?: unknown };

@Injectable({ providedIn: 'root' })
export class PlatformAuthentication {
  private readonly http = inject(HttpClient);
  private readonly currentUser = signal<PlatformUser | null>(null);
  private session: PlatformSession | null = null;
  private renewal: Promise<SessionCheck> | null = null;
  private signedOut = false;
  private expiryTimer?: ReturnType<typeof setTimeout>;
  private localLock = Promise.resolve();
  readonly user = this.currentUser.asReadonly();

  constructor() {
    inject(DestroyRef).onDestroy(() => clearTimeout(this.expiryTimer));
  }

  async login(email: string, password: string, code?: string): Promise<void> {
    await this.withSessionLock(async () => {
      const session = await firstValueFrom(
        this.http.post<PlatformSession>(platformAuthUrl + '/login', { email, password, ...(code ? { code } : {}) }, { headers: platformHeaders }),
      );
      this.signedOut = false;
      this.accept(session);
    });
  }

  async logout(): Promise<void> {
    await this.withSessionLock(async () => {
      const headers = this.session
        ? { ...platformHeaders, Authorization: 'Bearer ' + this.session.accessToken }
        : platformHeaders;
      await firstValueFrom(this.http.post<void>(platformAuthUrl + '/logout', null, { headers }));
      this.signedOut = true;
      this.clear();
    });
  }

  accessToken(): string | null {
    return this.session && Date.parse(this.session.expiresAtUtc) > Date.now()
      ? this.session.accessToken
      : null;
  }

  ensureSession(): Promise<boolean> {
    return this.accessToken() ? Promise.resolve(true) : this.renew();
  }

  async renew(rejectedToken?: string | null): Promise<boolean> {
    return (await this.checkRenewal(rejectedToken)).authenticated;
  }

  async verifySession(rejectedToken?: string | null): Promise<SessionCheck> {
    if (!rejectedToken && this.accessToken()) return { authenticated: true };
    try {
      // Bound the guard's wait even when a background renewal already holds the shared lock.
      return await firstValueFrom(from(this.checkRenewal(rejectedToken, platformAccessTimeout)).pipe(
        timeout(platformAccessTimeout),
      ));
    } catch (error: unknown) {
      return { authenticated: false, error };
    }
  }

  private checkRenewal(rejectedToken?: string | null, timeout?: number): Promise<SessionCheck> {
    const current = this.accessToken();
    if (rejectedToken && current && rejectedToken !== current) return Promise.resolve({ authenticated: true });
    if (this.signedOut) return Promise.resolve({ authenticated: false });
    // Without an origin-wide lock, a second tab cannot safely rotate the shared cookie.
    if (!navigator.locks) {
      this.clear();
      return Promise.resolve({ authenticated: false });
    }

    this.renewal ??= this.withSessionLock<SessionCheck>(async () => {
      if (this.signedOut) return { authenticated: false };
      try {
        this.accept(await firstValueFrom(
          this.http.post<PlatformSession>(platformAuthUrl + '/refresh', null, { headers: platformHeaders, timeout }),
        ));
        return { authenticated: true };
      } catch (error: unknown) {
        this.clear();
        return { authenticated: false, error };
      }
    }).finally(() => { this.renewal = null; });
    return this.renewal;
  }

  async loadCurrentUser(checkAccess = false): Promise<PlatformUser> {
    const options = checkAccess ? {
      context: new HttpContext().set(platformAccessCheck, true), timeout: platformAccessTimeout,
    } : undefined;
    const user = await firstValueFrom(this.http.get<PlatformUser>(platformAuthUrl + '/me', options));
    if (!this.signedOut && this.session) this.currentUser.set(user);
    return user;
  }

  reject(error: HttpErrorResponse): void {
    if (error.status === 401) this.clear();
  }

  private accept(session: PlatformSession): void {
    this.session = session;
    this.currentUser.set(session.user);
    clearTimeout(this.expiryTimer);
    this.expiryTimer = setTimeout(() => void this.renew(session.accessToken),
      Math.max(0, Date.parse(session.expiresAtUtc) - Date.now()));
  }

  private clear(): void {
    clearTimeout(this.expiryTimer);
    this.session = null;
    this.currentUser.set(null);
  }

  private async withSessionLock<T>(callback: () => Promise<T>): Promise<T> {
    if (navigator.locks) return await navigator.locks.request('restaurant-ordering-platform-session', callback);
    const pending = this.localLock.then(callback);
    this.localLock = pending.then(() => undefined, () => undefined);
    return pending;
  }
}
