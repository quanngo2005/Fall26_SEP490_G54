import { Component, computed, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { map, Observable, of, switchMap } from 'rxjs';
import { ActionIconComponent } from '../../../shared/ui';
import { ApiResponse } from '../../../core/api-response.model';
import { BusinessDateService } from '../../../core/business-date.service';
import { EmployeeService } from '../../../core/employee.service';
import { EmployeeRevision, EmployeeRevisionKpi } from '../../../core/employee-plan.models';
import { EmployeePlanService } from '../../../core/employee-plan.service';
import { TargetAdjustment } from '../../../core/target-change.models';
import { TargetChangeService } from '../../../core/target-change.service';
import { TargetPlanService } from '../../../core/target-plan.service';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import {
  AdjustEdit,
  AdjustGridComponent,
  AdjustRow,
} from '../../target-setup/adjust/adjust-grid.component';
import { banded } from '../../target-setup/adjust/adjust-cells';
import { AdjustSheetComponent } from '../../target-setup/adjust/adjust-sheet.component';
import { ChangeText } from '../../target-setup/adjust/change-text';
import {
  FilterSegment,
  PlanFiltersComponent,
} from '../../target-setup/plan/plan-filters.component';
import { isSplit } from '../../target-setup/plan/plan-engine';
import { fromInput, maxExceeded } from '../../target-setup/plan/plan-number';
import { clockOf } from '../../target-setup/plan/progress/plan-forecast';
import {
  openDocument,
  VersionDocumentComponent,
} from '../../target-setup/plan/version-document.component';
import { reasonText } from '../../target-setup/plan/version-reason';
import { EmployeeRevisionStore } from './employee-revision.store';
import { RevisionSheet } from './revision-sheet';

type Filter = 'all' | 'open' | 'done';

/** A changed number of the department in the quarter on screen; `kpi` is null when no employee has a part of it. */
interface Entry {
  readonly id: string;
  readonly groupName: string;
  readonly text: string;
  readonly kpi: EmployeeRevisionKpi | null;
  readonly rows: (open: boolean) => AdjustRow[];
}

/**
 * DM re-split of a BM version waiting for the department (`/target-allocation/:year/revision`, contract "Employee
 * plan: re-split a BM version"): why the version is made, then the department's changed numbers of a quarter with the
 * employees inside, prefilled with the suggestion. A split KPI must add up to the BM's new number before Confirm, an
 * average or ratio must not be easier than it for anybody; the version takes effect once every changed department
 * confirmed. Money is shown in triệu đ.
 */
@Component({
  selector: 'app-employee-revision-page',
  imports: [
    HeaderComponent,
    SidebarComponent,
    ActionIconComponent,
    AdjustGridComponent,
    AdjustSheetComponent,
    PlanFiltersComponent,
    VersionDocumentComponent,
  ],
  providers: [EmployeeRevisionStore],
  templateUrl: './employee-revision-page.component.html',
  styleUrls: [
    '../../../shared/ui/ui-controls.scss',
    '../../../shared/ui/workspace-page.scss',
    '../../target-setup/plan/target-plan-page.component.scss',
    '../../target-setup/plan/target-plan-page.component.part3.scss',
    '../../target-setup/plan/plan-segments.scss',
    './employee-revision-page.component.scss',
    '../../target-setup/plan-buttons.scss',
  ],
})
export class EmployeeRevisionPageComponent extends ChangeText implements OnInit {
  protected readonly store = inject(EmployeeRevisionStore);
  private readonly date = inject(BusinessDateService);
  private readonly api = inject(EmployeePlanService);
  private readonly changeApi = inject(TargetChangeService);
  private readonly planApi = inject(TargetPlanService);
  private readonly employeeApi = inject(EmployeeService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly year = Number(this.route.snapshot.paramMap.get('year'));
  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  protected readonly saving = signal(false);
  protected readonly department = signal<{ id: string; name: string } | null>(null);
  protected readonly message = signal<{ kind: 'ok' | 'error'; text: string } | null>(null);

  protected readonly query = signal('');
  protected readonly filter = signal<Filter>('all');
  protected readonly group = signal('');
  protected readonly unit = signal('');
  private readonly picked = signal<number | null>(null);
  private readonly opened = signal<ReadonlySet<string>>(new Set());

  protected readonly isSplit = isSplit;
  protected readonly editable = computed(() => this.store.revision()?.status !== 'APPLIED');

  /** The quarters the version changes, with how many KPIs are still to give out. */
  protected readonly quarters = computed(() => {
    const kpis = this.store.revision()?.kpis ?? [];
    const changed = [1, 2, 3, 4].filter(
      (n) => kpis.some((k) => this.has(k, n)) || this.changesOf(n).length,
    );
    return changed.map((n) => ({
      n,
      label: this.periodText(`Q${n}`),
      open: kpis.filter((k) => this.has(k, n) && !this.store.isDone(k, n)).length,
    }));
  });
  protected readonly quarter = computed(() => this.picked() ?? this.quarters()[0]?.n ?? 1);

  protected readonly sheet = computed(
    () =>
      new RevisionSheet(
        this.store,
        this.quarter(),
        this.year,
        clockOf(this.year, this.date.today()),
        {
          words: this.words,
          progress: this.text,
          split: this.localization.targetPlan.split,
          upcoming: this.localization.employeePlan.revision.upcoming,
          number: (v, unit) => this.num(v, unit),
          percent: (v) => this.percent(v),
          unit: (unit) => this.unitOf({ unit }),
        },
      ),
  );
  private readonly entries = computed<Entry[]>(() => {
    const names = new Map(this.store.numbers()?.kpis.map((k) => [k.kpiId, k]));
    const quarter = this.quarter();
    const kpis = (this.store.revision()?.kpis ?? []).filter((k) => this.has(k, quarter));
    return [
      ...kpis.map((kpi): Entry => ({
        id: kpi.kpiId,
        groupName: names.get(kpi.kpiId)?.groupName ?? '',
        text: [kpi.code, kpi.name, ...kpi.employees.map((e) => e.name)].join(' '),
        kpi,
        rows: (open) => this.sheet().rows(kpi, open, this.editable()),
      })),
      ...this.changesOf(quarter).map((change): Entry => {
        const name = names.get(change.kpiId)?.name ?? '';
        return {
          id: change.kpiId,
          groupName: names.get(change.kpiId)?.groupName ?? '',
          text: `${change.kpiCode} ${name}`,
          kpi: null,
          rows: () => [this.sheet().changeRow(change, name)],
        };
      }),
    ].sort((a, b) => a.groupName.localeCompare(b.groupName));
  });
  protected readonly groups = computed(() => [
    ...new Set(this.entries().flatMap((e) => (e.groupName ? [e.groupName] : []))),
  ]);
  protected readonly units = computed(() => {
    const people = this.entries().flatMap((e) => e.kpi?.employees ?? []);
    return [...new Map(people.map((e) => [e.employeeId, e])).values()].map((e) => ({
      value: e.employeeId,
      label: e.name,
      sublabel: e.code,
    }));
  });
  /** KPIs left by the search, the group and the employee, then by the status. */
  private readonly filters = computed<Record<Filter, Entry[]>>(() => {
    const q = this.query().trim().toLowerCase();
    const all = this.entries().filter(
      (e) =>
        (!q || e.text.toLowerCase().includes(q)) &&
        (!this.group() || e.groupName === this.group()) &&
        (!this.unit() || e.kpi?.employees.some((x) => x.employeeId === this.unit())),
    );
    const done = all.filter((e) => !e.kpi || this.store.isDone(e.kpi, this.quarter()));
    return { all, open: all.filter((e) => !done.includes(e)), done };
  });
  protected readonly segments = computed<FilterSegment[]>(() =>
    (['all', 'open', 'done'] as const).map((id) => ({
      id,
      label: this.localization.employeePlan.filter[id],
      n: this.filters()[id].length,
    })),
  );
  protected readonly shown = computed(() => this.filters()[this.filter()]);
  protected readonly result = computed(() => ({
    n: this.shown().length,
    total: this.entries().length,
    label: this.localization.targetPlan.filters.shown,
  }));
  protected readonly rows = computed<AdjustRow[]>(() =>
    banded(this.shown(), (e) => e.rows(this.opened().has(e.id))),
  );
  /** "1/2 KPI đã chia xong" */
  protected readonly summary = computed(() => {
    const kpis = this.entries().flatMap((e) => (e.kpi ? [e.kpi] : []));
    const done = kpis.filter((k) => this.store.isDone(k, this.quarter())).length;
    return this.localization.targetPlan.split.summary
      .replace('{done}', `${done}`)
      .replace('{total}', `${kpis.length}`);
  });

  ngOnInit(): void {
    this.load();
  }

  protected load(): void {
    this.loading.set(true);
    this.failed.set(false);
    this.employeeApi
      .me()
      .pipe(
        switchMap((me) => {
          this.department.set({ id: me.departmentId, name: me.departmentName });
          return this.api.getRevision(me.departmentId, this.year);
        }),
        switchMap((revision) => this.withNumbers(revision)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: ({ revision, numbers }) => {
          this.store.open(revision, numbers);
          this.openFirst();
          this.loading.set(false);
        },
        error: () => {
          this.failed.set(true);
          this.loading.set(false);
        },
      });
  }

  /** The year behind the employees' numbers; a version that changes nobody's has none to show. */
  private withNumbers(
    revision: EmployeeRevision | null,
  ): Observable<{ revision: EmployeeRevision | null; numbers: TargetAdjustment | null }> {
    return revision?.kpis.length
      ? this.changeApi
          .adjustment(this.department()!.id, this.year)
          .pipe(map((numbers) => ({ revision, numbers })))
      : of({ revision, numbers: null });
  }

  private has(kpi: EmployeeRevisionKpi, quarter: number): boolean {
    return kpi.quarters.some((q) => q.index === quarter);
  }

  /** Changed numbers of the department that no employee has a part of. */
  private changesOf(quarter: number) {
    const revision = this.store.revision();
    return (revision?.changes ?? []).filter(
      (c) =>
        c.periodCode === `${this.year}-Q${quarter}` &&
        !revision!.kpis.some((k) => k.kpiId === c.kpiId),
    );
  }

  protected pick(quarter: number): void {
    this.picked.set(quarter);
    this.openFirst();
  }

  /** Shows the employees of the first KPI that is not given out yet, else of the first one. */
  private openFirst(): void {
    const kpis = this.entries().flatMap((e) => (e.kpi ? [e.kpi] : []));
    const first = kpis.find((k) => !this.store.isDone(k, this.quarter())) ?? kpis[0];
    if (first && !kpis.some((k) => this.opened().has(k.kpiId))) {
      this.opened.update((set) => new Set(set).add(first.kpiId));
    }
  }

  protected toggle(id: string): void {
    this.opened.update((set) => {
      const next = new Set(set);
      return next.delete(id) ? next : next.add(id);
    });
  }

  protected kpiOf(rowId: string): EmployeeRevisionKpi | undefined {
    return this.store.revision()?.kpis.find((k) => k.kpiId === rowId.split('|')[0]);
  }

  protected suggestAll(): void {
    this.store.suggest(
      this.shown().flatMap((e) => (e.kpi ? [e.kpi] : [])),
      this.quarter(),
    );
  }

  protected edit(event: AdjustEdit): void {
    const kpi = this.kpiOf(event.row);
    if (!kpi) {
      return;
    }
    const value = fromInput(event.input.value, kpi.unit, 'trieu');
    const max = maxExceeded(value ?? null, kpi.unit);
    if (value === undefined || (value ?? 0) < 0 || max !== null) {
      const { overMax } = this.localization.targetPlan.formula;
      this.message.set({
        kind: 'error',
        text: max === null ? this.words.invalid : overMax.replace('{max}', `${max}`),
      });
      event.input.value = event.before;
      return;
    }
    this.message.set(null);
    this.store.set(kpi, this.quarter(), event.row.split('|')[1], value);
  }

  protected reason(revision: EmployeeRevision): string {
    return reasonText(revision, this.localization.targetPlan.version.reasons);
  }

  protected openFile(revision: EmployeeRevision): void {
    this.planApi
      .versionDocument(revision.versionId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (file) => openDocument(file, revision.document?.fileName ?? ''),
        error: () =>
          this.message.set({
            kind: 'error',
            text: this.localization.targetPlan.version.document.openFailed,
          }),
      });
  }

  protected confirm(): void {
    const revision = this.store.revision();
    const department = this.department();
    if (!revision || !department || !this.store.ready() || this.saving()) {
      return;
    }
    const text = this.localization.employeePlan.revision;
    this.saving.set(true);
    this.message.set(null);
    this.api
      .confirmRevision(department.id, revision.versionId, this.store.rows())
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          this.saving.set(false);
          const applied = result.status === 'APPLIED';
          if (applied) {
            const { confirmedCount } = result;
            this.store.revision.set({ ...revision, status: 'APPLIED', confirmedCount });
          } else {
            this.store.open(result, this.store.numbers());
          }
          this.message.set({
            kind: 'ok',
            text: applied ? text.appliedMessage : text.confirmedMessage,
          });
        },
        error: (error: unknown) => {
          this.saving.set(false);
          const body =
            error instanceof HttpErrorResponse
              ? (error.error as ApiResponse<unknown> | null)
              : null;
          this.message.set({
            kind: 'error',
            text: text.saveFailed.replace(
              '{message}',
              body?.message ?? (error as Error).message ?? '',
            ),
          });
        },
      });
  }

  protected go(path: (string | number)[]): void {
    void this.router.navigate(['/target-allocation', ...path]);
  }
}
