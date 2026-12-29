import { Component, computed, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { formatDate } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { catchError, forkJoin, of, switchMap } from 'rxjs';
import { ApiResponse } from '../../../core/api-response.model';
import { BusinessDateService } from '../../../core/business-date.service';
import { EmployeePlanService } from '../../../core/employee-plan.service';
import { EmployeeService } from '../../../core/employee.service';
import { MyTargetFeedback } from '../../../core/my-targets.models';
import { MyTargetsService } from '../../../core/my-targets.service';
import { NotificationService } from '../../../core/notification.service';
import { TargetChangeService } from '../../../core/target-change.service';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import { ActionIconComponent, UiSelectComponent } from '../../../shared/ui';
import { textCell } from '../../target-setup/adjust/adjust-cells';
import { isMoneyUnit } from '../../target-setup/plan/plan-engine';
import {
  AdjustCell,
  AdjustColumn,
  AdjustGridComponent,
  AdjustRow,
} from '../../target-setup/adjust/adjust-grid.component';
import { AdjustSheetComponent } from '../../target-setup/adjust/adjust-sheet.component';
import { ChangeText } from '../../target-setup/adjust/change-text';

type StatusFilter = 'ALL' | 'OPEN' | 'ANSWERED';

/** What the employee has done in the running quarter, and did in the same one last year. */
interface Facts {
  readonly soFar: number | null;
  readonly lastYear: number | null;
}

const MAX_REPLY = 500;
const QUARTERS = [0, 1, 2, 3] as const;

/**
 * What the employees of the department answered to their targets (`/target-allocation/:year/feedback`, or without a year
 * from a notification): the numbers they propose next to those in effect, the reason, and the reply of the manager.
 */
@Component({
  selector: 'app-employee-feedback-page',
  imports: [
    HeaderComponent,
    SidebarComponent,
    ActionIconComponent,
    UiSelectComponent,
    AdjustGridComponent,
    AdjustSheetComponent,
  ],
  templateUrl: './employee-feedback-page.component.html',
  styleUrls: [
    '../../../shared/ui/ui-controls.scss',
    '../../../shared/ui/workspace-page.scss',
    '../../target-setup/plan/target-plan-page.component.scss',
    '../../target-setup/plan/plan-filters.component.scss',
    '../change/employee-change-page.component.scss',
    './employee-feedback-page.component.scss',
    '../../target-setup/plan/plan-segments.scss',
    '../../target-setup/plan-buttons.scss',
  ],
})
export class EmployeeFeedbackPageComponent extends ChangeText implements OnInit {
  private readonly api = inject(MyTargetsService);
  private readonly changes = inject(TargetChangeService);
  private readonly plans = inject(EmployeePlanService);
  private readonly employeeApi = inject(EmployeeService);
  private readonly notifications = inject(NotificationService);
  private readonly date = inject(BusinessDateService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly maxReply = MAX_REPLY;
  protected readonly department = signal<{ id: string; name: string } | null>(null);
  private readonly feedback = signal<MyTargetFeedback[] | null>(null);
  protected readonly loaded = computed(() => this.feedback() !== null);
  protected readonly failed = signal(false);
  protected readonly sending = signal(false);
  protected readonly message = signal<{ kind: 'ok' | 'error'; text: string } | null>(null);
  protected readonly query = signal('');
  protected readonly status = signal<StatusFilter>('ALL');
  protected readonly employee = signal('');
  private readonly picked = signal(Number(this.route.snapshot.paramMap.get('year')) || null);
  protected readonly opened = signal<string | null>(null);
  private readonly replies = signal<Readonly<Record<string, string>>>({});
  private readonly facts = signal<Readonly<Record<string, Facts>>>({});

  protected get t() {
    return this.localization.employeePlan.feedback;
  }

  /** The year of the address, else the one with the latest feedback still to answer. */
  protected readonly year = computed(() => {
    const all = this.feedback() ?? [];
    return (
      this.picked() ??
      (all.find((f) => f.reply === null) ?? all[0])?.year ??
      this.date.today().getFullYear()
    );
  });
  protected readonly years = computed(() =>
    [...new Set([this.year(), ...(this.feedback() ?? []).map((f) => f.year)])]
      .sort((a, b) => b - a)
      .map((y) => ({ value: `${y}`, label: `${y}` })),
  );
  private readonly ofYear = computed(() =>
    (this.feedback() ?? []).filter((f) => f.year === this.year()),
  );
  protected readonly employees = computed(() => {
    const names = new Map(this.ofYear().map((f) => [f.employeeId, f]));
    return [
      { value: '', label: this.t.status.ALL },
      ...[...names.values()].map((f) => ({
        value: f.employeeId,
        label: f.employeeName,
        sublabel: f.employeeCode,
      })),
    ];
  });
  private readonly candidates = computed(() => {
    const q = this.query().trim().toLowerCase();
    return this.ofYear().filter(
      (f) =>
        (!this.employee() || f.employeeId === this.employee()) &&
        `${f.kpiCode} ${f.kpiName} ${f.employeeName} ${f.employeeCode}`.toLowerCase().includes(q),
    );
  });
  protected readonly segments = computed(() =>
    (['ALL', 'OPEN', 'ANSWERED'] as const).map((id) => ({
      id,
      n: this.candidates().filter((f) => this.matches(f, id)).length,
    })),
  );
  protected readonly note = computed(() => {
    const open = this.ofYear().filter((f) => f.reply === null).length;
    return open
      ? this.t.unanswered.replace('{n}', `${open}`)
      : this.ofYear().length
        ? this.t.allAnswered
        : '';
  });

  protected readonly columns = computed<AdjustColumn[]>(() => {
    const group = this.t.targets.replace('{year}', `${this.year()}`);
    // counts need less room than money
    const width = this.ofYear().some((f) => isMoneyUnit(f.unit)) ? 116 : 76;
    return [
      { id: 'name', label: this.t.employee, width: 188, start: true },
      { id: 'kpi', label: 'KPI', width: 196, start: true },
      { id: 'unit', label: this.words.col.unit, width: 82, start: true },
      ...QUARTERS.map((q) => ({
        id: `q${q}`,
        label: this.text.quarter.replace('{n}', `${q + 1}`),
        width,
        group,
      })),
      { id: 'year', label: this.text.wholeYear, width: width + 14, group },
      { id: 'diff', label: this.t.diff, width: 74, group },
      { id: 'at', label: this.t.sentAt, width: 60 },
      { id: 'state', label: this.t.state, width: 142 },
    ];
  });
  protected readonly rows = computed<AdjustRow[]>(() =>
    this.candidates()
      .filter((f) => this.matches(f, this.status()))
      .flatMap((f) => {
        const open = this.opened() === f.id;
        const row: AdjustRow = {
          id: f.id,
          kind: 'kpi',
          code: f.employeeName,
          name: f.employeeCode,
          open,
          cells: this.cells(f),
        };
        return open
          ? [row, { id: `${f.id}|panel`, kind: 'actions', code: '', name: '', cells: {} }]
          : [row];
      }),
  );

  ngOnInit(): void {
    this.load();
    this.notifications.targetChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.load());
  }

  protected load(): void {
    this.failed.set(false);
    this.employeeApi
      .me()
      .pipe(
        switchMap((me) => {
          this.department.set({ id: me.departmentId, name: me.departmentName });
          return this.api.received(me.departmentId);
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (feedback) => {
          const first = this.feedback() === null;
          this.feedback.set(feedback);
          const next = this.ofYear().find((f) => f.reply === null);
          if (first && next) {
            this.toggle(next.id);
          }
        },
        error: () => this.failed.set(true),
      });
  }

  private matches(f: MyTargetFeedback, status: StatusFilter): boolean {
    return status === 'ALL' || (status === 'OPEN') === (f.reply === null);
  }

  private cells(f: MyTargetFeedback): Record<string, AdjustCell> {
    const change = (now: number | null, proposed: number | null): AdjustCell => ({
      kind: 'change',
      from: this.num(now, f.unit),
      to: this.num(proposed ?? now, f.unit),
    });
    const by = f.proposedYear === null ? 0 : f.proposedYear - (f.currentYear ?? 0);
    return {
      kpi: { ...textCell(f.kpiCode), note: f.kpiName } as AdjustCell,
      unit: textCell(this.unitOf(f), 'muted'),
      ...Object.fromEntries(
        QUARTERS.map((q) => [`q${q}`, change(f.currentQuarters[q], f.proposedQuarters[q])]),
      ),
      year: change(f.currentYear, f.proposedYear),
      diff: textCell(
        by ? this.signed(by, f.unit) : '—',
        by > 0 ? 'more' : by < 0 ? 'out' : 'muted',
      ),
      at: textCell(formatDate(f.createdAt, 'dd/MM', 'en'), 'muted'),
      state: {
        kind: 'state',
        text: f.reply === null ? this.t.status.OPEN : this.t.status.ANSWERED,
        tone: f.reply === null ? 'wait' : 'done',
      },
    };
  }

  // ---------------------------------------------------------------- one feedback

  protected toggle(id: string): void {
    this.opened.update((open) => (open === id ? null : id));
    if (this.opened()) {
      this.loadFacts();
    }
  }

  protected feedbackOf(rowId: string): MyTargetFeedback {
    return this.feedback()!.find((f) => rowId.startsWith(f.id))!;
  }

  /** The running quarter of the plan year (1-4), or its first one before it starts. */
  protected readonly quarter = computed(() => {
    const today = this.date.today();
    return today.getFullYear() === this.year() ? Math.floor(today.getMonth() / 3) + 1 : 1;
  });

  protected factsOf(f: MyTargetFeedback): Facts | undefined {
    return this.facts()[`${f.year}|${f.kpiId}|${f.employeeId}`];
  }

  protected targetOf(f: MyTargetFeedback): string {
    return this.t.ofTarget
      .replace('{target}', this.num(f.currentQuarters[this.quarter() - 1], f.unit))
      .replace('{unit}', this.unitOf(f));
  }

  protected at(iso: string): string {
    return formatDate(iso, 'dd/MM/yyyy HH:mm', 'en');
  }

  protected replyOf(f: MyTargetFeedback): string {
    return this.replies()[f.id] ?? '';
  }

  protected type(f: MyTargetFeedback, text: string): void {
    this.replies.update((all) => ({ ...all, [f.id]: text }));
  }

  /** Results are only there to judge the feedback by: without them the page still works. */
  private loadFacts(): void {
    const department = this.department();
    const year = this.year();
    if (!department || Object.keys(this.facts()).some((key) => key.startsWith(`${year}|`))) {
      return;
    }
    const quarter = this.quarter() - 1;
    forkJoin([
      this.changes.adjustment(department.id, year).pipe(catchError(() => of(null))),
      this.plans.get(department.id, year).pipe(catchError(() => of(null))),
    ])
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(([adjustment, plan]) => {
        const facts: Record<string, Facts> = {};
        for (const kpi of adjustment?.kpis ?? []) {
          const history = plan?.kpis.find((k) => k.kpiId === kpi.kpiId)?.employees;
          for (const person of kpi.people) {
            facts[`${year}|${kpi.kpiId}|${person.employeeId}`] = {
              soFar: person.quarterActuals[quarter],
              lastYear:
                history
                  ?.find((e) => e.employeeId === person.employeeId)
                  ?.history.find((h) => h.year === year - 1)?.actualQuarters[quarter] ?? null,
            };
          }
        }
        this.facts.update((all) => ({ ...all, ...facts }));
      });
  }

  protected send(f: MyTargetFeedback): void {
    const reply = this.replyOf(f).trim();
    if (!reply || this.sending()) {
      return;
    }
    this.sending.set(true);
    this.api
      .reply(f.id, reply)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (answered) => {
          this.sending.set(false);
          this.feedback.update((all) => all!.map((x) => (x.id === answered.id ? answered : x)));
          this.message.set({ kind: 'ok', text: this.t.sent.replace('{name}', f.employeeName) });
        },
        error: (error: HttpErrorResponse) => {
          this.sending.set(false);
          const body = error.error as ApiResponse<unknown> | null;
          this.message.set({
            kind: 'error',
            text: this.t.sendFailed.replace('{message}', body?.message ?? ''),
          });
        },
      });
  }

  // ---------------------------------------------------------------- moving around

  protected pickYear(year: string): void {
    this.picked.set(Number(year));
    this.employee.set('');
    this.opened.set(null);
  }

  protected go(path: (string | number)[], kpi?: string): void {
    void this.router.navigate(
      ['/target-allocation', ...path],
      kpi ? { queryParams: { kpi } } : undefined,
    );
  }
}
