import { Component, computed, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router } from '@angular/router';
import { switchMap } from 'rxjs';
import { BusinessDateService } from '../../../core/business-date.service';
import { ApiResponse } from '../../../core/api-response.model';
import { EmployeeService } from '../../../core/employee.service';
import {
  EmployeePlanDraftItem,
  EmployeePlanRevisionSummary,
  EmployeePlanSummary,
} from '../../../core/employee-plan.models';
import { EmployeePlanService } from '../../../core/employee-plan.service';
import { NotificationService } from '../../../core/notification.service';
import { ActionIconComponent } from '../../../shared/ui';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import { PlanCompletionComponent } from '../../target-setup/list/plan-completion.component';
import { reasonText } from '../../target-setup/plan/version-reason';
import { hasResults, isYearInEffect, planSections } from '../../target-setup/list/plan-list.utils';

/**
 * SCR-STRAT-05 year list (`/target-allocation`): one row per year of the DM's department with the BM's department
 * numbers and the DM's split for the employees, the current year in its own section. The arrow next to the year (or the row) opens
 * rows under it: progress, the split sent to the employees, saved versions (open, rename in the cell, delete) and "delete the
 * employee split draft", which keeps the BM numbers and is not offered once sent. A BM version
 * waiting for the department shows a banner opening its re-split (`/target-allocation/:year/revision`).
 */
@Component({
  selector: 'app-employee-plan-list-page',
  imports: [HeaderComponent, SidebarComponent, PlanCompletionComponent, ActionIconComponent],
  templateUrl: './employee-plan-list-page.component.html',
  styleUrls: [
    '../../../shared/ui/ui-controls.scss',
    '../../../shared/ui/workspace-page.scss',
    '../../target-setup/list/plan-list.scss',
    './employee-plan-list-page.component.scss',
    '../../target-setup/plan-buttons.scss',
  ],
})
export class EmployeePlanListPageComponent extends LocalizedComponent implements OnInit {
  private readonly api = inject(EmployeePlanService);
  private readonly date = inject(BusinessDateService);
  private readonly employeeApi = inject(EmployeeService);
  private readonly router = inject(Router);
  private readonly notifications = inject(NotificationService);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  protected readonly noAccess = signal(false);
  protected readonly departmentId = signal<string | null>(null);
  protected readonly departmentName = signal('');
  protected readonly plans = signal<EmployeePlanSummary[]>([]);
  protected readonly sections = computed(() => planSections(this.plans(), this.date.today()));
  protected readonly handoverTone = { NONE: null, DRAFT: 'draft', SENT: 'done' } as const;
  /** The year whose versions are open under its row. */
  protected readonly expanded = signal<number | null>(null);
  protected readonly versions = signal<EmployeePlanDraftItem[]>([]);
  protected readonly message = signal<{ kind: 'ok' | 'error'; text: string } | null>(null);

  protected reason(revision: EmployeePlanRevisionSummary): string {
    return reasonText(revision, this.localization.targetPlan.version.reasons);
  }

  ngOnInit(): void {
    this.load();
    this.notifications.targetChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.refresh());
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

  /** Opens the re-split of the BM version waiting for the department. */
  protected openRevision(year: number): void {
    void this.router.navigate(['/target-allocation', year, 'revision']);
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
        next: (plans) => this.plans.set(plans),
        error: (error: HttpErrorResponse) => this.fail(error),
      });
  }

  /** A year the BM has not published for the department cannot be split yet. */
  protected canOpen(plan: EmployeePlanSummary): boolean {
    return plan.departmentStatus === 'ACTIVE' || plan.departmentStatus === 'CLOSED';
  }

  protected hasResults(plan: EmployeePlanSummary): boolean {
    return hasResults(plan.year, this.canOpen(plan), this.date.today());
  }

  protected inEffect(plan: EmployeePlanSummary): boolean {
    return isYearInEffect(plan.year, plan.departmentStatus === 'ACTIVE', this.date.today());
  }

  protected tone(plan: EmployeePlanSummary): string | null {
    if (this.inEffect(plan)) {
      return 'live';
    }
    return plan.departmentStatus === 'ACTIVE' ? 'done' : null;
  }

  protected toggle(year: number): void {
    const open = this.expanded() !== year;
    this.expanded.set(open ? year : null);
    this.message.set(null);
    if (open) {
      this.loadVersions(year);
    }
  }

  /** A sent year is followed on its tracking page. */
  protected openTracking(year: number): void {
    void this.router.navigate(['/target-allocation', year, 'YEAR']);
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
        next: (versions) => {
          // a slow answer must not fill the rows of another year opened meanwhile
          if (this.expanded() === year) {
            this.versions.set(versions);
          }
        },
        error: (error: HttpErrorResponse) => this.fail(error),
      });
  }

  protected openPlan(year: number, versionId: string | null = null): void {
    void this.router.navigate(
      ['/target-allocation', year],
      versionId ? { queryParams: { version: versionId } } : {},
    );
  }

  /** Saves the name typed in the cell. An empty name, or one the server refuses, goes back to the old one. */
  protected rename(version: EmployeePlanDraftItem, input: HTMLInputElement): void {
    const name = input.value.trim();
    if (!name || name === version.name) {
      input.value = version.name;
      return;
    }
    this.api
      .updateDraft(version.id, { name })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (saved) =>
          this.versions.update((rows) => rows.map((row) => (row.id === saved.id ? saved : row))),
        error: (error: HttpErrorResponse) => {
          input.value = version.name;
          this.fail(error);
        },
      });
  }

  protected removeVersion(year: number, version: EmployeePlanDraftItem): void {
    const text = this.localization.targetPlan.versions;
    if (!window.confirm(text.deleteConfirm.replace('{name}', version.name))) {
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
  protected deleteDraft(year: number): void {
    const departmentId = this.departmentId();
    const text = this.localization.employeePlan.list;
    if (!departmentId || !window.confirm(text.deleteConfirm.replace('{year}', `${year}`))) {
      return;
    }
    this.api
      .deleteYear(departmentId, year)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.expanded.set(null);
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
      ? new Date(iso).toLocaleString(this.i18n.currentLanguage() === 'en' ? 'en-GB' : 'vi-VN', {
          dateStyle: 'short',
          timeStyle: 'short',
        })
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
