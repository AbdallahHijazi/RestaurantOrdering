import { HttpClient } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { inject } from '@angular/core';
import { CanMatchFn, Router } from '@angular/router';
import { PlatformAuthentication } from '../auth/platform-access';

export const platformAccessGuard: CanMatchFn = async () => {
  const auth = inject(PlatformAuthentication);
  const router = inject(Router);
  return await auth.ensureSession() || router.createUrlTree(['/login']);
};

export function platformPermissionGuard(permission: string, endpoint?: string): CanMatchFn {
  return async () => {
    const auth = inject(PlatformAuthentication);
    const router = inject(Router);
    const http = inject(HttpClient);
    if (!await auth.ensureSession()) return router.createUrlTree(['/login']);
    try {
      const user = await auth.loadCurrentUser();
      if (!user.permissions.includes(permission)) return router.createUrlTree(['/403']);
      if (endpoint) await firstValueFrom(http.get(endpoint));
      return true;
    } catch {
      return router.createUrlTree([auth.user() ? '/403' : '/login']);
    }
  };
}
