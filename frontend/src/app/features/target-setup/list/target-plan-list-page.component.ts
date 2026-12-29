import { Component, computed, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router } from '@angular/router';
import { switchMap, throwError } from 'rxjs';
import { BusinessDateService } from '../../../core/business-date.service';
import { ApiResponse } from '../../../core/api-response.model';
import { DepartmentService } from '../../../core/department.service';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import {
  PlanVersion,
  TargetPlanDraftItem,
  YearPlanSummary,
} from '../../../core/target-plan.models';
import { TargetPlanService } from '../../../core/target-plan.service';
import { NotificationService } from '../../../core/notification.service';
import { TargetChangeService } from '../../../core/target-change.service';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import { ActionIconComponent } from '../../../shared/ui';
import { fetchAllPages } from '../../../core/period.utils';
import { defaultPlanYear } from '../plan/plan-engine';
import { PlanCompletionComponent } from './plan-completion.component';
import { hasResults, isYearInEffect, planSections } from './plan-list.utils';
import { PlanCreateDialogComponent, YearOption } from './plan-create-dialog.component';
import { PlanTabsComponent } from '../requests/plan-tabs.component';

const NO_BRANCH = 'NO_BRANCH';
/** The create dialog offers the years with a plan plus this year and the next ones. */
const YEARS_AHEAD = 3;

/**
 * SCR-STRAT-04 plan list (`/target-setup`): one row per year of the branch, the current year in
 * its own section.
 * The arrow next to the year (or the row) opens rows under it: progress, published versions, saved versions (open,
 * rename, delete) and "delete the year draft"; "Create plan" picks the year and the head-office file.
 */
@Component({
  selector: 'app-target-plan-list-page',
  imports: [
    HeaderComponent,
    SidebarComponent,
    PlanCompletionComponent,
    PlanCreateDialogComponent,
    PlanTabsComponent,
    ActionIconComponent,
  ],
  templateUrl: './target-plan-list-page.component.html',
  styleUrls: [
    '../../../shared/ui/ui-controls.scss',
    '../../../shared/ui/workspace-page.scss',
    './plan-list.scss',
    '../plan-buttons.scss',
  ],
})
export class TargetPlanListPageComponent extends LocalizedComponent implements OnInit {
  private readonly api = inject(TargetPlanService);
  private readonly date = inject(BusinessDateService);
  private readonly changes = inject(TargetChangeService);
  private readonly departmentApi = inject(DepartmentService);
  private readonly router = inject(Router);
  private readonly notifications = inject(NotificationService);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  protected readonly noAccess = signal(false);
  protected readonly branchId = signal<string | null>(null);
  protected readonly plans = signal<YearPlanSummary[]>([]);
  protected readonly sections = computed(() => planSections(this.plans(), this.date.today()));
  /** Requests of the departments nobody answered yet. */
  protected readonly waiting = signal<number | null>(null);
  protected readonly versionTone: Record<PlanVersion['status'], string | null> = {
    DRAFT: 'draft',
    PENDING_DM: 'draft',
    APPLIED: 'live',
    SUPERSEDED: null,
  };
  protected readonly handoverTone = { NONE: null, PENDING: 'draft', DONE: 'done' } as const;
  protected readonly versions = signal<TargetPlanDraftItem[]>([]);
  protected readonly showCreate = signal(false);
  /** The year whose panel is open under its row. */
  protected readonly expanded = signal<number | null>(null);
  protected readonly message = signal<{ kind: 'ok' | 'error'; text: string } | null>(null);

  /** Years with a plan (not selectable) plus this year and the next ones, oldest first. */
  protected readonly yearOptions = computed<YearOption[]>(() => {
    const thisYear = this.date.today().getFullYear();
    const byYear = new Map(this.plans().map((p) => [p.year, p.status]));
    const years = new Set([...byYear.keys()]);
    for (let i = 0; i <= YEARS_AHEAD; i++) {
      years.add(thisYear + i);
    }
    return [...years]
      .sort((a, b) => a - b)
      .map((year) => ({ year, status: byYear.get(year) ?? null }));
  });

  /** The plan year of today when it is free, else the first free year after it. */
  protected readonly createYear = computed(() => {
    const free = this.yearOptions().filter((o) => o.status === null);
    const target = defaultPlanYear(this.date.today());
    return (free.find((o) => o.year >= target) ?? free[0])?.year ?? target;
  });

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
    fetchAllPages((page, pageSize) => this.departmentApi.list({ page, pageSize }))
      .pipe(
        switchMap((departments) => {
          const branchId = departments.find((d) => d.levelType === 'BRANCH')?.id ?? null;
          this.branchId.set(branchId);
          return branchId ? this.api.list(branchId) : throwError(() => new Error(NO_BRANCH));
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (plans) => {
          this.plans.set(plans);
          this.loading.set(false);
          this.countRequests();
        },
        error: (error: unknown) => {
          this.noAccess.set(
            (error instanceof Error && error.message === NO_BRANCH) ||
              (error instanceof HttpErrorResponse &&
                (error.status === 403 || error.status === 404)),
          );
          this.failed.set(true);
          this.loading.set(false);
        },
      });
  }

