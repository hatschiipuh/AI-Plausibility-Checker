import { computed, signal, WritableSignal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { provideRouter, Router } from '@angular/router';
import { of, Subject, throwError } from 'rxjs';
import { vi, type Mock } from 'vitest';
import { AuthService, SessionNotice } from './auth.service';
import {
  BusinessServiceClient,
  ValidationModel,
  ValidationDetailsModel,
  ValidationStepModel,
  SwaggerException,
  UserModel,
  ValidateStepResponse,
} from './api/business-service-client';
import { App } from './app';

describe('App', () => {
  let fixture: ComponentFixture<App>;
  let app: App;
  let createValidation: Mock<BusinessServiceClient['createValidation']>;
  let validateStep: Mock<BusinessServiceClient['validateStep']>;
  let getValidationDetails: Mock<BusinessServiceClient['getValidationDetails']>;
  let openDialog: Mock;
  let currentUser: WritableSignal<UserModel | undefined>;
  let sessionNotice: WritableSignal<SessionNotice | undefined>;
  let restoreSession: Mock;

  const createdValidation = () =>
    new ValidationModel({ id: 'validation-id', pendingStepId: 'initial-step-id' });

  beforeEach(async () => {
    createValidation = vi.fn<BusinessServiceClient['createValidation']>();
    validateStep = vi.fn<BusinessServiceClient['validateStep']>();
    getValidationDetails = vi.fn<BusinessServiceClient['getValidationDetails']>();
    openDialog = vi.fn();
    currentUser = signal<UserModel | undefined>(
      new UserModel({ id: 'user-id', email: 'user@example.com', displayName: 'Test User' }),
    );
    sessionNotice = signal<SessionNotice | undefined>(undefined);
    restoreSession = vi.fn();

    await TestBed.configureTestingModule({
      imports: [App],
      providers: [
        provideRouter([]),
        {
          provide: BusinessServiceClient,
          useValue: { createValidation, validateStep, getValidationDetails },
        },
        {
          provide: AuthService,
          useValue: {
            currentUser,
            isAuthenticated: computed(() => !!currentUser()),
            sessionNotice,
            isRestoringSession: signal(false),
            restoreSession,
            logout: vi.fn(),
            deleteAccount: vi.fn(),
            clearError: vi.fn(),
          },
        },
        { provide: MatDialog, useValue: { open: openDialog } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(App);
    app = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('should create the app', () => {
    expect(app).toBeTruthy();
  });

  it('should render title', async () => {
    await fixture.whenStable();
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('mat-toolbar')?.textContent).toContain(
      'AI-Assisted Plausibility Checker',
    );
  });

  it('should render account menu button', async () => {
    await fixture.whenStable();
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('app-account-menu')).toBeTruthy();
  });

  it('prevents duplicate create requests and reports failures', () => {
    const response = new Subject<ValidationModel>();
    createValidation.mockReturnValue(response.asObservable());
    app.question = 'Question?';
    app.initialAnswer = 'Initial answer';

    app.onCreateValidation();
    app.onCreateValidation();
    fixture.detectChanges();

    expect(createValidation).toHaveBeenCalledTimes(1);
    const submitButton = fixture.nativeElement.querySelector(
      'mat-card-actions button',
    ) as HTMLButtonElement;
    expect(submitButton.disabled).toBe(true);

    response.error(new Error('Network unavailable'));
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('[role="alert"]')?.textContent).toContain(
      'The validation could not be created',
    );
    expect(submitButton.disabled).toBe(false);
  });

  it('prevents duplicate scoring requests while one is pending', () => {
    const createResponse = new Subject<ValidationModel>();
    const validateResponse = new Subject<ValidateStepResponse>();
    createValidation.mockReturnValue(createResponse.asObservable());
    validateStep.mockReturnValue(validateResponse.asObservable());
    app.question = 'Question?';
    app.initialAnswer = 'Initial answer';

    app.onCreateValidation();
    createResponse.next(createdValidation());
    fixture.detectChanges();

    // A second create request while the triggered scoring step is still pending
    // must not fire another validateStep call.
    app.onCreateValidation();

    expect(validateStep).toHaveBeenCalledTimes(1);
    validateResponse.error(new Error('Scoring unavailable'));
  });

  it('retains a failed validation step and allows retry', () => {
    createValidation.mockReturnValue(of(createdValidation()));
    validateStep
      .mockReturnValueOnce(throwError(() => new Error('Scoring unavailable')))
      .mockReturnValue(of(new ValidateStepResponse({ isCompleted: true, score: 0.8 })));
    getValidationDetails.mockReturnValue(of(new ValidationDetailsModel({ steps: [] })));
    app.question = 'Question?';
    app.initialAnswer = 'Initial answer';

    app.onCreateValidation();
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('[role="alert"]')?.textContent).toContain(
      'Your input is kept',
    );
    const retryButton = fixture.nativeElement.querySelector(
      '.request-error button',
    ) as HTMLButtonElement;
    expect(retryButton.textContent).toContain('Retry scoring');

    retryButton.click();
    fixture.detectChanges();

    expect(validateStep).toHaveBeenCalledTimes(2);
    // The initial step is scored by its ID. Its answer is already stored on the server.
    for (const [validationId, request] of validateStep.mock.calls) {
      expect(validationId).toBe('validation-id');
      expect(request?.stepId).toBe('initial-step-id');
      expect(request?.userAnswer).toBeUndefined();
    }
    expect(fixture.nativeElement.querySelector('[role="alert"]')).toBeNull();
  });

  it('reports a scoring timeout and allows retry', () => {
    createValidation.mockReturnValue(of(createdValidation()));
    validateStep.mockReturnValue(
      throwError(() => new SwaggerException('Gateway Timeout', 504, '', {}, null)),
    );
    app.question = 'Question?';
    app.initialAnswer = 'Initial answer';

    app.onCreateValidation();
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('[role="alert"]')?.textContent).toContain(
      'took too long to respond',
    );
    const retryButton = fixture.nativeElement.querySelector(
      '.request-error button',
    ) as HTMLButtonElement;
    expect(retryButton.textContent).toContain('Retry scoring');
  });

  it('reports a reached request limit and allows retry', () => {
    createValidation.mockReturnValue(of(createdValidation()));
    validateStep.mockReturnValue(
      throwError(() => new SwaggerException('Too Many Requests', 429, '', {}, null)),
    );
    app.question = 'Question?';
    app.initialAnswer = 'Initial answer';

    app.onCreateValidation();
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('[role="alert"]')?.textContent).toContain(
      'You have reached the limit for validations',
    );
    const retryButton = fixture.nativeElement.querySelector(
      '.request-error button',
    ) as HTMLButtonElement;
    expect(retryButton.textContent).toContain('Retry scoring');
  });

  it('reports an incomplete create response without scoring', () => {
    createValidation.mockReturnValue(of(new ValidationModel({ id: 'validation-id' })));
    app.question = 'Question?';
    app.initialAnswer = 'Initial answer';

    app.onCreateValidation();
    fixture.detectChanges();

    expect(validateStep).not.toHaveBeenCalled();
    expect(fixture.nativeElement.querySelector('[role="alert"]')?.textContent).toContain(
      'the server response is incomplete',
    );
  });

  it('answers the stored follow-up step by its ID', () => {
    createValidation.mockReturnValue(of(createdValidation()));
    validateStep
      .mockReturnValueOnce(
        of(
          new ValidateStepResponse({
            isCompleted: false,
            score: 0.4,
            nextInquiry: 'Where exactly?',
            nextStepId: 'follow-up-step-id',
          }),
        ),
      )
      .mockReturnValue(of(new ValidateStepResponse({ isCompleted: true, score: 0.8 })));
    getValidationDetails.mockReturnValue(of(new ValidationDetailsModel({ steps: [] })));
    const dialogClosed = new Subject<{ userAnswer: string } | undefined>();
    openDialog.mockReturnValue({ afterClosed: () => dialogClosed.asObservable() });
    app.question = 'Question?';
    app.initialAnswer = 'Initial answer';

    app.onCreateValidation();
    fixture.detectChanges();

    expect(openDialog).toHaveBeenCalledTimes(1);
    expect(openDialog.mock.calls[0][1].data).toEqual({ inquiry: 'Where exactly?' });

    dialogClosed.next({ userAnswer: 'Berlin' });
    fixture.detectChanges();

    expect(validateStep).toHaveBeenCalledTimes(2);
    const [validationId, request] = validateStep.mock.calls[1];
    expect(validationId).toBe('validation-id');
    expect(request?.stepId).toBe('follow-up-step-id');
    expect(request?.userAnswer).toBe('Berlin');
    expect(fixture.nativeElement.querySelector('.answer-follow-up')).toBeNull();
  });

  it('offers a cancelled follow-up question again', () => {
    createValidation.mockReturnValue(of(createdValidation()));
    validateStep.mockReturnValue(
      of(
        new ValidateStepResponse({
          isCompleted: false,
          score: 0.4,
          nextInquiry: 'Where exactly?',
          nextStepId: 'follow-up-step-id',
        }),
      ),
    );
    getValidationDetails.mockReturnValue(
      of(
        new ValidationDetailsModel({
          isCompleted: false,
          steps: [
            new ValidationStepModel({
              id: 'initial-step-id',
              inquiry: 'Question?',
              userAnswer: 'Initial answer',
              score: 0.4,
            }),
            new ValidationStepModel({ id: 'follow-up-step-id', inquiry: 'Where exactly?' }),
          ],
        }),
      ),
    );
    const dialogClosed = new Subject<{ userAnswer: string } | undefined>();
    openDialog.mockReturnValue({ afterClosed: () => dialogClosed.asObservable() });
    app.question = 'Question?';
    app.initialAnswer = 'Initial answer';

    app.onCreateValidation();
    // The user closes the dialog without an answer.
    dialogClosed.next(undefined);
    fixture.detectChanges();

    expect(validateStep).toHaveBeenCalledTimes(1);
    expect(openDialog).toHaveBeenCalledTimes(1);
    const answerButton = fixture.nativeElement.querySelector(
      '.answer-follow-up',
    ) as HTMLButtonElement;
    expect(answerButton.textContent).toContain('Answer question');

    answerButton.click();

    expect(openDialog).toHaveBeenCalledTimes(2);
    expect(openDialog.mock.lastCall?.[1].data).toEqual({ inquiry: 'Where exactly?' });
  });

  it('offers to reload the history instead of a retry when the step was already scored', () => {
    createValidation.mockReturnValue(of(createdValidation()));
    validateStep.mockReturnValue(
      throwError(
        () => new SwaggerException('Conflict', 409, 'Validation step is already scored.', {}, null),
      ),
    );
    getValidationDetails.mockReturnValue(of(new ValidationDetailsModel({ steps: [] })));
    app.question = 'Question?';
    app.initialAnswer = 'Initial answer';

    app.onCreateValidation();
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('[role="alert"]')?.textContent).toContain(
      'This step was already scored or the validation is completed.',
    );
    const reloadButton = fixture.nativeElement.querySelector(
      '.request-error button',
    ) as HTMLButtonElement;
    expect(reloadButton.textContent).toContain('Reload history');

    reloadButton.click();
    fixture.detectChanges();

    expect(validateStep).toHaveBeenCalledTimes(1);
    expect(getValidationDetails).toHaveBeenCalledTimes(1);
    expect(fixture.nativeElement.querySelector('[role="alert"]')).toBeNull();
  });

  it('allows retrying a failed validation details request', () => {
    createValidation.mockReturnValue(of(createdValidation()));
    validateStep.mockReturnValue(of(new ValidateStepResponse({ isCompleted: true, score: 0.8 })));
    getValidationDetails
      .mockReturnValueOnce(throwError(() => new Error('Details unavailable')))
      .mockReturnValue(of(new ValidationDetailsModel({ steps: [] })));
    app.question = 'Question?';
    app.initialAnswer = 'Initial answer';

    app.onCreateValidation();
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('[role="alert"]')?.textContent).toContain(
      'The history could not be loaded',
    );
    const retryButton = fixture.nativeElement.querySelector(
      '.request-error button',
    ) as HTMLButtonElement;
    expect(retryButton.textContent).toContain('Reload history');

    retryButton.click();
    fixture.detectChanges();

    expect(getValidationDetails).toHaveBeenCalledTimes(2);
    expect(fixture.nativeElement.querySelector('[role="alert"]')).toBeNull();
  });

  it('signs the user out and says why when the server rejects the token', () => {
    const pendingRequest = new Subject<ValidateStepResponse>();
    createValidation.mockReturnValue(of(createdValidation()));
    validateStep.mockReturnValue(pendingRequest);
    app.question = 'Question?';
    app.initialAnswer = 'Initial answer';
    app.onCreateValidation();

    // The interceptor ends the session first. The generated client reports the failed request
    // to the component later, after it has read the response body.
    currentUser.set(undefined);
    sessionNotice.set('expired');
    fixture.detectChanges();
    pendingRequest.error(new SwaggerException('Unauthorized', 401, '', {}, null));
    fixture.detectChanges();

    const alerts = fixture.nativeElement.querySelectorAll('[role="alert"]');
    expect(alerts.length).toBe(1);
    expect(alerts[0].textContent).toContain('Your session has expired. Please log in again.');
    expect(fixture.nativeElement.querySelector('.request-error button')).toBeNull();
    expect(fixture.nativeElement.textContent).toContain('Please log in to start a validation.');
    expect(app.question).toBe('');
  });

  it('offers to restore the login again when the server could not be reached', () => {
    currentUser.set(undefined);
    sessionNotice.set('unavailable');
    fixture.detectChanges();
    const attempts = restoreSession.mock.calls.length;

    expect(fixture.nativeElement.querySelector('[role="alert"]')?.textContent).toContain(
      'The server could not be reached, so your login could not be restored.',
    );
    const retryButton = fixture.nativeElement.querySelector(
      '.request-error button',
    ) as HTMLButtonElement;
    expect(retryButton.textContent).toContain('Try again');

    retryButton.click();

    expect(restoreSession).toHaveBeenCalledTimes(attempts + 1);
  });

  it('ignores the answer to a request that was sent before the user signed out', () => {
    const pendingRequest = new Subject<ValidateStepResponse>();
    createValidation.mockReturnValue(of(createdValidation()));
    validateStep.mockReturnValue(pendingRequest);
    app.question = 'Question?';
    app.initialAnswer = 'Initial answer';
    app.onCreateValidation();

    currentUser.set(undefined);
    fixture.detectChanges();
    pendingRequest.next(new ValidateStepResponse({ isCompleted: true, score: 0.8 }));
    pendingRequest.complete();
    fixture.detectChanges();

    expect(app.lastScore).toBeUndefined();
    expect(getValidationDetails).not.toHaveBeenCalled();
    expect(fixture.nativeElement.querySelector('mat-progress-bar')).toBeNull();
  });

  it('shows the whole explanation of every step in the history', () => {
    const explanation = 'A long explanation. '.repeat(40).trim();
    mockStoredValidation([
      new ValidationStepModel({
        id: 'initial-step-id',
        inquiry: 'Question?',
        userAnswer: 'Initial answer',
        score: 0.4,
        aiExplanation: explanation,
        isFinal: true,
      }),
    ]);
    createValidation.mockReturnValue(of(createdValidation()));
    validateStep.mockReturnValue(of(new ValidateStepResponse({ isCompleted: true, score: 0.4 })));
    app.question = 'Question?';
    app.initialAnswer = 'Initial answer';

    app.onCreateValidation();
    fixture.detectChanges();

    const step = fixture.nativeElement.querySelector('.step-list li') as HTMLElement;
    expect(step.textContent).toContain(explanation);
    expect(step.textContent).toContain('Score: 0.40');
    // Lines of a Material list cut their text off after one line.
    expect(fixture.nativeElement.querySelector('mat-list-item')).toBeNull();
  });

  describe('with the ID of a validation in the URL', () => {
    const scoredStep = () =>
      new ValidationStepModel({
        id: 'initial-step-id',
        inquiry: 'Question?',
        userAnswer: 'Initial answer',
        score: 0.4,
        aiExplanation: 'Too vague.',
      });

    it('writes the ID of a new validation to the URL without loading it again', async () => {
      createValidation.mockReturnValue(of(createdValidation()));
      validateStep.mockReturnValue(new Subject<ValidateStepResponse>());
      app.question = 'Question?';
      app.initialAnswer = 'Initial answer';

      app.onCreateValidation();
      await settle();

      expect(TestBed.inject(Router).url).toBe('/?validation=validation-id');
      expect(getValidationDetails).not.toHaveBeenCalled();
    });

    it('restores the validation with its open follow-up question', async () => {
      mockStoredValidation([
        scoredStep(),
        new ValidationStepModel({ id: 'follow-up-step-id', inquiry: 'Where exactly?' }),
      ]);
      const dialogClosed = new Subject<{ userAnswer: string } | undefined>();
      openDialog.mockReturnValue({ afterClosed: () => dialogClosed.asObservable() });
      validateStep.mockReturnValue(new Subject<ValidateStepResponse>());

      await navigateTo('/?validation=validation-id');

      expect(getValidationDetails).toHaveBeenCalledExactlyOnceWith('validation-id');
      expect(app.question).toBe('Question?');
      expect(app.initialAnswer).toBe('Initial answer');
      expect(app.lastScore).toBe(0.4);
      expect(app.lastExplanation).toBe('Too vague.');
      expect(openDialog.mock.lastCall?.[1].data).toEqual({ inquiry: 'Where exactly?' });

      dialogClosed.next({ userAnswer: 'Berlin' });

      const [validationId, request] = validateStep.mock.calls[0];
      expect(validationId).toBe('validation-id');
      expect(request?.stepId).toBe('follow-up-step-id');
      expect(request?.userAnswer).toBe('Berlin');
    });

    it('offers to score an answer that was stored but not scored', async () => {
      mockStoredValidation([
        new ValidationStepModel({
          id: 'initial-step-id',
          inquiry: 'Question?',
          userAnswer: 'Initial answer',
        }),
      ]);
      validateStep.mockReturnValue(new Subject<ValidateStepResponse>());

      await navigateTo('/?validation=validation-id');

      expect(alertText()).toContain('has not been scored yet');
      expect(openDialog).not.toHaveBeenCalled();
      (fixture.nativeElement.querySelector('.request-error button') as HTMLButtonElement).click();

      const [validationId, request] = validateStep.mock.calls[0];
      expect(validationId).toBe('validation-id');
      expect(request?.stepId).toBe('initial-step-id');
      // The server rejects an answer for a step that already contains one.
      expect(request?.userAnswer).toBeUndefined();
    });

    it.each([400, 404])('reports an unknown validation and removes its ID (%i)', async (status) => {
      getValidationDetails.mockReturnValue(
        throwError(() => new SwaggerException('Not found', status, '', {}, null)),
      );

      await navigateTo('/?validation=unknown-id');

      expect(alertText()).toContain('This validation was not found in your account.');
      expect(fixture.nativeElement.querySelector('.request-error button')).toBeNull();
      expect(TestBed.inject(Router).url).toBe('/');
      expect(getValidationDetails).toHaveBeenCalledTimes(1);
    });

    it('keeps the ID and offers to reload when the validation could not be loaded', async () => {
      getValidationDetails.mockReturnValue(throwError(() => new Error('Network unavailable')));

      await navigateTo('/?validation=validation-id');

      expect(alertText()).toContain('The history could not be loaded');
      expect(TestBed.inject(Router).url).toBe('/?validation=validation-id');
    });

    it('waits for the login before it loads the validation', async () => {
      const user = currentUser();
      currentUser.set(undefined);
      await settle();
      mockStoredValidation([scoredStep()]);

      await navigateTo('/?validation=validation-id');
      expect(getValidationDetails).not.toHaveBeenCalled();
      expect(TestBed.inject(Router).url).toBe('/?validation=validation-id');

      currentUser.set(user);
      await settle();
      expect(getValidationDetails).toHaveBeenCalledExactlyOnceWith('validation-id');
    });

    it('returns to the validation after an expired session', async () => {
      const user = currentUser();
      mockStoredValidation([scoredStep()]);
      await navigateTo('/?validation=validation-id');

      currentUser.set(undefined);
      sessionNotice.set('expired');
      await settle();
      expect(app.question).toBe('');

      currentUser.set(user);
      sessionNotice.set(undefined);
      await settle();
      expect(getValidationDetails).toHaveBeenCalledTimes(2);
      expect(app.question).toBe('Question?');
    });

    it('removes the ID when the user signs out', async () => {
      mockStoredValidation([scoredStep()]);
      await navigateTo('/?validation=validation-id');

      currentUser.set(undefined);
      await settle();

      expect(TestBed.inject(Router).url).toBe('/');
    });
  });

  function mockStoredValidation(steps: ValidationStepModel[]): void {
    getValidationDetails.mockReturnValue(
      of(
        new ValidationDetailsModel({
          id: 'validation-id',
          question: 'Question?',
          initialAnswer: 'Initial answer',
          isCompleted: false,
          steps,
        }),
      ),
    );
  }

  async function navigateTo(url: string): Promise<void> {
    await TestBed.inject(Router).navigateByUrl(url);
    await settle();
  }

  // Runs the effects and waits for the navigation that they start.
  async function settle(): Promise<void> {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  }

  function alertText(): string | null | undefined {
    return fixture.nativeElement.querySelector('[role="alert"]')?.textContent;
  }
});
