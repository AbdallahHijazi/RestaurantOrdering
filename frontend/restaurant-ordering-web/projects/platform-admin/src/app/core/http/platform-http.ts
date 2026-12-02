import { HttpErrorResponse, HttpInterceptorFn, provideHttpClient, withInterceptors } from '@angular/common/http';
import { inject } from '@angular/core';
import { Router } from '@angular/router';
import { catchError, from, switchMap, throwError } from 'rxjs';
import { PlatformAuthentication, platformAuthUrl } from '../auth/platform-access';

export const platformInterceptor: HttpInterceptorFn = (request, next) => {
  const relativePath = request.url.split('?')[0];
  if (!relativePath.startsWith('/api/v1/platform/') ||
      [platformAuthUrl + '/login', platformAuthUrl + '/refresh', platformAuthUrl + '/logout'].includes(relativePath)) {
    return next(request);
  }

  const auth = inject(PlatformAuthentication);
  const router = inject(Router);
  const send = (token: string | null) => next(token
    ? request.clone({ setHeaders: { Authorization: 'Bearer ' + token } })
    : request);

  const handle = (error: HttpErrorResponse) => {
    auth.reject(error);
    if (error.status === 401) void router.navigate(['/login']);
    if (error.status === 403) void router.navigate(['/403']);
    return throwError(() => error);
  };

  return from(auth.ensureSession()).pipe(switchMap(() => {
    const token = auth.accessToken();
    return send(token).pipe(catchError((error: HttpErrorResponse) => {
      if (error.status !== 401 || !token) return handle(error);
      return from(auth.renew(token)).pipe(switchMap(renewed =>
        renewed ? send(auth.accessToken()).pipe(catchError(handle)) : handle(error)));
    }));
  }));
};

export function providePlatformHttp() {
  return provideHttpClient(withInterceptors([platformInterceptor]));
}
