import { inject } from '@angular/core';
import { CanMatchFn, Router } from '@angular/router';
import { isPlatformAccessAvailable } from '../auth/platform-access';

export const platformAccessGuard: CanMatchFn = () =>
  isPlatformAccessAvailable() || inject(Router).createUrlTree(['/403']);
