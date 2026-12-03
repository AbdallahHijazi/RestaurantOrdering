import { HttpClient, HttpContext, HttpErrorResponse } from '@angular/common/http';
import { inject } from '@angular/core';
import { CanMatchFn, Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { PlatformAuthentication } from '../auth/platform-access';
import { classifyAccessFailure, platformAccessCheck, platformAccessTimeout } from '../http/platform-access-check';
import { PlatformAccessRecovery } from './platform-access-recovery';

export const platformAccessGuard: CanMatchFn = async () => {
  const auth = inject(PlatformAuthentication);
  const { requireSession } = accessRedirects();
  return requireSession(await auth.verifySession());
};

export function platformPermissionGuard(permission: string, endpoint?: string): CanMatchFn {
  return async () => {
    const auth = inject(PlatformAuthentication);
    const http = inject(HttpClient);
    const { router, unavailable, requireSession } = accessRedirects();
    const session = requireSession(await auth.verifySession());
    if (session !== true) return session;

    try {
      const user = await auth.loadCurrentUser(true);
      if (!user.permissions.includes(permission)) return router.createUrlTree(['/403']);
      if (endpoint) {
        await firstValueFrom(http.get(endpoint, {
          context: new HttpContext().set(platformAccessCheck, true), timeout: platformAccessTimeout,
        }));
      }
      return true;
    } catch (error: unknown) {
      if (error instanceof HttpErrorResponse) {
        if (error.status === 401) return router.createUrlTree(['/login']);
        if (error.status === 403) return router.createUrlTree(['/403']);
      }
      return unavailable(error);
    }
  };
}

function accessRedirects() {
  const router = inject(Router);
  const recovery = inject(PlatformAccessRecovery);
  const navigation = router.currentNavigation();
  const unavailable = (error: unknown) => {
    if (navigation && router.currentNavigation()?.id === navigation.id) {
      recovery.report(classifyAccessFailure(error), navigation.initialUrl);
    }
    return router.createUrlTree(['/access-unavailable']);
  };
  const requireSession = (result: Awaited<ReturnType<PlatformAuthentication['verifySession']>>) => {
    if (result.authenticated) return true as const;
    if (!result.error || (result.error instanceof HttpErrorResponse && [401, 403].includes(result.error.status))) {
      return router.createUrlTree(['/login']);
    }
    return unavailable(result.error);
  };
  return { router, unavailable, requireSession };
}
