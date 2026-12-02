import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { DestroyRef, inject, Injectable, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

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

@Injectable({ providedIn: 'root' })
export class PlatformAuthentication {
  private readonly http = inject(HttpClient);
  private readonly currentUser = signal<PlatformUser | null>(null);
  private session: PlatformSession | null = null;
  private renewal: Promise<boolean> | null = null;
  private signedOut = false;
  private expiryTimer?: ReturnType<typeof setTimeout>;
  private localLock = Promise.resolve();
  readonly user = this.currentUser.asReadonly();

  constructor() {
    inject(DestroyRef).onDestroy(() => clearTimeout(this.expiryTimer));
  }

  async login(email: string, password: string): Promise<void> {
    await this.withSessionLock(async () => {
      const session = await firstValueFrom(
        this.http.post<PlatformSession>(platformAuthUrl + '/login', { email, password }, { headers: platformHeaders }),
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

  renew(rejectedToken?: string | null): Promise<boolean> {
    const current = this.accessToken();
    if (rejectedToken && current && rejectedToken !== current) return Promise.resolve(true);
    if (this.signedOut) return Promise.resolve(false);
    // Without an origin-wide lock, a second tab cannot safely rotate the shared cookie.
    if (!navigator.locks) {
      this.clear();
      return Promise.resolve(false);
    }

    this.renewal ??= this.withSessionLock(async () => {
      if (this.signedOut) return false;
      try {
        this.accept(await firstValueFrom(
          this.http.post<PlatformSession>(platformAuthUrl + '/refresh', null, { headers: platformHeaders }),
        ));
        return true;
      } catch {
        this.clear();
        return false;
      }
    }).finally(() => { this.renewal = null; });
    return this.renewal;
  }

  async loadCurrentUser(): Promise<PlatformUser> {
    const user = await firstValueFrom(this.http.get<PlatformUser>(platformAuthUrl + '/me'));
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
