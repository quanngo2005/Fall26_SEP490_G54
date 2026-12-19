import { Component, computed, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { PagedResult } from '../../core/paged-result.model';
import {
  catchError,
  EMPTY,
  finalize,
  forkJoin,
  Observable,
  of,
  Subject,
  switchMap,
  tap,
} from 'rxjs';
import { HttpErrorResponse } from '@angular/common/http';
import { RouteStateService } from '../../core/route-state.service';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import {
  ControlStandard,
  DecisionType,
  EvidenceItem,
  VerificationDecisionPayload,
  VerificationDecisionResult,
  VerificationDossier,
  VerificationHistoryItem,
  VerificationQueueItem,
} from '../../core/verification.models';
import { VerificationService } from '../../core/verification.service';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { displayBytes, displayNumber, initials } from '../../shared/ui/display';
import { openBlob } from '../appeals/appeal-display';

const MIN_FEEDBACK_LENGTH = 10;
const DECIDABLE = ['SUBMITTED', 'UNDER_REVIEW'];
const METRICS_COMMENT_PATTERN = /\s*<!--\s*METRICS_JSON:[\s\S]*?-->\s*/g;

@Component({
  selector: 'app-review-verify',
  standalone: true,
  imports: [FormsModule, RouterLink, HeaderComponent, SidebarComponent],
  templateUrl: './review-verify.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/workspace-page.scss',
    '../../shared/ui/workspace-page.part2.scss',
    '../../shared/ui/modal.scss',
    './review-verify.component.scss',
  ],
  host: {
    '(document:keydown.escape)': 'closeConfirm()',
  },
})
export class ReviewVerifyComponent extends LocalizedComponent {
  private readonly api = inject(VerificationService);
  private readonly routeState = inject(RouteStateService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly reload = new Subject<void>();

  protected readonly submissionId = signal<string | null>(null);
  protected readonly queuePage = signal(1);
  protected readonly queue = signal<PagedResult<VerificationQueueItem> | null>(null);
  protected readonly hasNextPage = computed(() => {
    const page = this.queue();
    return page !== null && page.page * page.pageSize < page.totalCount;
  });
  protected readonly dossier = signal<VerificationDossier | null>(null);
  protected readonly history = signal<VerificationHistoryItem[]>([]);
  protected readonly standards = signal<ControlStandard[]>([]);
  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  protected readonly notFound = signal(false);

  protected readonly decision = signal<DecisionType | null>(null);
  protected readonly feedback = signal('');
  protected readonly deadline = signal('');
  protected readonly confirmOpen = signal(false);
  protected readonly submitting = signal(false);
  protected readonly result = signal<VerificationDecisionResult | null>(null);
  protected readonly errorKey = signal<string | null>(null);
  protected readonly previewFailed = signal(false);
  protected readonly showValidation = signal(false);

  protected readonly canDecide = computed(() => {
    const status = this.dossier()?.status;
    return !!status && DECIDABLE.includes(status);
  });
  protected readonly feedbackRequired = computed(
    () => this.decision() === 'REVISION_REQUIRED' || this.decision() === 'REJECTED',
  );
  protected readonly feedbackValid = computed(
    () => !this.feedbackRequired() || this.feedback().trim().length >= MIN_FEEDBACK_LENGTH,
  );
  protected readonly deadlineValid = computed(() => {
    if (this.decision() !== 'REVISION_REQUIRED') return true;
    const time = new Date(this.deadline()).getTime();
    return Number.isFinite(time) && time > Date.now();
  });
  protected readonly formValid = computed(
    () => this.decision() !== null && this.feedbackValid() && this.deadlineValid(),
  );

  constructor() {
    super();
    this.reload
      .pipe(
        switchMap(() => {
          const id = this.submissionId();
          this.loading.set(true);
          this.failed.set(false);
          this.notFound.set(false);
          const request: Observable<unknown> = id
            ? forkJoin({
                dossier: this.api.dossier(id),
                // History is supplementary; the dossier must still render when it is unavailable.
                history: this.api.history(id).pipe(catchError(() => of([]))),
              }).pipe(tap(({ dossier, history }) => this.apply(dossier, history)))
            : this.api.queue(this.queuePage()).pipe(tap((page) => this.queue.set(page)));
          return request.pipe(
            catchError((error: unknown) => {
              this.notFound.set(error instanceof HttpErrorResponse && error.status === 404);
              this.failed.set(true);
              return EMPTY;
            }),
            finalize(() => this.loading.set(false)),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe();

    this.routeState
      .watch('submissionId')
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((id) => {
        this.submissionId.set(id);
        this.dossier.set(null);
        this.history.set([]);
        this.result.set(null);
        this.queue.set(null);
        this.queuePage.set(1);
        this.decision.set(null);
        this.feedback.set('');
        this.deadline.set('');
        this.confirmOpen.set(false);
        this.errorKey.set(null);
        this.previewFailed.set(false);
        this.showValidation.set(false);
        this.reload.next();
      });
  }

  protected openQueuePage(page: number): void {
    this.queuePage.set(page);
    this.refresh();
  }

  protected refresh(): void {
    this.reload.next();
  }

  protected toggleStandard(id: string): void {
    this.standards.update((list) =>
      list.map((standard) =>
        standard.id === id ? { ...standard, passed: !standard.passed } : standard,
      ),
    );
  }

  protected selectDecision(decision: DecisionType): void {
    this.decision.set(decision);
    this.errorKey.set(null);
  }

  protected openEvidence(file: EvidenceItem): void {
    this.previewFailed.set(false);
    this.api
      .evidence(file.fileId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (blob) => openBlob(blob),
        error: () => this.previewFailed.set(true),
      });
  }

  protected narrativeText(raw: string | null): string {
    const cleaned = raw?.replace(METRICS_COMMENT_PATTERN, '').trim() ?? '';
    return cleaned.length > 0 ? cleaned : this.localization.review.notAvailable;
  }

  protected openConfirm(): void {
    this.showValidation.set(true);
    if (!this.formValid()) return;
    this.errorKey.set(null);
    this.confirmOpen.set(true);
  }

  protected closeConfirm(): void {
    if (!this.submitting()) this.confirmOpen.set(false);
  }

  protected confirm(): void {
    const id = this.submissionId();
    const decision = this.decision();
    if (!id || !decision || !this.formValid() || this.submitting()) return;
    const payload: VerificationDecisionPayload = {
      decision,
      feedback: this.feedback().trim() || null,
      resubmitDeadline:
        decision === 'REVISION_REQUIRED' ? new Date(this.deadline()).toISOString() : null,
      checklistResults: this.standards().map((standard) => ({
        standardId: standard.id,
        isPassed: standard.passed,
      })),
    };
    this.submitting.set(true);
    this.api
      .submitDecision(id, payload)
      .pipe(
        finalize(() => this.submitting.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (result) => {
          if (this.submissionId() !== id) return;
          this.confirmOpen.set(false);
          this.result.set(result);
          this.decision.set(null);
          this.feedback.set('');
          this.deadline.set('');
          this.showValidation.set(false);
          this.reload.next();
        },
        error: (error: unknown) => {
          if (this.submissionId() !== id) return;
          this.confirmOpen.set(false);
          this.errorKey.set(this.errorKeyFor(error));
        },
      });
  }

  protected dismissResult(): void {
    this.result.set(null);
  }

  protected errorText(): string {
    const key = this.errorKey();
    return key ? this.i18n.translate(key) : '';
  }

  protected display(value: number | null | undefined): string {
    return displayNumber(value, this.i18n.currentLanguage(), this.localization.review.notAvailable);
  }

  protected size(bytes: number | null): string {
    return displayBytes(bytes, this.i18n.currentLanguage(), this.localization.review.notAvailable);
  }

  protected initials(name: string): string {
    return initials(name);
  }

  protected statusLabel(status: string): string {
    const text = this.localization.review;
    switch (status) {
      case 'DRAFT':
        return text.statusDraft;
      case 'SUBMITTED':
        return text.statusSubmitted;
      case 'UNDER_REVIEW':
        return text.statusUnderReview;
      case 'APPROVED':
        return text.statusApproved;
      case 'REJECTED':
        return text.statusRejected;
      case 'WITHDRAWN':
        return text.statusWithdrawn;
      default:
        return text.notAvailable;
    }
  }

  protected decisionLabel(decision: string): string {
    const text = this.localization.review;
    switch (decision) {
      case 'APPROVED':
        return text.approvedSummary;
      case 'REVISION_REQUIRED':
        return text.revisionSummary;
      case 'REJECTED':
        return text.rejectedSummary;
      case 'PENDING':
        return text.pendingSummary;
      default:
        return text.notAvailable;
    }
  }

  private apply(dossier: VerificationDossier, history: VerificationHistoryItem[]): void {
    this.dossier.set(dossier);
    this.history.set(history);
    this.standards.set(dossier.controlStandards.map((standard) => ({ ...standard })));
  }

  /** Branches on the stable HTTP status / errorCode, never on the message text. */
  private errorKeyFor(error: unknown): string {
    const status = error instanceof HttpErrorResponse ? error.status : null;
    const body: unknown = error instanceof HttpErrorResponse ? error.error : null;
    const code =
      body && typeof body === 'object' && 'errorCode' in body
        ? (body as { errorCode?: unknown }).errorCode
        : null;

    switch (code) {
      case 'MAKER_CANNOT_BE_CHECKER':
        return 'review.makerCheckerError';
      case 'EVIDENCE_LOCKED':
        return 'review.lockedError';
      case 'VERIFICATION_INVALID_STATE':
        return 'review.invalidStateError';
      case 'KPI_TARGET_NOT_ASSIGNED':
        return 'review.targetNotAssignedError';
      case 'KPI_ALREADY_CONTRIBUTED':
        return 'review.alreadyContributedError';
      case 'PERIOD_LOCKED':
        return 'review.periodLockedError';
      case 'VALIDATION_ERROR':
        return 'review.validationError';
      case 'NOT_FOUND':
        return 'review.notFound';
      default:
        return status === 403 ? 'review.forbiddenError' : 'review.decisionFailed';
    }
  }
}
