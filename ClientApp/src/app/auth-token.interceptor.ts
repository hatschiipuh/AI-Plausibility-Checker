import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { tap } from 'rxjs';
import { AuthService } from './auth.service';

// Login and registration answer 401 for wrong credentials. They need no token, and their 401
// says nothing about a stored one.
const credentialPaths = ['/api/Auth/login', '/api/Auth/register'];

export const authTokenInterceptor: HttpInterceptorFn = (request, next) => {
  const authService = inject(AuthService);
  const accessToken = authService.getAccessToken();

  if (!accessToken || credentialPaths.some((path) => request.url.endsWith(path))) {
    return next(request);
  }

  return next(
    request.clone({
      setHeaders: {
        Authorization: `Bearer ${accessToken}`,
      },
    }),
  ).pipe(
    tap({
      error: (error: unknown) => {
        // The server no longer accepts this token: it has expired, or its account was deleted.
        // A token that was replaced in the meantime belongs to a new login and is kept.
        if (
          error instanceof HttpErrorResponse &&
          error.status === 401 &&
          authService.getAccessToken() === accessToken
        ) {
          authService.expireSession();
        }
      },
    }),
  );
};
