import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, throwError } from 'rxjs';
import { environment } from '../../environments/environment';
import { ApiError } from './api-error';
import { ProblemDetails } from './api-types';
import { Session } from './session';

/** Adds the bearer token to API calls only (never to third-party URLs). */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const token = inject(Session).token();
  if (!token || !req.url.startsWith(environment.apiBase)) return next(req);
  return next(req.clone({ setHeaders: { Authorization: `Bearer ${token}` } }));
};

/** Turns any HTTP failure into ApiError (ProblemDetails); a 401 ends the session. */
export const errorInterceptor: HttpInterceptorFn = (req, next) => {
  const session = inject(Session);
  return next(req).pipe(catchError((e: unknown) => {
    if (!(e instanceof HttpErrorResponse)) return throwError(() => e);
    const body = e.error as Partial<ProblemDetails> | null;
    const problem: ProblemDetails = body && typeof body === 'object' && typeof body.title === 'string'
      ? { ...body, title: body.title, status: body.status ?? e.status }
      : { title: e.status === 0 ? 'The server could not be reached.' : e.statusText || 'Request failed', status: e.status };
    if (e.status === 401 && !req.url.endsWith('/auth/login')) session.expire();
    return throwError(() => new ApiError(e.status, problem));
  }));
};