  private refresh(): void {
    const branchId = this.branchId();
    if (!branchId) {
      return;
    }
    this.api
      .list(branchId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (plans) => this.plans.set(plans),
        error: (error: HttpErrorResponse) => this.fail(error),
      });
    this.countRequests();
  }

  /** The count next to the tab; the page works without it. */
  private countRequests(): void {
    this.changes
      .received(this.branchId()!)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (requests) => this.waiting.set(requests.filter((r) => r.status === 'PENDING').length),
        error: () => this.waiting.set(null),
      });
  }

  // ---------------------------------------------------------------- panel

  protected toggle(year: number): void {
    const open = this.expanded() !== year;
    this.expanded.set(open ? year : null);
    this.message.set(null);
    if (open) {
      this.loadVersions(year);
    }
  }

  private loadVersions(year: number): void {
    const branchId = this.branchId();
    this.versions.set([]);
    if (!branchId) {
      return;
    }
    this.api
      .listDrafts(branchId, year)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (versions) => {
          // a slow answer must not fill the panel of another year opened meanwhile
          if (this.expanded() === year) {
            this.versions.set(versions);
          }
        },
        error: (error: HttpErrorResponse) => this.fail(error),
      });
  }

  protected openPlan(year: number, versionId: string | null = null): void {
    void this.router.navigate(
      ['/target-setup', year],
      versionId ? { queryParams: { version: versionId } } : {},
    );
  }

  /** Opening a version rewrites the plan on the server: numbers not saved as a version are lost. */
  protected openVersion(year: number, version: TargetPlanDraftItem): void {
    const text = this.localization.targetPlan.versions.openConfirm;
    if (window.confirm(text.replace('{name}', version.name).replace('{year}', `${year}`))) {
      this.openPlan(year, version.id);
    }
  }

  /** Saves the name typed in the cell. An empty name, or one the server refuses, goes back to the old one. */
  protected rename(version: TargetPlanDraftItem, input: HTMLInputElement): void {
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

  protected removeVersion(year: number, version: TargetPlanDraftItem): void {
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

  /** Deletes a draft year with its KPIs, numbers and versions after a confirm (DELETE year-plan). */
  protected deleteYear(year: number): void {
    const branchId = this.branchId();
    const text = this.localization.targetPlan;
    if (!branchId || !window.confirm(text.deleteYearConfirm.replace('{year}', `${year}`))) {
      return;
    }
    this.api
      .deleteYear(branchId, year)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.expanded.set(null);
          this.message.set({ kind: 'ok', text: text.deleteYearDone.replace('{year}', `${year}`) });
          this.refresh();
        },
        error: (error: HttpErrorResponse) => this.fail(error),
      });
  }

  // ---------------------------------------------------------------- rows

  /** A new year opens on its plan, where the KPIs are given to the departments. */
  protected onCreated(year: number): void {
    this.showCreate.set(false);
    void this.router.navigate(['/target-setup', year]);
  }

  /** 'done' when every KPI has it, 'part' when some do, '' when none (or no KPI). */
  protected stepState(done: number, total: number): string {
    return total > 0 && done >= total ? 'done' : done > 0 ? 'part' : '';
  }

  protected hasResults(plan: YearPlanSummary): boolean {
    return hasResults(plan.year, plan.status !== 'DRAFT', this.date.today());
  }

  protected inEffect(plan: YearPlanSummary): boolean {
    return isYearInEffect(plan.year, plan.status === 'ACTIVE', this.date.today());
  }

  protected tone(plan: YearPlanSummary): string | null {
    if (this.inEffect(plan)) {
      return 'live';
    }
    return { DRAFT: 'draft', ACTIVE: 'done', CLOSED: null }[plan.status];
  }

  /** Whether the departments have their numbers; PENDING while a version waits for the department managers. */
  protected handover(plan: YearPlanSummary): 'NONE' | 'PENDING' | 'DONE' {
    if (plan.status === 'DRAFT') {
      return 'NONE';
    }
    return plan.versions?.some((v) => v.status === 'PENDING_DM') ? 'PENDING' : 'DONE';
  }

  /** The version in effect first, then the newest. */
  protected publishedVersions(plan: YearPlanSummary): PlanVersion[] {
    const applied = (v: PlanVersion) => Number(v.status === 'APPLIED');
    return [...(plan.versions ?? [])].sort(
      (a, b) => applied(b) - applied(a) || b.number - a.number,
    );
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
