import { Injectable, computed, inject, signal } from '@angular/core';
import { finalize } from 'rxjs';
import {
  AuthResponse,
  BusinessServiceClient,
  LoginRequest,
  RegisterRequest,
  SwaggerException,
  UserModel,
} from './api/business-service-client';

const accessTokenStorageKey = 'accessToken';

/**
 * Why nobody is signed in although a login is stored or was stored until now:
 * the server rejected the token, or the server could not be asked.
 */
export type SessionNotice = 'expired' | 'unavailable';

/**
 * Centralizes authentication state (current user, access token persistence)
 * and the register/login/logout/delete-account flows.
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly client = inject(BusinessServiceClient);

  private readonly currentUserSignal = signal<UserModel | undefined>(undefined);
  private readonly errorMessageSignal = signal<string | undefined>(undefined);
  private readonly isLoadingSignal = signal(false);
  private readonly sessionNoticeSignal = signal<SessionNotice | undefined>(undefined);
  private readonly isRestoringSessionSignal = signal(false);

  readonly currentUser = this.currentUserSignal.asReadonly();
  readonly isAuthenticated = computed(() => !!this.currentUserSignal());
  readonly errorMessage = this.errorMessageSignal.asReadonly();
  readonly isLoading = this.isLoadingSignal.asReadonly();
  readonly sessionNotice = this.sessionNoticeSignal.asReadonly();
  readonly isRestoringSession = this.isRestoringSessionSignal.asReadonly();

  getAccessToken(): string | null {
    return localStorage.getItem(accessTokenStorageKey);
  }

  restoreSession(): void {
    if (!this.getAccessToken() || this.isRestoringSessionSignal()) {
      return;
    }

    this.isRestoringSessionSignal.set(true);
    this.client
      .meGET()
      .pipe(finalize(() => this.isRestoringSessionSignal.set(false)))
      .subscribe({
        next: (user) => {
          this.currentUserSignal.set(user);
          this.errorMessageSignal.set(undefined);
          this.sessionNoticeSignal.set(undefined);
        },
        error: (error: unknown) => {
          if (error instanceof SwaggerException && error.status === 401) {
            this.expireSession();
            return;
          }

          // Any other failure says nothing about the token, for example when the server is down.
          // The token is kept, so that the session can be restored later.
          this.sessionNoticeSignal.set('unavailable');
        },
      });
  }

  /** Ends the session because the server no longer accepts the access token. */
  expireSession(): void {
    localStorage.removeItem(accessTokenStorageKey);
    this.currentUserSignal.set(undefined);
    this.sessionNoticeSignal.set('expired');
  }

  register(request: RegisterRequest, onSuccess: () => void): void {
    this.errorMessageSignal.set(undefined);
    this.isLoadingSignal.set(true);

    this.client.register(request).subscribe({
      next: (response) => {
        this.applyAuthResponse(response);
        this.isLoadingSignal.set(false);
        onSuccess();
      },
      error: (error: unknown) => {
        this.handleAuthError(error, 'Registration failed.');
        this.isLoadingSignal.set(false);
      },
    });
  }

  login(request: LoginRequest, onSuccess: () => void): void {
    this.errorMessageSignal.set(undefined);
    this.isLoadingSignal.set(true);

    this.client.login(request).subscribe({
      next: (response) => {
        this.applyAuthResponse(response);
        this.isLoadingSignal.set(false);
        onSuccess();
      },
      error: (error: unknown) => {
        this.handleAuthError(error, 'Login failed.');
        this.isLoadingSignal.set(false);
      },
    });
  }

  logout(): void {
    localStorage.removeItem(accessTokenStorageKey);
    this.currentUserSignal.set(undefined);
    this.errorMessageSignal.set(undefined);
    this.sessionNoticeSignal.set(undefined);
  }

  deleteAccount(onSuccess: () => void): void {
    this.isLoadingSignal.set(true);

    this.client.meDELETE().subscribe({
      next: () => {
        localStorage.removeItem(accessTokenStorageKey);
        this.currentUserSignal.set(undefined);
        this.errorMessageSignal.set(undefined);
        this.sessionNoticeSignal.set(undefined);
        this.isLoadingSignal.set(false);
        onSuccess();
      },
      error: (error: unknown) => {
        this.handleAuthError(error, 'Account deletion failed.');
        this.isLoadingSignal.set(false);
      },
    });
  }

  clearError(): void {
    this.errorMessageSignal.set(undefined);
  }

  private applyAuthResponse(response: AuthResponse): void {
    if (!response.accessToken || !response.user) {
      this.errorMessageSignal.set('Auth response is incomplete.');
      return;
    }

    localStorage.setItem(accessTokenStorageKey, response.accessToken);
    this.currentUserSignal.set(response.user);
    this.errorMessageSignal.set(undefined);
    this.sessionNoticeSignal.set(undefined);
  }

  private handleAuthError(error: unknown, fallback: string): void {
    this.errorMessageSignal.set(
      this.getServerMessage(error) ?? this.getFallbackMessage(error, fallback),
    );
  }

  private getFallbackMessage(error: unknown, fallback: string): string {
    if (error instanceof SwaggerException && error.status === 0) {
      return 'The server could not be reached.';
    }

    if (error instanceof SwaggerException && error.status === 429) {
      return 'Too many attempts. Please wait a minute and try again.';
    }

    if (error instanceof SwaggerException && error.status >= 400 && error.status < 500) {
      return 'The request was rejected.';
    }

    return fallback;
  }

  // The generated client wraps every non-success response in a SwaggerException.
  // The BusinessService returns its error message as a JSON string in the body. Other bodies,
  // such as ASP.NET validation problem details, are not shown to the user.
  private getServerMessage(error: unknown): string | undefined {
    if (!(error instanceof SwaggerException) || !error.response) {
      return undefined;
    }

    try {
      const message: unknown = JSON.parse(error.response);
      return typeof message === 'string' && message.trim() !== '' ? message : undefined;
    } catch {
      return undefined;
    }
  }
}
