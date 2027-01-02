import { HttpErrorResponse, HttpRequest, HttpResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { vi, type Mock } from 'vitest';
import { AuthService } from './auth.service';
import { authTokenInterceptor } from './auth-token.interceptor';

describe('authTokenInterceptor', () => {
  const validationsUrl = '/api/BusinessService/Validations/GetValidationsForUser';
  let accessToken: string | null;
  let expireSession: Mock<AuthService['expireSession']>;

  const intercept = (request: HttpRequest<unknown>, next: Mock) =>
    TestBed.runInInjectionContext(() => authTokenInterceptor(request, next));

  const failWith = (status: number) =>
    vi.fn().mockReturnValue(throwError(() => new HttpErrorResponse({ status })));

  beforeEach(() => {
    accessToken = 'stored-token';
    expireSession = vi.fn<AuthService['expireSession']>();

    TestBed.configureTestingModule({
      providers: [
        {
          provide: AuthService,
          useValue: { getAccessToken: () => accessToken, expireSession },
        },
      ],
    });
  });

  it('adds the Authorization header when an access token is stored', () => {
    const next = vi.fn().mockReturnValue(of(new HttpResponse({ status: 200 })));

    intercept(new HttpRequest('GET', validationsUrl), next).subscribe();

    expect(next).toHaveBeenCalledTimes(1);
    const forwardedRequest = next.mock.calls[0][0] as HttpRequest<unknown>;
    expect(forwardedRequest.headers.get('Authorization')).toBe('Bearer stored-token');
    expect(expireSession).not.toHaveBeenCalled();
  });

  it('forwards the request unchanged when no access token is stored', () => {
    accessToken = null;
    const request = new HttpRequest('GET', validationsUrl);
    const next = vi.fn().mockReturnValue(of(new HttpResponse({ status: 200 })));

    intercept(request, next).subscribe();

    expect(next).toHaveBeenCalledTimes(1);
    const forwardedRequest = next.mock.calls[0][0] as HttpRequest<unknown>;
    expect(forwardedRequest).toBe(request);
    expect(forwardedRequest.headers.has('Authorization')).toBe(false);
  });

  it('ends the session when the server rejects the token', () => {
    const onError = vi.fn();

    intercept(new HttpRequest('GET', validationsUrl), failWith(401)).subscribe({ error: onError });

    expect(expireSession).toHaveBeenCalledTimes(1);
    // The caller still learns that its request failed.
    expect(onError).toHaveBeenCalledTimes(1);
  });

  it.each([0, 403, 500, 502, 504])('keeps the session when a request fails with %i', (status) => {
    intercept(new HttpRequest('GET', validationsUrl), failWith(status)).subscribe({
      error: () => {},
    });

    expect(expireSession).not.toHaveBeenCalled();
  });

  it.each(['/api/Auth/login', '/api/Auth/register'])(
    'sends no token to %s and keeps the session when the credentials are rejected',
    (url) => {
      const request = new HttpRequest('POST', url, {});
      const next = failWith(401);

      intercept(request, next).subscribe({ error: () => {} });

      expect(next.mock.calls[0][0]).toBe(request);
      expect(expireSession).not.toHaveBeenCalled();
    },
  );

  it('keeps a token that replaced the rejected one in the meantime', () => {
    const next = vi.fn().mockImplementation(() => {
      // The user logged in again while the request with the old token was on its way.
      accessToken = 'new-token';
      return throwError(() => new HttpErrorResponse({ status: 401 }));
    });

    intercept(new HttpRequest('GET', validationsUrl), next).subscribe({ error: () => {} });

    expect(expireSession).not.toHaveBeenCalled();
  });
});
