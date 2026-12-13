import { Component, computed, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router } from '@angular/router';
import { switchMap, throwError } from 'rxjs';
import { ApiResponse } from '../../../core/api-response.model';
import { DepartmentService } from '../../../core/department.service';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { TargetPlanDraftItem, YearPlanSummary } from '../../../core/target-plan.models';
import { TargetPlanService } from '../../../core/target-plan.service';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import { fetchAllPages } from '../../target-overview/target-overview.utils';
import { defaultPlanYear } from '../plan/plan-engine';
import { PlanCreateDialogComponent, YearOption } from './plan-create-dialog.component';

const NO_BRANCH = 'NO_BRANCH';
/** The create dialog offers the years with a plan plus this year and the next ones. */
const YEARS_AHEAD = 3;

/**
 * SCR-STRAT-04 plan list (`/target-setup`): one row per year of the branch. A row opens a drawer with the progress,
 * the saved versions (open, rename, delete) and "delete the year draft"; "Create plan" picks the year and KPI set.
 */
@Component({
  selector: 'app-target-plan-list-page',
  imports: [HeaderComponent, SidebarComponent, PlanCreateDialogComponent],
  templateUrl: './target-plan-list-page.component.html',
  styleUrls: [
    '../../../shared/ui/ui-controls.scss',
    '../../../shared/ui/workspace-page.scss',
    './target-plan-list-page.component.scss',
    './target-plan-list-drawer.scss',
  ],
})
export class TargetPlanListPageComponent extends LocalizedComponent implements OnInit {
  private readonly api = inject(TargetPlanService);
  private readonly departmentApi = inject(DepartmentService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  protected readonly noAccess = signal(false);
  protected readonly branchId = signal<string | null>(null);
  protected readonly plans = signal<YearPlanSummary[]>([]);
  protected readonly selected = signal<YearPlanSummary | null>(null);
  protected readonly versions = signal<TargetPlanDraftItem[]>([]);
  protected readonly renamingId = signal<string | null>(null);
  protected readonly renameText = signal('');
  protected readonly showCreate = signal(false);
  /** The year whose plans (published versions, the draft in progress) are dropped down under its row. */
  protected readonly expanded = signal<number | null>(null);
  protected readonly message = signal<{ kind: 'ok' | 'error'; text: string } | null>(null);

  /** Years with a plan (not selectable) plus this year and the next ones, oldest first. */
  protected readonly yearOptions = computed<YearOption[]>(() => {
    const thisYear = new Date().getFullYear();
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
    const target = defaultPlanYear(new Date());
    return (free.find((o) => o.year >= target) ?? free[0])?.year ?? target;
  });

  ngOnInit(): void {
    this.load();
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

  /** Reloads the rows and keeps the drawer on the same year when it is still listed. */
  private refresh(): void {
    const branchId = this.branchId();
    if (!branchId) {
      return;
    }
    this.api
      .list(branchId)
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

  protected toggle(year: number): void {
    this.expanded.update((open) => (open === year ? null : year));
  }

  // ---------------------------------------------------------------- drawer

  protected select(plan: YearPlanSummary): void {
    this.selected.set(plan);
    this.renamingId.set(null);
    this.message.set(null);
    this.loadVersions(plan.year);
  }

  protected closeDrawer(): void {
    this.selected.set(null);
    this.renamingId.set(null);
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
        next: (versions) => this.versions.set(versions),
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

  protected startRename(version: TargetPlanDraftItem): void {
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

  protected removeVersion(version: TargetPlanDraftItem): void {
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

  /** Deletes a draft year with its KPIs, numbers and versions after a confirm (DELETE year-plan). */
  protected deleteYear(): void {
    const branchId = this.branchId();
    const year = this.selected()?.year;
    const text = this.localization.targetPlan;
    if (
      !branchId ||
      year === undefined ||
      !window.confirm(text.deleteYearConfirm.replace('{year}', `${year}`))
    ) {
      return;
    }
    this.api
      .deleteYear(branchId, year)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.closeDrawer();
          this.message.set({ kind: 'ok', text: text.deleteYearDone.replace('{year}', `${year}`) });
          this.refresh();
        },
        error: (error: HttpErrorResponse) => this.fail(error),
      });
  }

  // ---------------------------------------------------------------- rows

  /** A new year opens on its setup wizard (KPIs per department, suggested numbers). */
  protected onCreated(year: number): void {
    this.showCreate.set(false);
    void this.router.navigate(['/target-setup', year], { queryParams: { wizard: 1 } });
  }

  /** 'done' when every KPI has it, 'part' when some do, '' when none (or no KPI). */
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
