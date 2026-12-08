import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { platformAiRoles } from './application-roles';
import { AuthService } from './auth.service';

export const platformAiGuard: CanActivateFn = () => {
  const auth = inject(AuthService);
  const router = inject(Router);
  return platformAiRoles.some((role) => auth.tokenRoles().includes(role))
    ? true
    : router.parseUrl(auth.getDefaultRouteForCurrentUser());
};
