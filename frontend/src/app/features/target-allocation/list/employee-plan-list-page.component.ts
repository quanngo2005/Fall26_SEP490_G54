import { Component, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router } from '@angular/router';
import { switchMap } from 'rxjs';
import { ApiResponse } from '../../../core/api-response.model';
import { EmployeeService } from '../../../core/employee.service';
import { EmployeePlanDraftItem, EmployeePlanSummary } from '../../../core/employee-plan.models';
import { EmployeePlanService } from '../../../core/employee-plan.service';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import { EmployeePeriodDrawerComponent } from './employee-period-drawer.component';

/**
 * SCR-STRAT-05 year list (`/target-allocation`): one row per year of the DM's department with the BM's department
 * numbers and the DM's split for the employees. A row opens a drawer: progress, continue, saved versions (open, rename,
 * delete) and "delete the employee split draft", which keeps the BM numbers and is not offered once sent.
 */
@Component({
  selector: 'app-employee-plan-list-page',
  imports: [HeaderComponent, SidebarComponent, EmployeePeriodDrawerComponent],
  templateUrl: './employee-plan-list-page.component.html',
  styleUrls: [
    '../../../shared/ui/ui-controls.scss',
    '../../../shared/ui/workspace-page.scss',
    '../../target-setup/list/target-plan-list-page.component.scss',
    '../../target-setup/list/target-plan-list-drawer.scss',
  ],
})
export class EmployeePlanListPageComponent extends LocalizedComponent implements OnInit {
  private readonly api = inject(EmployeePlanService);
  private readonly employeeApi = inject(EmployeeService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  protected readonly noAccess = signal(false);
  protected readonly departmentId = signal<string | null>(null);
  protected readonly departmentName = signal('');
  protected readonly plans = signal<EmployeePlanSummary[]>([]);
  protected readonly selected = signal<EmployeePlanSummary | null>(null);
  protected readonly versions = signal<EmployeePlanDraftItem[]>([]);
  protected readonly renamingId = signal<string | null>(null);
  protected readonly renameText = signal('');
  protected readonly message = signal<{ kind: 'ok' | 'error'; text: string } | null>(null);
  /** Drill-down of a sent year: YEAR, then a quarter, then a month; the last one is on top. */
  protected readonly stack = signal<string[]>([]);
  protected readonly stackYear = signal<number | null>(null);
  /** Bumped after a save so every open drawer reloads its period. */
  protected readonly stackVersion = signal(0);

  ngOnInit(): void {
    this.load();
  }

  protected load(): void {
    this.loading.set(true);
    this.failed.set(false);
    this.noAccess.set(false);
    this.employeeApi
      .me()
      .pipe(
        switchMap((me) => {
          this.departmentId.set(me.departmentId);
          this.departmentName.set(me.departmentName);
          return this.api.list(me.departmentId);
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (plans) => {
          this.plans.set(plans);
          this.loading.set(false);
        },
        error: (error: unknown) => {
          this.noAccess.set(
            error instanceof HttpErrorResponse && (error.status === 403 || error.status === 404),
          );
          this.failed.set(true);
          this.loading.set(false);
        },
      });
  }

  private refresh(): void {
    const departmentId = this.departmentId();
    if (!departmentId) {
      return;
    }
    this.api
      .list(departmentId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (plans) => {
          this.plans.set(plans);
          const year = this.selected()?.year;
          this.selected.set(plans.find((p) => p.year === year) ?? null);
        },
        error: (error: HttpErrorResponse) => this.fail(error),
      });
  }

  /** A year the BM has not published for the department cannot be split yet. */
  protected canOpen(plan: EmployeePlanSummary): boolean {
    return plan.departmentStatus === 'ACTIVE' || plan.departmentStatus === 'CLOSED';
  }

  protected select(plan: EmployeePlanSummary): void {
    if (plan.status === 'SENT') {
      this.selected.set(null);
      this.stackYear.set(plan.year);
      this.stack.set(['YEAR']);
      return;
    }
    this.selected.set(plan);
    this.renamingId.set(null);
    this.message.set(null);
    this.loadVersions(plan.year);
  }

  protected openPeriod(code: string): void {
    this.stack.update((s) => [...s, code]);
  }

  /** Closes the top drawer of the drill-down (the year drawer closes the whole stack). */
  protected closePeriod(): void {
    this.stack.update((s) => s.slice(0, -1));
  }

  protected periodSaved(): void {
    this.stackVersion.update((v) => v + 1);
    this.refresh();
  }

  protected closeDrawer(): void {
    this.selected.set(null);
    this.renamingId.set(null);
  }

  private loadVersions(year: number): void {
    const departmentId = this.departmentId();
    this.versions.set([]);
    if (!departmentId) {
      return;
    }
    this.api
      .listDrafts(departmentId, year)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (versions) => this.versions.set(versions),
        error: (error: HttpErrorResponse) => this.fail(error),
      });
  }

  protected openPlan(year: number, versionId: string | null = null): void {
    void this.router.navigate(
      ['/target-allocation', year],
      versionId ? { queryParams: { version: versionId } } : {},
    );
  }

  protected startRename(version: EmployeePlanDraftItem): void {
    this.renamingId.set(version.id);
    this.renameText.set(version.name);
  }

  protected commitRename(): void {
    const id = this.renamingId();
    const name = this.renameText().trim();
    const year = this.selected()?.year;
    this.renamingId.set(null);
    if (!id || !name || year === undefined) {
      return;
    }
    this.api
      .updateDraft(id, { name })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => this.loadVersions(year),
        error: (error: HttpErrorResponse) => this.fail(error),
      });
  }

  protected removeVersion(version: EmployeePlanDraftItem): void {
    const year = this.selected()?.year;
    const text = this.localization.targetPlan.versions;
    if (year === undefined || !window.confirm(text.deleteConfirm.replace('{name}', version.name))) {
      return;
    }
    this.api
      .deleteDraft(version.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.message.set({ kind: 'ok', text: text.deleted });
          this.loadVersions(year);
          this.refresh();
        },
        error: (error: HttpErrorResponse) => this.fail(error),
      });
  }

  /** Deletes the employee split of the year (numbers, quarters, versions); the BM's department numbers stay. */
  protected deleteDraft(): void {
    const departmentId = this.departmentId();
    const year = this.selected()?.year;
    const text = this.localization.employeePlan.list;
    if (
      !departmentId ||
      year === undefined ||
      !window.confirm(text.deleteConfirm.replace('{year}', `${year}`))
    ) {
      return;
    }
    this.api
      .deleteYear(departmentId, year)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.closeDrawer();
          this.message.set({ kind: 'ok', text: text.deleted.replace('{year}', `${year}`) });
          this.refresh();
        },
        error: (error: HttpErrorResponse) => this.fail(error),
      });
  }

  protected stepState(done: number, total: number): string {
    return total > 0 && done >= total ? 'done' : done > 0 ? 'part' : '';
  }

  protected formatTime(iso: string | null): string {
    return iso
      ? new Date(iso).toLocaleString(undefined, { dateStyle: 'short', timeStyle: 'short' })
      : '—';
  }

  private fail(error: HttpErrorResponse): void {
    this.message.set({
      kind: 'error',
      text:
        (error.error as ApiResponse<unknown> | undefined)?.message ??
        this.localization.targetPlan.saveFailed,
    });
  }
}
