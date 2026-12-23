import { Component, computed, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { switchMap } from 'rxjs';
import { ActionIconComponent } from '../../../shared/ui';
import { ApiResponse } from '../../../core/api-response.model';
import { EmployeeService } from '../../../core/employee.service';
import { EmployeeRevision, EmployeeRevisionKpi } from '../../../core/employee-plan.models';
import { EmployeePlanService } from '../../../core/employee-plan.service';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import {
  fromInput,
  percentText,
  periodName,
  toInput,
  toShown,
  unitName,
} from '../../target-setup/plan/plan-number';

/**
 * DM re-split of a BM version waiting for the department (`/target-allocation/:year/revision`, contract "Employee
 * plan: re-split a BM version"): the department's changed numbers, then for each cumulative KPI the employees ×
 * changed quarters with current, achieved, % and the new number (prefilled in proportion to the current targets).
 * Every column must add up to the BM's new number before Confirm; the version takes effect once every changed
 * department confirmed. Money is shown in triệu đ.
 */
@Component({
  selector: 'app-employee-revision-page',
  imports: [HeaderComponent, SidebarComponent, ActionIconComponent],
  templateUrl: './employee-revision-page.component.html',
  styleUrls: [
    '../../../shared/ui/ui-controls.scss',
    '../../../shared/ui/workspace-page.scss',
    './employee-revision-page.component.scss',
    '../../target-setup/plan-buttons.scss',
  ],
})
export class EmployeeRevisionPageComponent extends LocalizedComponent implements OnInit {
  private readonly api = inject(EmployeePlanService);
  private readonly employeeApi = inject(EmployeeService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly year = Number(this.route.snapshot.paramMap.get('year'));
  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  protected readonly saving = signal(false);
  protected readonly departmentId = signal<string | null>(null);
  protected readonly revision = signal<EmployeeRevision | null>(null);
  /** New values by `kpiId|employeeId`, in the order of the KPI's quarters. */
  protected readonly values = signal<Record<string, number[]>>({});
  protected readonly message = signal<{ kind: 'ok' | 'error'; text: string } | null>(null);

  /** Per KPI and changed quarter: the typed total and whether it matches the new number. */
  protected readonly totals = computed(() => {
    const values = this.values();
    return Object.fromEntries(
      (this.revision()?.kpis ?? []).map((k) => [
        k.kpiId,
        k.quarters.map((q, i) => {
          const sum = k.employees.reduce(
            (s, e) => s + (values[this.key(k.kpiId, e.employeeId)]?.[i] ?? 0),
            0,
          );
          return { sum, ok: Math.abs(sum - q.newValue) < 1e-6 };
        }),
      ]),
    );
  });
  protected readonly allMatched = computed(() =>
    Object.values(this.totals()).every((t) => t.every((q) => q.ok)),
  );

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
          this.departmentId.set(me.departmentId);
          return this.api.getRevision(me.departmentId, this.year);
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (revision) => {
          this.setRevision(revision);
          this.loading.set(false);
        },
        error: () => {
          this.failed.set(true);
          this.loading.set(false);
        },
      });
  }

  protected key(kpiId: string, employeeId: string): string {
    return `${kpiId}|${employeeId}`;
  }

  protected value(kpiId: string, employeeId: string, i: number): number {
    return this.values()[this.key(kpiId, employeeId)]?.[i] ?? 0;
  }

  protected format(value: number | null, unit: string): string {
    return toShown(value, unit, 'trieu');
  }

  /** The full number, as it is typed. */
  protected raw(value: number | null, unit: string): string {
    return toInput(value, unit, 'trieu');
  }

  protected unitLabel(unit: string): string {
    return unitName(unit, 'trieu', this.localization.targetPlan);
  }

  protected percent(achieved: number, target: number): string {
    return percentText(target > 0 ? (achieved / target) * 100 : null);
  }

  protected period(code: string): string {
    return periodName(code, this.localization.targetPlan.col);
  }

  protected setValue(
    kpi: EmployeeRevisionKpi,
    employeeId: string,
    i: number,
    input: HTMLInputElement,
  ): void {
    const parsed = fromInput(input.value, kpi.unit, 'trieu');
    if (parsed === undefined) {
      this.message.set({ kind: 'error', text: this.localization.employeePlan.revision.invalid });
      input.value = this.raw(this.value(kpi.kpiId, employeeId, i), kpi.unit);
      return;
    }
    this.message.set(null);
    const key = this.key(kpi.kpiId, employeeId);
    this.values.update((all) => {
      const row = [...(all[key] ?? kpi.quarters.map(() => 0))];
      row[i] = parsed ?? 0;
      return { ...all, [key]: row };
    });
  }

  /** Back to the suggestion: the new number split in proportion to the current targets. */
  protected suggest(kpi: EmployeeRevisionKpi): void {
    this.values.update((all) => ({
      ...all,
      ...Object.fromEntries(
        kpi.employees.map((e) => [this.key(kpi.kpiId, e.employeeId), [...e.suggested]]),
      ),
    }));
  }

  protected confirm(): void {
    const revision = this.revision();
    const departmentId = this.departmentId();
    if (!revision || !departmentId || !this.allMatched()) {
      return;
    }
    const rows = revision.kpis.flatMap((k) =>
      k.employees.map((e) => ({
        kpiId: k.kpiId,
        employeeId: e.employeeId,
        values: k.quarters.map((_, i) => this.value(k.kpiId, e.employeeId, i)),
      })),
    );
    const text = this.localization.employeePlan.revision;
    this.saving.set(true);
    this.message.set(null);
    this.api
      .confirmRevision(departmentId, revision.versionId, rows)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          this.saving.set(false);
          if (result.status === 'APPLIED') {
            this.revision.set({
              ...revision,
              status: 'APPLIED',
              confirmedCount: result.confirmedCount,
            });
            this.message.set({ kind: 'ok', text: text.appliedMessage });
          } else {
            this.setRevision(result);
            this.message.set({ kind: 'ok', text: text.confirmedMessage });
          }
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

  protected backToList(): void {
    void this.router.navigate(['/target-allocation']);
  }

  private setRevision(revision: EmployeeRevision | null): void {
    this.revision.set(revision);
    this.values.set(
      Object.fromEntries(
        (revision?.kpis ?? []).flatMap((k) =>
          k.employees.map((e) => [
            this.key(k.kpiId, e.employeeId),
            [...(e.confirmed ?? e.suggested)],
          ]),
        ),
      ),
    );
  }
}
