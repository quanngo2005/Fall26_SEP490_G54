import { Component, computed, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { ApiResponse } from '../../../core/api-response.model';
import { EmployeeService } from '../../../core/employee.service';
import {
  EmployeeTransferHistory,
  EmployeeTransferKpi,
  EmployeeTransferPerson,
  EmployeeTransferReason,
} from '../../../core/employee-plan.models';
import { EmployeePlanService } from '../../../core/employee-plan.service';
import { ActionIconComponent, ActionIconName, UiSelectComponent } from '../../../shared/ui';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import {
  AdjustEdit,
  AdjustGridComponent,
  AdjustRow,
} from '../../target-setup/adjust/adjust-grid.component';
import { AdjustSheetComponent, LegendItem } from '../../target-setup/adjust/adjust-sheet.component';
import { ReasonBarComponent, ReasonOption } from '../../target-setup/adjust/reason-bar.component';
import {
  FilterSegment,
  PlanFiltersComponent,
} from '../../target-setup/plan/plan-filters.component';
import { fromInput } from '../../target-setup/plan/plan-number';
import { CHART_COLORS } from '../../target-setup/plan/plan-charts.component';
import { Scope } from '../../target-setup/plan/progress/plan-forecast';
import { ProgressText } from '../../target-setup/plan/progress/progress-text';
import { EmployeeTransferStore } from './employee-transfer.store';
import { TransferHistoryComponent } from './transfer-history.component';
import { TransferPeopleComponent } from './transfer-people.component';
import { TransferSheet } from './transfer-sheet';
import { TransferToolsComponent } from './transfer-tools.component';

const REASONS: readonly { id: EmployeeTransferReason; icon: ActionIconName }[] = [
  { id: 'LEAVING', icon: 'leave' },
  { id: 'DEPARTMENT_CHANGE', icon: 'department' },
  { id: 'REASSIGN', icon: 'transfer' },
];
/** Months next to each other before the table shows one at a time. */
const SIDE_BY_SIDE = 2;

/**
 * DM transfer of one employee's targets to colleagues (`/target-allocation/:year/transfer`, contract "Employee plan:
 * transfer targets"): why, who and from when; then the KPIs with everyone's targets, actuals and forecast before and
 * after. Someone who leaves hands over everything, someone who stays only what is typed for the months ahead.
 */
@Component({
  selector: 'app-employee-transfer-page',
  imports: [
    HeaderComponent,
    SidebarComponent,
    ActionIconComponent,
    AdjustGridComponent,
    AdjustSheetComponent,
    PlanFiltersComponent,
    ReasonBarComponent,
    TransferHistoryComponent,
    TransferPeopleComponent,
    TransferToolsComponent,
    UiSelectComponent,
  ],
  providers: [EmployeeTransferStore],
  templateUrl: './employee-transfer-page.component.html',
  styleUrls: [
    '../../../shared/ui/ui-controls.scss',
    '../../../shared/ui/workspace-page.scss',
    '../../target-setup/plan/target-plan-page.component.scss',
    './employee-transfer-page.component.scss',
    '../../target-setup/plan/plan-segments.scss',
    '../../target-setup/plan-buttons.scss',
  ],
})
export class EmployeeTransferPageComponent extends ProgressText implements OnInit {
  protected readonly store = inject(EmployeeTransferStore);
  private readonly api = inject(EmployeePlanService);
  private readonly employeeApi = inject(EmployeeService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly year = Number(this.route.snapshot.paramMap.get('year'));
  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  /** Why the server refused to load, when it says so. */
  protected readonly failure = signal<string | null>(null);
  protected readonly saving = signal(false);
  protected readonly department = signal<{ id: string; name: string } | null>(null);
  protected readonly reason = signal('');
  /** The note filled in for a department change, until something else is typed. */
  private filled = '';
  protected readonly message = signal<string | null>(null);

  protected readonly opened = signal<ReadonlySet<string>>(new Set());
  protected readonly query = signal('');
  /** `open`: a picked KPI that is not fully given out yet; `done`: one that is. */
  protected readonly filter = signal('all');
  protected readonly group = signal('');
  protected readonly unit = signal('');
  protected readonly scope = signal<Scope>(0);
  protected readonly shownMonth = signal<string>('0');
  protected readonly shownQuarter = signal<string>('0');
  protected readonly secondaryShown = signal(true);
  protected readonly historyOpen = signal(false);
  protected readonly history = signal<EmployeeTransferHistory[] | null>(null);
  protected readonly historyFailed = signal(false);

  protected get labels() {
    return this.localization.employeePlan.transfer;
  }

  protected readonly reasons = computed<ReasonOption[]>(() => {
    const allowed = this.store.leaver()?.reasons;
    return REASONS.map((r) => ({
      ...r,
      label: this.labels.reasons[r.id],
      disabled: !allowed?.includes(r.id),
      hint: allowed && !allowed.includes(r.id) ? this.labels.reasonOff[r.id] : null,
    }));
  });
  protected readonly legend = computed<LegendItem[]>(() => [
    { label: this.text.actual, mark: CHART_COLORS.actual },
    { label: this.text.forecast, mark: 'ahead' },
    { label: this.labels.marks.after, mark: CHART_COLORS.plan },
    { label: this.labels.marks.before, mark: 'mark' },
  ]);
  protected readonly people = computed(() =>
    (this.store.data()?.employees ?? [])
      .filter((e) => e.holds)
      .map((e) => ({ value: e.id, label: this.nameOf(e), sublabel: e.code })),
  );
  protected readonly monthOptions = computed(() =>
    (this.store.data()?.openMonths ?? []).map((m) => ({
      value: `${m.index}`,
      label: this.monthText(m.index),
    })),
  );
  /** Positions of the months in the table: all of them while they fit side by side. */
  protected readonly columns = computed(() => {
    const months = this.store.data()?.months ?? [];
    return months.length <= SIDE_BY_SIDE
      ? months.map((_, i) => i)
      : [Math.min(Number(this.shownMonth()), months.length - 1)];
  });
  protected readonly shownMonths = computed(() =>
    (this.store.data()?.months ?? []).map((m, i) => ({
      value: `${i}`,
      label: this.monthText(m.index),
    })),
  );
  protected readonly quarters = computed(() =>
    (this.store.data()?.quarters ?? []).map((q, i) => ({
      value: `${i}`,
      label: this.text.quarter.replace('{n}', `${q.index}`),
    })),
  );
  protected readonly quarter = computed<Scope>(
    () => Math.ceil((this.store.data()?.fromMonth ?? 1) / 3) as Scope,
  );
  protected readonly segments = computed<FilterSegment[]>(() => {
    const t = this.localization.employeePlan.filter;
    return (['all', 'open', 'done'] as const).map((id) => ({
      id,
      label: t[id],
      n: this.candidates().filter((k) => this.hasStatus(k, id)).length,
    }));
  });
  protected readonly groups = computed(() => [
    ...new Set(this.store.kpis().map((k) => k.groupName)),
  ]);
  protected readonly units = computed(() => {
    const ids = new Set(this.store.kpis().flatMap((k) => k.people.map((p) => p.employeeId)));
    return (this.store.data()?.employees ?? [])
      .filter((e) => ids.has(e.id))
      .map((e) => ({ value: e.id, label: e.name, sublabel: e.code }));
  });
  private readonly sheet = computed(
    () =>
      new TransferSheet(
        this.store,
        {
          text: this.labels,
          progress: this.text,
          split: this.localization.targetPlan.split,
          number: (v, unit) => this.num(v, unit),
          percent: (v) => this.percent(v),
          unit: (unit) => this.unitOf({ unit }),
          month: (n) => this.monthText(n),
          date: (iso) => this.i18n.formatDate(iso),
        },
        this.scope(),
      ),
  );
  protected readonly cards = computed(() => this.sheet().cards());
  protected readonly primaryColumns = computed(() => this.sheet().primaryColumns(this.columns()));
  protected readonly primaryRows = computed(() =>
    this.sheet().primaryRows(this.shownKpis(), this.opened(), this.columns()),
  );
  protected readonly secondaryQuarter = computed(() =>
    Math.min(Number(this.shownQuarter()), Math.max(0, this.quarters().length - 1)),
  );
  protected readonly secondaryColumns = computed(() =>
    this.sheet().secondaryColumns(this.secondaryQuarter()),
  );
  protected readonly secondaryRows = computed(() =>
    this.sheet().secondaryRows(this.secondaryQuarter()),
  );
  protected readonly canSave = computed(
    () => !this.saving() && this.store.ready() && this.reason().trim().length > 0,
  );

  /** KPIs left by the search, the group and the employee, who has them or can take them. */
  private readonly candidates = computed(() => {
    const q = this.query().trim().toLowerCase();
    const has = (...parts: string[]) => parts.some((p) => p.toLowerCase().includes(q));
    return this.store
      .kpis()
      .filter(
        (k) =>
          (!this.group() || k.groupName === this.group()) &&
          (!this.unit() || k.people.some((p) => p.employeeId === this.unit())) &&
          (!q ||
            has(k.code, k.name) ||
            k.people.some((p) => has(this.store.person(p.employeeId)?.name ?? ''))),
      );
  });
  protected readonly shownKpis = computed(() =>
    this.candidates().filter((k) => this.hasStatus(k, this.filter())),
  );

  private hasStatus(kpi: EmployeeTransferKpi, status: string): boolean {
    const open = this.store.unfinished().includes(kpi);
    return (
      status === 'all' || (status === 'open' ? open : !open && this.store.picked().includes(kpi))
    );
  }

  ngOnInit(): void {
    this.employeeApi
      .me()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (me) => {
          this.department.set({ id: me.departmentId, name: me.departmentName });
          this.load(this.route.snapshot.queryParamMap.get('from'), null, null);
        },
        error: () => this.fail(),
      });
  }

  /** Loads the transfer; with `keep` (after a refused save) the KPIs stay picked and are split again. */
  protected load(
    fromEmployeeId: string | null,
    fromMonth: number | null,
    reasonType: EmployeeTransferReason | null,
    keep = false,
  ): void {
    const department = this.department();
    if (!department) {
      return;
    }
    this.loading.set(true);
    this.failed.set(false);
    if (!keep) {
      this.message.set(null);
    }
    this.api
      .getTransfer(department.id, this.year, fromEmployeeId, fromMonth, reasonType)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (data) => {
          this.store.open(data, keep);
          this.fillReason();
          const first = this.store.picked()[0] ?? this.store.kpis()[0];
          this.opened.set(new Set(first ? [first.kpiId] : []));
          this.loading.set(false);
        },
        error: (error: unknown) => this.fail(error),
      });
  }

  /** A department change says by itself what it is for; another reason starts with an empty note again. */
  private fillReason(): void {
    const leaver = this.store.leaver();
    const moves = this.store.data()?.reasonType === 'DEPARTMENT_CHANGE' && leaver?.movesTo;
    const text = moves
      ? this.labels.movesNote
          .replace('{department}', leaver.movesTo!)
          .replace('{date}', this.i18n.formatDate(leaver.movesOn))
      : '';
    if (!this.reason().trim() || this.reason() === this.filled) {
      this.reason.set(text);
    }
    this.filled = text;
  }

  /** The same view again, or with another employee, month or reason. */
  protected reload(change: {
    employee?: string;
    month?: string;
    reason?: EmployeeTransferReason;
  }): void {
    const data = this.store.data();
    this.load(
      change.employee ?? data?.fromEmployeeId ?? null,
      change.month ? Number(change.month) : change.employee ? null : (data?.fromMonth ?? null),
      change.reason ?? (change.employee ? null : (data?.reasonType ?? null)),
    );
  }

  protected toggleRow(id: string): void {
    this.opened.update((set) => {
      const next = new Set(set);
      return next.delete(id) ? next : next.add(id);
    });
  }

  /** Ticking a KPI also opens it: the numbers are typed on the people's rows. */
  protected toggleKpi(id: string): void {
    this.store.togglePick(id);
    if (this.store.picked().some((k) => k.kpiId === id)) {
      this.opened.update((set) => new Set(set).add(id));
    }
  }

  protected kpiOf(row: AdjustRow): EmployeeTransferKpi | undefined {
    return this.store.kpis().find((k) => row.id.startsWith(k.kpiId));
  }

  /** A number typed in the table: `kpi|employee` in a month (`m0`) or as a secondary target. */
  protected edit(event: AdjustEdit, quarter: number | null = null): void {
    const [kpiId, employeeId] = event.row.split('|');
    const kpi = this.store.kpis().find((k) => k.kpiId === kpiId);
    if (!kpi) {
      return;
    }
    const i = quarter ?? Number(event.column.slice(1));
    const out = employeeId === this.store.data()?.fromEmployeeId;
    // the leaver's part may be typed as it is shown, with a minus
    const typed = out ? event.input.value.replace(/^\s*[-−]/, '') : event.input.value;
    const value = fromInput(typed, kpi.unit, 'trieu');
    this.message.set(null);
    if (value === undefined || (value ?? 0) < 0) {
      this.message.set(this.labels.invalid);
      event.input.value = event.before;
    } else if (quarter !== null) {
      this.store.setSecondary(kpi, employeeId, i, value ?? 0);
    } else if (!out) {
      this.store.setGiven(kpi, employeeId, i, value ?? 0);
    } else if (!this.store.setMove(kpi, i, value ?? 0)) {
      this.message.set(this.labels.tooMuch.replace('{value}', this.num(kpi.current[i], kpi.unit)));
      event.input.value = event.before;
    }
  }

  protected save(): void {
    const data = this.store.data();
    const leaver = this.store.leaver();
    const department = this.department();
    if (!data || !leaver || !department || !this.canSave()) {
      return;
    }
    const kpis = this.store.request();
    const takers = new Set(
      kpis.flatMap((k) => [...k.receivers, ...(k.secondary ?? [])]).map((r) => r.employeeId),
    );
    const text = this.labels;
    const confirmText = text.confirm
      .replace('{n}', `${kpis.length}`)
      .replace('{from}', leaver.name)
      .replace('{to}', [...takers].map((id) => this.store.person(id)?.name ?? '').join(', '))
      .replace('{month}', `${data.fromMonth}/${this.year}`);
    if (!window.confirm(confirmText)) {
      return;
    }
    this.saving.set(true);
    this.message.set(null);
    this.api
      .saveTransfer({
        departmentId: department.id,
        year: this.year,
        fromEmployeeId: leaver.id,
        fromMonth: data.fromMonth,
        reasonType: data.reasonType,
        reason: this.reason().trim(),
        secondaryMode: this.store.hasSecondary() ? this.store.secondaryMode() : null,
        kpis,
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.saving.set(false);
          void this.router.navigate(['/target-allocation', this.year], {
            state: { notice: text.done.replace('{name}', leaver.name) },
          });
        },
        error: (error: unknown) => {
          this.saving.set(false);
          this.message.set(text.saveFailed.replace('{message}', this.reasonOf(error) ?? ''));
          if (error instanceof HttpErrorResponse && error.status === 409) {
            // the numbers changed since the preview: show the new ones, keeping what was picked
            this.load(leaver.id, data.fromMonth, data.reasonType, true);
          }
        },
      });
  }

  protected openHistory(): void {
    const department = this.department();
    if (!department) {
      return;
    }
    this.historyOpen.set(true);
    this.historyFailed.set(false);
    this.history.set(null);
    this.api
      .transfers(department.id, this.year)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (entries) => this.history.set(entries),
        error: () => this.historyFailed.set(true),
      });
  }

  protected back(): void {
    void this.router.navigate(['/target-allocation', this.year]);
  }

  protected backToList(): void {
    void this.router.navigate(['/target-allocation']);
  }

  private nameOf(e: EmployeeTransferPerson): string {
    const { left, moved } = this.labels;
    return e.reasons.includes('REASSIGN')
      ? e.name
      : `${e.name} ${e.reasons.includes('LEAVING') ? left : moved}`;
  }

  private monthText(month: number): string {
    return this.labels.month.replace('{n}', `${month}`);
  }

  private reasonOf(error: unknown): string | null {
    const body =
      error instanceof HttpErrorResponse ? (error.error as ApiResponse<unknown> | null) : null;
    return body?.message ?? (error as Error | undefined)?.message ?? null;
  }

  private fail(error?: unknown): void {
    this.failure.set(error instanceof HttpErrorResponse ? this.reasonOf(error) : null);
    this.failed.set(true);
    this.loading.set(false);
  }
}
