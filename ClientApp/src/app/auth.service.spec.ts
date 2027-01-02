import { TestBed } from '@angular/core/testing';
import { of, Subject, throwError } from 'rxjs';
import { vi, type Mock } from 'vitest';
import {
  AuthResponse,
  BusinessServiceClient,
  LoginRequest,
  RegisterRequest,
  SwaggerException,
  UserModel,
} from './api/business-service-client';
import { AuthService } from './auth.service';

describe('AuthService', () => {
  const serverError = (status: number, message?: string) =>
    new SwaggerException(
      'An unexpected server error occurred.',
      status,
      message === undefined ? '' : JSON.stringify(message),
      {},
      null,
    );

  let service: AuthService;
  let register: Mock<BusinessServiceClient['register']>;
  let login: Mock<BusinessServiceClient['login']>;
  let meGET: Mock<BusinessServiceClient['meGET']>;
  let meDELETE: Mock<BusinessServiceClient['meDELETE']>;

  const accessTokenStorageKey = 'accessToken';
  const email = 'user@example.com';
  const displayName = 'Test User';
  const user = new UserModel({ id: 'user-id', email, displayName });

  beforeEach(() => {
    register = vi.fn<BusinessServiceClient['register']>();
    login = vi.fn<BusinessServiceClient['login']>();
    meGET = vi.fn<BusinessServiceClient['meGET']>();
    meDELETE = vi.fn<BusinessServiceClient['meDELETE']>();

    localStorage.clear();

    TestBed.configureTestingModule({
      providers: [
        AuthService,
        { provide: BusinessServiceClient, useValue: { register, login, meGET, meDELETE } },
      ],
    });

    service = TestBed.inject(AuthService);
  });

  afterEach(() => {
    localStorage.clear();
  });

  it('restores the session from a stored access token', () => {
    localStorage.setItem(accessTokenStorageKey, 'stored-token');
    meGET.mockReturnValue(of(user));

    service.restoreSession();

    expect(service.currentUser()).toEqual(user);
    expect(service.isAuthenticated()).toBe(true);
  });

  it('does not call the API when no access token is stored', () => {
    service.restoreSession();

    expect(meGET).not.toHaveBeenCalled();
    expect(service.isAuthenticated()).toBe(false);
  });

  it('ends the session when the server rejects the stored access token', () => {
    localStorage.setItem(accessTokenStorageKey, 'stored-token');
    meGET.mockReturnValue(throwError(() => serverError(401)));

    service.restoreSession();

    expect(localStorage.getItem(accessTokenStorageKey)).toBeNull();
    expect(service.isAuthenticated()).toBe(false);
    expect(service.sessionNotice()).toBe('expired');
  });

  it.each([0, 500, 502, 504])(
    'keeps the stored access token when restoring the session fails with %i',
    (status) => {
      localStorage.setItem(accessTokenStorageKey, 'stored-token');
      meGET.mockReturnValue(throwError(() => serverError(status)));

      service.restoreSession();

      // The failure says nothing about the token, so the login must survive a server outage.
      expect(localStorage.getItem(accessTokenStorageKey)).toBe('stored-token');
      expect(service.isAuthenticated()).toBe(false);
      expect(service.sessionNotice()).toBe('unavailable');
    },
  );

  it('restores the session on a later attempt after the server was unreachable', () => {
    localStorage.setItem(accessTokenStorageKey, 'stored-token');
    meGET.mockReturnValueOnce(throwError(() => serverError(0))).mockReturnValue(of(user));

    service.restoreSession();
    service.restoreSession();

    expect(service.currentUser()).toEqual(user);
    expect(service.sessionNotice()).toBeUndefined();
    expect(service.isRestoringSession()).toBe(false);
  });

  it('does not start a second attempt while the session is being restored', () => {
    localStorage.setItem(accessTokenStorageKey, 'stored-token');
    const pending = new Subject<UserModel>();
    meGET.mockReturnValue(pending);

    service.restoreSession();
    service.restoreSession();

    expect(meGET).toHaveBeenCalledTimes(1);
    expect(service.isRestoringSession()).toBe(true);
  });

  it('ends the session when the access token has expired', () => {
    localStorage.setItem(accessTokenStorageKey, 'stored-token');
    meGET.mockReturnValue(of(user));
    service.restoreSession();

    service.expireSession();

    expect(localStorage.getItem(accessTokenStorageKey)).toBeNull();
    expect(service.isAuthenticated()).toBe(false);
    expect(service.sessionNotice()).toBe('expired');
  });

  it('removes the session notice on the next login', () => {
    service.expireSession();
    login.mockReturnValue(of(new AuthResponse({ accessToken: 'new-token', user })));

    service.login(new LoginRequest({ email, password: 'secret123' }), () => {});

    expect(service.sessionNotice()).toBeUndefined();
    expect(service.isAuthenticated()).toBe(true);
  });

  it('stores the access token and current user on successful login', () => {
    const response = new AuthResponse({ accessToken: 'new-token', user });
    login.mockReturnValue(of(response));
    const onSuccess = vi.fn();

    service.login(new LoginRequest({ email, password: 'secret123' }), onSuccess);

    expect(localStorage.getItem(accessTokenStorageKey)).toBe('new-token');
    expect(service.currentUser()).toEqual(user);
    expect(onSuccess).toHaveBeenCalledTimes(1);
  });

  it('sets an error message and does not call onSuccess when login fails', () => {
    login.mockReturnValue(throwError(() => serverError(400, 'Invalid email or password.')));
    const onSuccess = vi.fn();

    service.login(new LoginRequest({ email, password: 'wrong' }), onSuccess);

    expect(service.errorMessage()).toBe('Invalid email or password.');
    expect(service.isAuthenticated()).toBe(false);
    expect(onSuccess).not.toHaveBeenCalled();
  });

  it('stores the access token and current user on successful registration', () => {
    const response = new AuthResponse({ accessToken: 'new-token', user });
    register.mockReturnValue(of(response));
    const onSuccess = vi.fn();

    service.register(
      new RegisterRequest({
        email,
        displayName,
        password: 'secret123',
      }),
      onSuccess,
    );

    expect(localStorage.getItem(accessTokenStorageKey)).toBe('new-token');
    expect(service.currentUser()).toEqual(user);
    expect(onSuccess).toHaveBeenCalledTimes(1);
  });

  it('reports an incomplete auth response instead of applying it', () => {
    register.mockReturnValue(of(new AuthResponse({ accessToken: undefined, user: undefined })));
    const onSuccess = vi.fn();

    service.register(
      new RegisterRequest({
        email,
        displayName,
        password: 'secret123',
      }),
      onSuccess,
    );

    expect(service.errorMessage()).toBe('Auth response is incomplete.');
    expect(service.isAuthenticated()).toBe(false);
    expect(onSuccess).toHaveBeenCalledTimes(1);
  });

  it('clears the access token and current user on logout', () => {
    localStorage.setItem(accessTokenStorageKey, 'stored-token');
    meGET.mockReturnValue(of(user));
    service.restoreSession();

    service.logout();

    expect(localStorage.getItem(accessTokenStorageKey)).toBeNull();
    expect(service.isAuthenticated()).toBe(false);
  });

  it('clears the current user on successful account deletion', () => {
    localStorage.setItem(accessTokenStorageKey, 'stored-token');
    meGET.mockReturnValue(of(user));
    service.restoreSession();
    meDELETE.mockReturnValue(of(undefined));
    const onSuccess = vi.fn();

    service.deleteAccount(onSuccess);

    expect(localStorage.getItem(accessTokenStorageKey)).toBeNull();
    expect(service.isAuthenticated()).toBe(false);
    expect(onSuccess).toHaveBeenCalledTimes(1);
  });

  it('keeps the current user and reports the server message when account deletion fails', () => {
    localStorage.setItem(accessTokenStorageKey, 'stored-token');
    meGET.mockReturnValue(of(user));
    service.restoreSession();
    meDELETE.mockReturnValue(throwError(() => serverError(500, 'Internal server error.')));
    const onSuccess = vi.fn();

    service.deleteAccount(onSuccess);

    expect(service.isAuthenticated()).toBe(true);
    expect(service.errorMessage()).toBe('Internal server error.');
    expect(onSuccess).not.toHaveBeenCalled();
  });

  it('reports the server message when registration fails', () => {
    register.mockReturnValue(
      throwError(() => serverError(400, 'A user with this email already exists.')),
    );
    const onSuccess = vi.fn();

    service.register(
      new RegisterRequest({
        email,
        displayName,
        password: 'secret123',
      }),
      onSuccess,
    );

    expect(service.errorMessage()).toBe('A user with this email already exists.');
    expect(onSuccess).not.toHaveBeenCalled();
  });

  it('reports a registration failure when the server sends no message', () => {
    register.mockReturnValue(throwError(() => serverError(500)));

    service.register(
      new RegisterRequest({
        email,
        displayName,
        password: 'secret123',
      }),
      () => {},
    );

    expect(service.errorMessage()).toBe('Registration failed.');
  });

  it('reports an unreachable server', () => {
    register.mockReturnValue(throwError(() => serverError(0)));

    service.register(
      new RegisterRequest({
        email,
        displayName,
        password: 'secret123',
      }),
      () => {},
    );

    expect(service.errorMessage()).toBe('The server could not be reached.');
  });

  it('reports a rejected request when a client error has no plain message', () => {
    register.mockReturnValue(
      throwError(
        () =>
          new SwaggerException(
            'An unexpected server error occurred.',
            400,
            JSON.stringify({ title: 'One or more validation errors occurred.', errors: {} }),
            {},
            null,
          ),
      ),
    );

    service.register(
      new RegisterRequest({
        email,
        displayName,
        password: 'secret123',
      }),
      () => {},
    );

    expect(service.errorMessage()).toBe('The request was rejected.');
  });

  it('asks the user to wait when the server limits the login attempts', () => {
    login.mockReturnValue(throwError(() => serverError(429)));
    const onSuccess = vi.fn();

    service.login(new LoginRequest({ email, password: 'secret123' }), onSuccess);

    expect(service.errorMessage()).toBe('Too many attempts. Please wait a minute and try again.');
    expect(onSuccess).not.toHaveBeenCalled();
  });

  it('reports a login failure for non-HTTP failures', () => {
    login.mockReturnValue(throwError(() => new Error('boom')));

    service.login(new LoginRequest({ email, password: 'secret123' }), () => {});

    expect(service.errorMessage()).toBe('Login failed.');
  });

  it('clears a previously set error message', () => {
    login.mockReturnValue(throwError(() => serverError(401)));
    service.login(new LoginRequest({ email, password: 'wrong' }), () => {});
    expect(service.errorMessage()).toBeDefined();

    service.clearError();

    expect(service.errorMessage()).toBeUndefined();
  });
});
