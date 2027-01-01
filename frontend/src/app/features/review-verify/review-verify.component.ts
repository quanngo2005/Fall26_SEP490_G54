import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { catchError, EMPTY, forkJoin, map, of, Subject, switchMap, tap } from 'rxjs';
import { AuthService } from '../../core/auth.service';
import { EmployeeService } from '../../core/employee.service';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { FULL_ACCESS_PERMISSION, normalizePermission } from '../../core/organization.guard';
import { ResultSubmissionService } from '../../core/result-submission.service';
import { RouteStateService, stateValue } from '../../core/route-state.service';
import { VerificationDecisionPayload, VerificationQueueItem } from '../../core/verification.models';
import { VerificationService } from '../../core/verification.service';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { WorkDetailDrawerComponent } from '../work-board/work-detail-drawer.component';
import { businessClock } from '../work-board/work-board.utils';
import { wrongCodes } from '../work-detail/work-panel.utils';
import { ReviewDossierComponent } from './review-dossier.component';
import {
  dossierLabel,
  hasKpi,
  nextAfter,
  ReviewRecord,
  reviewRecord,
  waitingDays,
} from './review-verify.utils';

const PAGE_SIZE = 50;

/** M8: the submissions waiting for a decision on the left, the chosen one with its codes on the right. */
@Component({
  selector: 'app-review-verify',
  imports: [HeaderComponent, ReviewDossierComponent, SidebarComponent, WorkDetailDrawerComponent],
  templateUrl: './review-verify.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/workspace-page.scss',
    '../../shared/ui/drawer.scss',
    './review-verify.component.scss',
  ],
})
export class ReviewVerifyComponent extends LocalizedComponent {
  private readonly verifications = inject(VerificationService);
  private readonly submissions = inject(ResultSubmissionService);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly queueRequests = new Subject<number>();
  private readonly recordRequests = new Subject<string>();
  private page = 1;

  protected readonly today = signal(businessClock(new Date()).date);
  protected readonly queue = signal<readonly VerificationQueueItem[]>([]);
  protected readonly total = signal(0);
  protected readonly queueState = signal<'loading' | 'ready' | 'error'>('loading');
  protected readonly selectedId = signal<string | null>(null);
  /** On a narrow screen the list and the submission take turns; true shows the submission. */
  protected readonly showsRecord = signal(false);
  protected readonly record = signal<ReviewRecord | null>(null);
  protected readonly recordState = signal<'loading' | 'ready' | 'error'>('loading');
  protected readonly saving = signal(false);
  protected readonly notice = signal<{ tone: 'success' | 'error'; text: string } | null>(null);
  protected readonly workId = signal<string | null>(null);

  private readonly me = toSignal(
    inject(EmployeeService)
      .me()
      .pipe(
        map((me) => me.id),
        // The server refuses an own submission anyway.
        catchError(() => of(null)),
      ),
    { initialValue: null },
  );
  protected readonly own = computed(
    () => !!this.me() && this.record()?.dossier.submitter.employeeId === this.me(),
  );
  protected readonly canOpenWork = computed(() =>
    (this.auth.currentUser()?.permissions ?? [])
      .map(normalizePermission)
      .some((code) => code === 'WORK_READ' || code === FULL_ACCESS_PERMISSION),
  );
  protected readonly nextId = computed(() => nextAfter(this.queue(), this.selectedId() ?? ''));
  protected readonly isEmpty = computed(
    () => this.queueState() === 'ready' && this.queue().length === 0 && !this.selectedId(),
  );

