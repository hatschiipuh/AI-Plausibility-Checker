import {
  ChangeDetectionStrategy,
  ChangeDetectorRef,
  Component,
  computed,
  effect,
  inject,
  untracked,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatToolbarModule } from '@angular/material/toolbar';
import { ActivatedRoute, Router } from '@angular/router';
import { defer, finalize, map } from 'rxjs';
import {
  BusinessServiceClient,
  CreateValidationRequest,
  SwaggerException,
  ValidateStepRequest,
  ValidationModel,
  ValidationDetailsModel,
  ValidationStepModel,
} from './api/business-service-client';
import {
  InquiryDialogComponent,
  InquiryDialogResult,
} from './inquiry-dialog/inquiry-dialog.component';
import { AuthService } from './auth.service';
import { AccountMenuComponent } from './account-menu/account-menu.component';
import { VALIDATION_INPUT_LIMITS } from './validation-input-limits';

/** The query parameter that holds the ID of the open validation, so that a reload finds it again. */
const validationQueryParameter = 'validation';

/** A follow-up question that the server stores until the user answers it. */
interface PendingFollowUp {
  stepId: string;
  inquiry: string;
}

@Component({
  selector: 'app-root',
  imports: [
    CommonModule,
    FormsModule,
    MatToolbarModule,
    MatCardModule,
    MatFormFieldModule,
    MatInputModule,
    MatButtonModule,
    MatProgressBarModule,
    MatIconModule,
    AccountMenuComponent,
  ],
  templateUrl: './app.component.html',
  styleUrl: './app.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AppComponent {
  protected readonly authService = inject(AuthService);
  protected readonly inputLimits = VALIDATION_INPUT_LIMITS;

  private readonly client = inject(BusinessServiceClient);
  private readonly changeDetectorRef = inject(ChangeDetectorRef);
  private readonly dialog = inject(MatDialog);
  private readonly router = inject(Router);
  private readonly validationIdInUrl = toSignal(
    inject(ActivatedRoute).queryParamMap.pipe(
      map((params) => params.get(validationQueryParameter)),
    ),
  );
  private isInquiryDialogOpen = false;
  private wasSignedIn = false;

  currentValidation?: ValidationModel;
  validationDetails?: ValidationDetailsModel;
  steps: ValidationStepModel[] = [];
  question = '';
  initialAnswer = '';
  lastScore?: number;
  lastExplanation?: string;
  isCompleted = false;
  protected pendingFollowUp?: PendingFollowUp;
  protected errorMessage?: string;
  protected isCreatingValidation = false;
  protected isValidating = false;
  protected isLoadingDetails = false;

  private retryAction?:
    | { kind: 'step'; validationId: string; stepId: string; userAnswer?: string }
    | { kind: 'details'; validationId: string };

  protected get isBusy(): boolean {
    return this.isCreatingValidation || this.isValidating || this.isLoadingDetails;
  }

  protected get canRetryStep(): boolean {
    return this.retryAction?.kind === 'step' && !this.isValidating;
  }

  // Signing out clears the page, so the reason is shown apart from the request errors.
  protected readonly sessionNoticeMessage = computed(() => {
    switch (this.authService.sessionNotice()) {
      case 'expired':
        return 'Your session has expired. Please log in again.';
      case 'unavailable':
        return 'The server could not be reached, so your login could not be restored.';
      default:
        return undefined;
    }
  });

  // A request can still be on its way when the session ends. Its answer belongs to a page that
  // is already cleared and must not fill it again.
  private get isSignedOut(): boolean {
    return !this.authService.isAuthenticated();
  }

  protected get canRetryDetails(): boolean {
    return this.retryAction?.kind === 'details' && !this.isLoadingDetails;
  }

  constructor() {
    this.authService.restoreSession();

    effect(() => {
      if (this.authService.isAuthenticated()) {
        this.wasSignedIn = true;
        return;
      }

      this.clearValidationState();
      this.changeDetectorRef.markForCheck();

      // An expired session keeps the ID, so that the user returns to the validation after the login.
      if (this.wasSignedIn && untracked(this.authService.sessionNotice) !== 'expired') {
        this.setValidationIdInUrl(null);
      }

      this.wasSignedIn = false;
    });

    effect(() => {
      const validationId = this.validationIdInUrl();
      if (
        validationId &&
        this.authService.isAuthenticated() &&
        validationId !== this.currentValidation?.id
      ) {
        untracked(() => this.openValidation(validationId));
      }
    });
  }

  onCreateValidation(): void {
    if (!this.authService.currentUser()?.id || this.isBusy) {
      return;
    }

    const request = new CreateValidationRequest({
      question: this.question.trim(),
      initialAnswer: this.initialAnswer.trim(),
    });

    if (!request.question || !request.initialAnswer) {
      return;
    }

    this.errorMessage = undefined;
    this.retryAction = undefined;
    this.isCreatingValidation = true;
    this.changeDetectorRef.markForCheck();

    defer(() => this.client.createValidation(request))
      .pipe(
        finalize(() => {
          this.isCreatingValidation = false;
          this.changeDetectorRef.markForCheck();
        }),
      )
      .subscribe({
        next: (validation) => {
          if (this.isSignedOut) {
            return;
          }

          if (!validation.id || !validation.pendingStepId) {
            this.errorMessage =
              'The validation could not be started because the server response is incomplete.';
            this.changeDetectorRef.markForCheck();
            return;
          }

          this.currentValidation = validation;
          this.setValidationIdInUrl(validation.id);
          this.validationDetails = undefined;
          this.steps = [];
          this.lastScore = undefined;
          this.lastExplanation = undefined;
          this.pendingFollowUp = undefined;
          this.isCompleted = validation.isCompleted ?? false;
          // The initial step already holds the question and the initial answer on the server.
          this.validateStep(validation.id, validation.pendingStepId);
          this.changeDetectorRef.markForCheck();
        },
        error: (error: unknown) => {
          if (this.isSignedOut) {
            return;
          }

          this.errorMessage = this.getRequestErrorMessage(
            error,
            'The validation could not be created. Please check your connection and try again.',
          );
          this.changeDetectorRef.markForCheck();
        },
      });
  }

  private validateStep(validationId: string, stepId: string, userAnswer?: string): void {
    if (this.isValidating) {
      return;
    }

    const request = new ValidateStepRequest({
      stepId,
      userAnswer,
    });

    const retryAction = { kind: 'step' as const, validationId, stepId, userAnswer };
    this.retryAction = undefined;
    this.errorMessage = undefined;
    this.isValidating = true;
    this.changeDetectorRef.markForCheck();

    defer(() => this.client.validateStep(validationId, request))
      .pipe(
        finalize(() => {
          this.isValidating = false;
          this.changeDetectorRef.markForCheck();
        }),
      )
      .subscribe({
        next: (response) => {
          if (this.isSignedOut) {
            return;
          }

          this.handleValidateStepResponse(response);
        },
        error: (error: unknown) => {
          if (this.isSignedOut) {
            return;
          }

          this.errorMessage = this.getRequestErrorMessage(
            error,
            'The answer could not be scored. Your input is kept, so you can try again.',
          );
          // A conflict means the server already scored this step, for example when an earlier
          // response was lost. Retrying cannot succeed, but reloading shows the current state.
          this.retryAction =
            error instanceof SwaggerException && error.status === 409
              ? { kind: 'details', validationId }
              : retryAction;
          this.changeDetectorRef.markForCheck();
        },
      });
  }

  protected retryPendingStep(): void {
    const action = this.retryAction;
    if (action?.kind !== 'step' || this.isValidating) {
      return;
    }

    this.validateStep(action.validationId, action.stepId, action.userAnswer);
  }

  private handleValidateStepResponse(response: {
    score?: number;
    aiExplanation?: string | undefined;
    nextInquiry?: string | undefined;
    nextStepId?: string | undefined;
    isCompleted?: boolean;
  }): void {
    this.lastScore = response.score;
    this.lastExplanation = response.aiExplanation;
    this.isCompleted = response.isCompleted ?? false;
    this.pendingFollowUp =
      !this.isCompleted && response.nextStepId && response.nextInquiry
        ? { stepId: response.nextStepId, inquiry: response.nextInquiry }
        : undefined;
    this.changeDetectorRef.markForCheck();

    if (this.pendingFollowUp) {
      this.openInquiryDialog(this.pendingFollowUp);
    }

    if (this.currentValidation?.id) {
      this.loadValidationDetails(this.currentValidation.id);
    }
  }

  // Shows a validation that was started before the page was loaded.
  private openValidation(validationId: string): void {
    this.clearValidationState();
    this.currentValidation = new ValidationModel({ id: validationId });
    this.loadValidationDetails(validationId);
  }

  // Replaces the history entry: going back leaves the page instead of switching the validation
  // while a request for the current one may still be running.
  private setValidationIdInUrl(validationId: string | null): void {
    void this.router.navigate([], {
      queryParams: { [validationQueryParameter]: validationId },
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
  }

  loadValidationDetails(validationId: string): void {
    if (this.isLoadingDetails) {
      return;
    }

    const retryAction = { kind: 'details' as const, validationId };
    this.retryAction = undefined;
    this.errorMessage = undefined;
    this.isLoadingDetails = true;
    this.changeDetectorRef.markForCheck();

    defer(() => this.client.getValidationDetails(validationId))
      .pipe(
        finalize(() => {
          this.isLoadingDetails = false;
          this.changeDetectorRef.markForCheck();
        }),
      )
      .subscribe({
        next: (details) => {
          if (this.isSignedOut) {
            return;
          }

          this.validationDetails = details;
          this.steps = details.steps ?? [];
          this.isCompleted = details.isCompleted ?? false;
          this.pendingFollowUp = this.isCompleted
            ? undefined
            : this.findPendingFollowUp(this.steps);
          this.showStoredValidation(validationId, details);
          this.changeDetectorRef.markForCheck();

          if (this.pendingFollowUp) {
            this.openInquiryDialog(this.pendingFollowUp);
          }
        },
        error: (error: unknown) => {
          if (this.isSignedOut) {
            return;
          }

          // The ID in the URL is malformed, or the validation does not exist for this account.
          if (error instanceof SwaggerException && (error.status === 400 || error.status === 404)) {
            this.clearValidationState();
            this.setValidationIdInUrl(null);
            this.errorMessage = 'This validation was not found in your account.';
            this.changeDetectorRef.markForCheck();
            return;
          }

          this.errorMessage = this.getRequestErrorMessage(
            error,
            'The history could not be loaded. Please try again.',
          );
          this.retryAction = retryAction;
          this.changeDetectorRef.markForCheck();
        },
      });
  }

  // Fills what the page does not know after a reload: the input, the last score, and an answer that
  // is stored but was not scored, for example because the scoring failed before the reload.
  private showStoredValidation(validationId: string, details: ValidationDetailsModel): void {
    this.question ||= details.question ?? '';
    this.initialAnswer ||= details.initialAnswer ?? '';

    const lastScoredStep = this.steps.filter((step) => step.score != null).at(-1);
    if (lastScoredStep) {
      this.lastScore = lastScoredStep.score;
      this.lastExplanation = lastScoredStep.aiExplanation;
    }

    const unscoredStep = this.steps.find((step) => step.score == null && step.userAnswer?.trim());
    if (unscoredStep?.id) {
      this.errorMessage = 'Your answer is stored but has not been scored yet.';
      this.retryAction = { kind: 'step', validationId, stepId: unscoredStep.id };
    }
  }

  protected retryLoadValidationDetails(): void {
    const action = this.retryAction;
    if (action?.kind === 'details' && !this.isLoadingDetails) {
      this.loadValidationDetails(action.validationId);
    }
  }

  private getRequestErrorMessage(error: unknown, fallback: string): string {
    if (error instanceof SwaggerException) {
      if (error.status === 400) {
        return 'The server rejected the request. Please check your input.';
      }

      if (error.status === 409) {
        return 'This step was already scored or the validation is completed. Reload the history to see the current state.';
      }

      if (error.status === 429) {
        return 'You have reached the limit for validations. Your input is kept, so you can try again later.';
      }

      if (error.status === 502) {
        return 'The scoring service is currently unavailable. Your input is kept, so you can try again.';
      }

      if (error.status === 504) {
        return 'The scoring service took too long to respond. Your input is kept, so you can try again.';
      }
    }

    return fallback;
  }

  // The server stores a follow-up question as a step without an answer.
  private findPendingFollowUp(steps: ValidationStepModel[]): PendingFollowUp | undefined {
    for (const step of steps) {
      const inquiry = step.inquiry?.trim();
      if (step.id && inquiry && !step.userAnswer?.trim()) {
        return { stepId: step.id, inquiry };
      }
    }

    return undefined;
  }

  protected answerPendingFollowUp(): void {
    if (this.pendingFollowUp && !this.isBusy) {
      this.openInquiryDialog(this.pendingFollowUp);
    }
  }

  private openInquiryDialog(followUp: PendingFollowUp): void {
    if (!this.currentValidation?.id) {
      return;
    }

    if (this.isInquiryDialogOpen) {
      return;
    }

    this.isInquiryDialogOpen = true;

    const dialogRef = this.dialog.open<
      InquiryDialogComponent,
      { inquiry: string },
      InquiryDialogResult
    >(InquiryDialogComponent, {
      width: '640px',
      disableClose: true,
      data: { inquiry: followUp.inquiry },
    });

    dialogRef.afterClosed().subscribe((result) => {
      this.isInquiryDialogOpen = false;
      this.changeDetectorRef.markForCheck();

      if (!result?.userAnswer || !this.currentValidation?.id) {
        return;
      }

      this.validateStep(this.currentValidation.id, followUp.stepId, result.userAnswer);
    });
  }

  private clearValidationState(): void {
    this.currentValidation = undefined;
    this.validationDetails = undefined;
    this.steps = [];
    this.question = '';
    this.initialAnswer = '';
    this.lastScore = undefined;
    this.lastExplanation = undefined;
    this.pendingFollowUp = undefined;
    this.isCompleted = false;
    this.errorMessage = undefined;
    this.retryAction = undefined;
  }
}
