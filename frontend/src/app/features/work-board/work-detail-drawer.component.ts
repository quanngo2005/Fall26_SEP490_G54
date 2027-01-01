import {
  Component,
  computed,
  DestroyRef,
  HostListener,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { Router } from '@angular/router';
import { catchError, forkJoin, map, Observable, of, Subject, switchMap } from 'rxjs';
import { EmployeeService } from '../../core/employee.service';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { SubmissionDetail } from '../../core/result-submission.models';
import { ResultSubmissionService } from '../../core/result-submission.service';
import {
  WorkChecklistItem,
  WorkDetail,
  WorkDetailTransaction,
  WorkListItem,
} from '../../core/work.models';
import { WorkService } from '../../core/work.service';
import { LayoutIconComponent } from '../../shared/layout';
import { CloseWorkDialogComponent } from '../work-detail/close-work-dialog.component';
import { CorrectCifDialogComponent } from '../work-detail/correct-cif-dialog.component';
import { ReopenWorkDialogComponent } from '../work-detail/reopen-work-dialog.component';
import {
  ResultSubmitted,
  SubmitResultDialogComponent,
} from '../work-detail/submit-result-dialog.component';
import { WorkHistoryComponent } from '../work-detail/work-history.component';
import {
  canCorrectCif,
  canHandOver,
  failureText,
  hasMatchedCode,
  isOpen,
  isReturned,
  latestSubmission,
  PanelStep,
  stepOf,
  workLabel,
} from '../work-detail/work-panel.utils';
import { WorkPlanDialogComponent } from '../work-detail/work-plan-dialog.component';
import { WorkResultsComponent } from '../work-detail/work-results.component';
import { WorkSummaryComponent } from '../work-detail/work-summary.component';
import { HandoverDialogComponent } from './handover-dialog.component';
import { businessClock, dateOnly } from './work-board.utils';

type PanelDialog = 'submit' | 'close' | 'reopen' | 'exclude' | 'cif' | 'handover' | 'plan';
type SecondaryKey = 'close' | 'handover' | 'withdraw' | 'exclude' | 'plan';

interface SecondaryAction {
  key: SecondaryKey;
  icon: string;
  label: string;
  /** Why it is not available now; shown under the button. */
  locked: string;
}

/**
 * M2: everything about one work in the panel beside the list. The assignee works here; their manager reads the same panel and
 * reviews, transfers or excludes. `changed` tells the page to refresh its list.
 */
@Component({
  selector: 'app-work-detail-drawer',
  imports: [
    CloseWorkDialogComponent,
    CorrectCifDialogComponent,
    HandoverDialogComponent,
    LayoutIconComponent,
    ReopenWorkDialogComponent,
    SubmitResultDialogComponent,
    WorkHistoryComponent,
    WorkPlanDialogComponent,
    WorkResultsComponent,
    WorkSummaryComponent,
  ],
  templateUrl: './work-detail-drawer.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/drawer.scss',
    '../work-detail/work-panel.scss',
    './work-detail-drawer.component.scss',
  ],
})
export class WorkDetailDrawerComponent extends LocalizedComponent {
  private readonly works = inject(WorkService);
  private readonly submissionApi = inject(ResultSubmissionService);
  private readonly employees = inject(EmployeeService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly reloads = new Subject<string>();

  readonly workId = input.required<string>();
  /** Opens the submit dialog as soon as the work is loaded, for the buttons of the list. */
  readonly startSubmit = input(false);
  /** `YYYY-MM-DD`; the page passes the business day of the server when it knows it. */
  readonly today = input(businessClock(new Date()).date);
  readonly closed = output<void>();
  readonly changed = output<void>();
  /** Another work of the same customer. */
  readonly openWork = output<string>();

  protected readonly work = signal<WorkDetail | null>(null);
  /** Null when they could not be loaded. */
  protected readonly submissions = signal<readonly SubmissionDetail[] | null>([]);
  protected readonly isAssignee = signal(false);
  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  protected readonly busy = signal(false);
  protected readonly dialog = signal<PanelDialog | null>(null);
  protected readonly notice = signal<{ isError: boolean; text: string } | null>(null);

  protected readonly latest = computed(() => latestSubmission(this.submissions() ?? []));
  protected readonly isOpen = isOpen;
  protected readonly isReturned = computed(() => {
    const work = this.work();
    return !!work && isReturned(work, this.latest());
  });
  protected readonly canCorrectCif = computed(() => {
    const work = this.work();
    return !!work && this.isAssignee() && canCorrectCif(work);
  });
  protected readonly cifLocked = computed(() => {
    const work = this.work();
    return !!work?.customerCif && this.isAssignee() && hasMatchedCode(work);
  });
  protected readonly step = computed<PanelStep | null>(() => {
    const work = this.work();
    return work ? stepOf(work, this.latest(), this.isAssignee()) : null;
  });
  protected readonly checklist = computed(() =>
    [...(this.work()?.checklistItems ?? [])].sort((a, b) => a.sortOrder - b.sortOrder),
  );
  protected readonly checklistDone = computed(() =>
    this.i18n.translate('workPanel.checklist.done', {
      done: this.checklist().filter((item) => item.isDone).length,
      total: this.checklist().length,
    }),
  );
  protected readonly handoverWorks = computed<WorkListItem[]>(() => {
    const work = this.work();
    return work
      ? [{ ...work, departmentId: null, departmentCode: null, departmentName: null }]
      : [];
  });

  /** Usable actions first, then the ones that say why they wait. */
  protected readonly actions = computed<SecondaryAction[]>(() => {
    const work = this.work();
    if (!work) return [];
    const { actions: names, locked } = this.localization.workPanel;
    const open = isOpen(work);
    const pending = this.latest()?.status === 'SUBMITTED';
    const list: SecondaryAction[] = [];
    if (this.isAssignee()) {
      if (open && work.canClose && this.step() !== 'close') {
        list.push({
          key: 'close',
          icon: 'check',
          label: names.closeOrStop,
          locked: pending ? locked.pending : '',
        });
      }
      if (open && pending) {
        list.push({
          key: 'withdraw',
          icon: 'chevron',
          label: names.withdraw,
          locked: hasMatchedCode(work) ? locked.matched : '',
        });
      }
    } else if (work.status === 'CANCELLED' && !work.exclusionConfirmedAt) {
      list.push({ key: 'exclude', icon: 'close', label: names.exclude, locked: '' });
    }
    if (open) {
      list.push({
        key: 'handover',
        icon: 'swap',
        label: this.isAssignee() ? names.handover : names.transfer,
        locked: canHandOver(work) ? '' : work.businessCampaignId ? locked.campaign : locked.status,
      });
    }
    if (work.canEditPlan) {
      list.push({ key: 'plan', icon: 'pen', label: names.editPlan, locked: '' });
    }
    return list.sort((a, b) => Number(!!a.locked) - Number(!!b.locked));
  });

  constructor() {
    super();
    let isFirst = true;
    toObservable(this.workId)
      .pipe(takeUntilDestroyed())
      .subscribe((id) => {
        this.work.set(null);
        this.dialog.set(null);
        this.notice.set(null);
        isFirst = true;
        this.reloads.next(id);
      });
    this.reloads
      .pipe(
        switchMap((id) => {
          this.loading.set(true);
          this.failed.set(false);
          return this.load(id);
        }),
        takeUntilDestroyed(),
      )
      .subscribe((loaded) => {
        this.loading.set(false);
        if (!loaded) {
          this.failed.set(true);
          return;
        }
        this.submissions.set(loaded.submissions);
        this.isAssignee.set(loaded.me === loaded.work.assigneeEmployeeId);
        this.work.set(loaded.work);
        const step = this.step();
        if (isFirst && this.startSubmit() && step && ['submit', 'fix', 'resubmit'].includes(step)) {
          this.dialog.set('submit');
        }
        isFirst = false;
      });
  }

  @HostListener('document:keydown.escape')
  protected onEscape(): void {
    // An open dialog takes the key first; the panel stays until it is closed.
    if (!this.dialog()) this.closed.emit();
  }

  protected reload(): void {
    this.reloads.next(this.workId());
  }

  protected day(value: string): string {
    return this.i18n.formatDate(dateOnly(value));
  }

  protected service(work: WorkDetail): string {
    return work.customerName && work.workTypeName && work.workTypeName !== work.customerName
      ? work.workTypeName
      : work.customerName
        ? work.title
        : (work.workTypeName ?? '');
  }

  // ---- actions --------------------------------------------------------------------------------------

  protected take(step: PanelStep): void {
    const work = this.work();
    if (!work) return;
    switch (step) {
      case 'start':
        this.run(this.works.changeStatus(work.id, { status: 'IN_PROGRESS' }), 'started');
        break;
      case 'review':
        void this.router.navigate(['/review-verify'], {
          state: { submissionId: this.latest()?.id },
          // The drawer may already be open on that page.
          onSameUrlNavigation: 'reload',
        });
        this.closed.emit();
        break;
      case 'close':
      case 'reopen':
        this.dialog.set(step);
        break;
      default:
        this.dialog.set('submit');
    }
  }

  protected act(key: SecondaryKey): void {
    if (key === 'withdraw') this.withdraw();
    else this.dialog.set(key);
  }

  protected withdraw(): void {
    const latest = this.latest();
    if (latest) this.run(this.submissionApi.withdraw(latest.id), 'withdrawn');
  }

  protected removeCode(code: WorkDetailTransaction): void {
    this.run(
      this.submissionApi.removeTransactionCode(this.workId(), code.id),
      'codeRemoved',
      code.transactionCode,
    );
  }

  protected tick(item: WorkChecklistItem, event: Event): void {
    const box = event.target as HTMLInputElement;
    this.busy.set(true);
    this.works
      .setChecklistItem(this.workId(), item.id, box.checked)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (work) => {
          this.busy.set(false);
          this.work.set(work);
          this.changed.emit();
        },
        error: (error: unknown) => {
          box.checked = item.isDone;
          this.fail(error);
        },
      });
  }

  protected onSubmitted({ mode, oldCodeKept }: ResultSubmitted): void {
    this.finish(oldCodeKept ? 'oldCodeKept' : mode === 'fix' ? 'fixed' : 'submitted');
  }

  protected onClosed(work: WorkDetail): void {
    this.finish(work.status === 'CANCELLED' ? 'stopped' : 'closed');
  }

  protected onPlanSaved(): void {
    this.finish();
    this.notice.set({ isError: false, text: this.localization.work.detail.toast.planSaved });
  }

  protected onCifSaved(): void {
    this.finish();
    this.notice.set({ isError: false, text: this.localization.work.detail.cif.saved });
  }

  protected onCifLocked(): void {
    this.finish();
    this.notice.set({ isError: true, text: this.localization.work.detail.cif.errorLocked });
  }

  /** Something was saved: say so, then refresh the panel and the list without blanking them. */
  protected finish(done?: keyof typeof this.localization.workPanel.done, code = ''): void {
    const work = this.work();
    this.dialog.set(null);
    if (done && work) {
      this.notice.set({
        isError: false,
        text: this.i18n.translate(`workPanel.done.${done}`, { work: workLabel(work), code }),
      });
    }
    this.reload();
    this.changed.emit();
  }

  private run(
    request: Observable<unknown>,
    done: 'started' | 'withdrawn' | 'codeRemoved',
    code = '',
  ): void {
    if (this.busy()) return;
    this.busy.set(true);
    request.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.busy.set(false);
        this.finish(done, code);
      },
      error: (error: unknown) => {
        this.dialog.set(null);
        this.fail(error);
      },
    });
  }

  private fail(error: unknown): void {
    this.busy.set(false);
    this.notice.set({
      isError: true,
      text: failureText(error, this.localization.workPanel.failed),
    });
    this.reload();
  }

  private load(id: string): Observable<{
    work: WorkDetail;
    submissions: SubmissionDetail[] | null;
    me: string | null;
  } | null> {
    return forkJoin({
      work: this.works.detail(id),
      submissions: this.submissionApi.getSubmissionsByWork(id).pipe(catchError(() => of(null))),
      me: this.employees.me().pipe(
        map((me) => me.id as string | null),
        catchError(() => of(null)),
      ),
    }).pipe(catchError(() => of(null)));
  }
}