  constructor() {
    super();
    this.queueRequests
      .pipe(
        switchMap((page) =>
          this.verifications.queue(page, PAGE_SIZE).pipe(
            tap((result) => {
              this.page = page;
              this.total.set(result.totalCount);
              this.queue.update((list) => (page === 1 ? result.items : [...list, ...result.items]));
              this.queueState.set('ready');
              const first = result.items[0];
              if (!this.selectedId() && first) this.select(first.submissionId);
            }),
            catchError(() => {
              this.queueState.set('error');
              return EMPTY;
            }),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe();
    this.recordRequests
      .pipe(
        switchMap((id) =>
          this.verifications.dossier(id).pipe(
            switchMap((dossier) =>
              forkJoin({
                dossier: of(dossier),
                submissions: this.submissions.getSubmissionsByWork(dossier.workId),
              }),
            ),
            map(({ dossier, submissions }) => reviewRecord(dossier, submissions)),
            tap((record) => {
              this.record.set(record);
              this.recordState.set('ready');
            }),
            catchError(() => {
              this.record.set(null);
              this.recordState.set('error');
              return EMPTY;
            }),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe();
    inject(RouteStateService)
      .watchState()
      .pipe(takeUntilDestroyed())
      .subscribe((state) => {
        const id = stateValue(state, 'submissionId');
        if (id) this.pick(id);
      });
    this.loadQueue();
  }

  protected loadQueue(): void {
    this.queueState.set('loading');
    this.queueRequests.next(1);
  }

  protected loadMore(): void {
    this.queueState.set('loading');
    this.queueRequests.next(this.page + 1);
  }

  protected pick(id: string): void {
    this.notice.set(null);
    this.showsRecord.set(true);
    this.select(id);
  }

  protected loadRecord(): void {
    const id = this.selectedId();
    if (!id) return;
    this.recordState.set('loading');
    this.recordRequests.next(id);
  }

  protected next(): void {
    const id = this.nextId();
    if (id) this.pick(id);
    this.loadQueue();
  }

  /** The work changed in its panel, so what is on this page may be out of date. */
  protected workChanged(): void {
    this.loadRecord();
    this.loadQueue();
  }

  protected decide(payload: VerificationDecisionPayload): void {
    const record = this.record();
    if (!record || this.saving()) return;
    this.saving.set(true);
    this.notice.set(null);
    this.verifications
      .submitDecision(record.dossier.submissionId, payload)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.saving.set(false);
          this.notice.set({ tone: 'success', text: this.doneText(record, payload) });
          this.moveOn();
        },
        error: (error: unknown) => {
          this.saving.set(false);
          this.notice.set({ tone: 'error', text: this.failure(error) });
          // Somebody else, or Core, was faster: show what the submission is now.
          if (error instanceof HttpErrorResponse && error.status === 409) this.workChanged();
        },
      });
  }

  protected waiting(item: VerificationQueueItem): string {
    const count = waitingDays(item.submittedAt, this.today());
    return count === 0
      ? this.localization.review.sentToday
      : this.i18n.translate(count === 1 ? 'review.waitingOne' : 'review.waiting', { count });
  }

  /** To the submission behind the decided one; the list is then read again. */
  private moveOn(): void {
    const next = this.nextId();
    this.selectedId.set(next);
    this.record.set(null);
    if (next) this.loadRecord();
    else this.showsRecord.set(false);
    this.loadQueue();
  }

  private select(id: string): void {
    if (this.selectedId() !== id) this.record.set(null);
    this.selectedId.set(id);
    this.loadRecord();
  }

  private doneText(record: ReviewRecord, payload: VerificationDecisionPayload): string {
    const { dossier } = record;
    const work = dossierLabel(dossier);
    if (payload.decision !== 'APPROVED') {
      return this.i18n.translate('review.done.returned', { work });
    }
    const text = this.localization.review.done;
    const kpi = !hasKpi(dossier)
      ? ''
      : wrongCodes(dossier.work).length > 0
        ? text.wrongCode
        : dossier.work.kpi?.status === 'CONFIRMED'
          ? ''
          : text.waitingCore;
    return [this.i18n.translate('review.done.approved', { work }), kpi].filter(Boolean).join(' ');
  }

  private failure(error: unknown): string {
    const text = this.localization.review.failed;
    if (!(error instanceof HttpErrorResponse)) return text.generic;
    const code = (error.error as { errorCode?: string } | null)?.errorCode;
    if (code === 'MAKER_CANNOT_BE_CHECKER') return this.localization.review.own;
    if (code === 'PERIOD_LOCKED') return text.periodLocked;
    // The form checks the rest; only the clock of the server can still disagree.
    if (error.status === 400) return text.deadline;
    if (error.status === 409) return text.stale;
    return error.status === 403 ? text.denied : text.generic;
  }
}
