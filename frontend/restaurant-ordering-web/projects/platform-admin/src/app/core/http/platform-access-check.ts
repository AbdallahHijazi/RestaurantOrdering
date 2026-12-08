import { HttpContextToken, HttpErrorResponse } from '@angular/common/http';
import { TimeoutError } from 'rxjs';

export const platformAccessCheck = new HttpContextToken(() => false);
export const platformAccessTimeout = 10_000;

export type AccessFailure = 'network' | 'timeout' | 'server';

export function classifyAccessFailure(error: unknown): AccessFailure {
  if (error instanceof TimeoutError) return 'timeout';
  if (error instanceof HttpErrorResponse) {
    if (error.status === 408 || error.status === 504 ||
        (error.status === 0 && error.error?.name === 'TimeoutError')) return 'timeout';
    if (error.status === 0) return 'network';
  }
  return 'server';
}
