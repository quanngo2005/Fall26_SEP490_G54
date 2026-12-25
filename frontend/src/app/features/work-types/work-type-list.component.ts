import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { catchError, debounceTime, EMPTY, finalize, forkJoin, of, Subject, switchMap } from 'rxjs';
import { AuthService } from '../../core/auth.service';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { JobPositionSummary } from '../../core/job-position.models';
import { JobPositionService } from '../../core/job-position.service';
import { FULL_ACCESS_PERMISSION, normalizePermission } from '../../core/organization.guard';
import {
  KpiOption,
  SortDirection,
  WorkTypeDetail,
  WorkTypeKpiDetail,
  WorkTypePosition,
  WorkTypeSortField,
  WorkTypeStatus,
  WorkTypeSummary,
} from '../../core/work-type.models';
import { WorkTypeService } from '../../core/work-type.service';
import { HeaderComponent, LayoutIconComponent, SidebarComponent } from '../../shared/layout';
import {
  SelectOption,
  StatusBadgeComponent,
  StatusBadgeTone,
  TablePaginationComponent,
  UiSelectComponent,
} from '../../shared/ui';
import { WorkTypeDetailDrawerComponent } from './work-type-detail-drawer.component';
import {
  WorkTypeCreatedResult,
  WorkTypeFormDialogComponent,
} from './work-type-form-dialog.component';
import { WorkTypeMultiplierPanelComponent } from './work-type-multiplier-panel.component';

export const UNASSIGNED_POSITION_TAB = '__UNASSIGNED__';

const MAX_VISIBLE_POSITIONS = 3;
const KEYWORD_DEBOUNCE_MS = 250;

/** SCR-CFG-02: work type list (create/edit/toggle for work-type:manage; read-only for BM/DM). */
@Component({
  selector: 'app-work-type-list',
  standalone: true,
  imports: [
    FormsModule,
    HeaderComponent,
    SidebarComponent,
    LayoutIconComponent,
    StatusBadgeComponent,
    TablePaginationComponent,
    UiSelectComponent,
    WorkTypeDetailDrawerComponent,
    WorkTypeMultiplierPanelComponent,
    WorkTypeFormDialogComponent,
  ],
  templateUrl: './work-type-list.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/workspace-page.scss',
    './work-type-list-page.scss',
    './work-type-list-page.part2.scss',
  ],
})
export class WorkTypeListComponent extends LocalizedComponent {
  private readonly api = inject(WorkTypeService);
  private readonly auth = inject(AuthService);
  private readonly positionsApi = inject(JobPositionService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly reload = new Subject<void>();
  private readonly keywordChanges = new Subject<string>();
  private toastTimer: ReturnType<typeof setTimeout> | null = null;

  protected readonly canManage = computed(() =>
    (this.auth.currentUser()?.permissions ?? []).some((permission) => {
      const code = normalizePermission(permission);
      return code === 'WORK_TYPE_MANAGE' || code === FULL_ACCESS_PERMISSION;
    }),
  );
  protected readonly canApprove = computed(() =>
    (this.auth.currentUser()?.permissions ?? []).some((permission) => {
      const code = normalizePermission(permission);
      return code === 'WORK_TYPE_APPROVE' || code === FULL_ACCESS_PERMISSION;
    }),
  );

  protected readonly multiplierQueueOpen = signal(false);
  protected readonly bannerDismissed = signal(false);
  protected readonly formOpen = signal(false);
  protected readonly editingTarget = signal<{
    workType: WorkTypeDetail;
    openWorksCount: number;
  } | null>(null);
  protected readonly highlightedId = signal<string | null>(null);
  protected readonly toastMessage = signal<{ tone: 'success' | 'error'; text: string } | null>(
    null,
  );

  protected readonly workTypes = signal<WorkTypeDetail[]>([]);
  protected readonly catalogForConflict = signal<WorkTypeDetail[]>([]);
  protected readonly totalCount = signal(0);
  protected readonly summary = signal<WorkTypeSummary>({
    totalCount: 0,
    activeCount: 0,
    unassignedCount: 0,
    filteredTotalCount: 0,
    filteredUnassignedCount: 0,
  });
  protected readonly positions = signal<JobPositionSummary[]>([]);
  protected readonly kpiOptions = signal<KpiOption[]>([]);

  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  protected readonly loadErrorStatus = signal<number | null>(null);
  protected readonly loadErrorTraceId = signal<string | null>(null);
  protected readonly selectedId = signal<string | null>(null);
  protected readonly unassignedOnly = signal(false);
  protected readonly selectedPositionId = signal<string>('');
  protected readonly selectedKpiId = signal<string>('');
  protected readonly filterKeyword = signal<string>('');
  protected readonly filterStatus = signal<WorkTypeStatus | ''>('ACTIVE');
  protected readonly sortBy = signal<WorkTypeSortField>('code');
  protected readonly sortDir = signal<SortDirection>('asc');
  protected readonly currentPage = signal(1);
  protected readonly currentPageSize = signal(20);

  protected readonly pageSizes = [10, 20, 50];
  protected keyword = '';
  protected status: WorkTypeStatus | '' = 'ACTIVE';
  protected kpiId = '';
  protected positionId = '';
  protected page = 1;
  protected pageSize = 20;

  protected readonly statusOptions = computed<SelectOption<WorkTypeStatus | ''>[]>(() => {
    const t = this.localization.workTypes;
    return [
      { value: '', label: t.statusAll },
      { value: 'ACTIVE', label: t.statusActive },
      { value: 'INACTIVE', label: t.statusInactive },
      { value: 'ARCHIVED', label: t.statusArchived },
    ];
  });

  protected readonly positionFilterOptions = computed<SelectOption[]>(() => {
    const t = this.localization.workTypes;
    const sorted = [...this.positions()].sort(
      (a, b) =>
        Number(b.workTypeCount > 0) - Number(a.workTypeCount > 0) ||
        b.workTypeCount - a.workTypeCount ||
        a.title.localeCompare(b.title),
    );
    return [
      { value: '', label: t.positionFilterAll },
      ...sorted.map((pos) => ({
        value: pos.id,
        label: pos.workTypeCount > 0 ? `${pos.title} (${pos.workTypeCount})` : pos.title,
      })),
    ];
  });

  protected readonly kpiFilterOptions = computed<SelectOption[]>(() => {
    const t = this.localization.workTypes;
    return [
      { value: '', label: t.kpiFilterAll },
      ...this.kpiOptions().map((kpi) => ({ value: kpi.id, label: `${kpi.code} · ${kpi.name}` })),
    ];
  });

  protected readonly subtitleBaseText = computed(() =>
    this.i18n.translate('workTypes.subtitleCountsBase', {
      total: this.summary().totalCount,
      active: this.summary().activeCount,
    }),
  );

  protected readonly subtitleUnassignedText = computed(() =>
    this.i18n.translate('workTypes.subtitleUnassignedLink', {
      unassigned: this.summary().unassignedCount,
    }),
  );

  protected readonly hasActiveFilters = computed(
    () =>
      this.filterKeyword().length > 0 ||
      this.filterStatus() !== 'ACTIVE' ||
      this.selectedPositionId() !== '' ||
      this.selectedKpiId() !== '' ||
      this.unassignedOnly() ||
      this.sortBy() !== 'code' ||
      this.sortDir() !== 'asc',
  );

  protected readonly selected = computed(
    () => this.workTypes().find((item) => item.id === this.selectedId()) ?? null,
  );
  protected readonly selectedIndex = computed(() => {
    const id = this.selectedId();
    return id ? this.workTypes().findIndex((item) => item.id === id) : -1;
  });
  protected readonly hasPrevSelected = computed(() => this.selectedIndex() > 0);
  protected readonly hasNextSelected = computed(() => {
    const idx = this.selectedIndex();
    return idx >= 0 && idx < this.workTypes().length - 1;
  });

  protected readonly isCatalogEmpty = computed(
    () => !this.loading() && !this.failed() && this.summary().totalCount === 0,
  );

  protected readonly formExistingWorkTypes = computed(() =>
    this.catalogForConflict().length > 0 ? this.catalogForConflict() : this.workTypes(),
  );

  protected totalPages(): number {
    return Math.max(1, Math.ceil(this.totalCount() / this.currentPageSize()));
  }

  constructor() {
    super();
    this.destroyRef.onDestroy(() => {
      if (this.toastTimer) clearTimeout(this.toastTimer);
    });
    this.loadLookups();
    this.keywordChanges
      .pipe(debounceTime(KEYWORD_DEBOUNCE_MS), takeUntilDestroyed(this.destroyRef))
      .subscribe((value) => {
        this.filterKeyword.set(value.trim());
        this.page = 1;
        this.currentPage.set(1);
        this.reload.next();
      });

    this.reload
      .pipe(
        switchMap(() => {
          this.loading.set(true);
          this.failed.set(false);
          this.loadErrorStatus.set(null);
          this.loadErrorTraceId.set(null);
          const statusFilter = this.filterStatus();
          return forkJoin({
            page: this.api.list({
              keyword: this.filterKeyword() || undefined,
              status: statusFilter || undefined,
              kpiDefinitionId: this.selectedKpiId() || undefined,
              jobPositionId: this.unassignedOnly()
                ? undefined
                : this.selectedPositionId() || undefined,
              unassignedOnly: this.unassignedOnly() ? true : undefined,
              sortBy: this.sortBy(),
              sortDir: this.sortDir(),
              page: this.currentPage(),
              pageSize: this.currentPageSize(),
            }),
            summary: this.api.summary(statusFilter).pipe(catchError(() => of(null))),
          }).pipe(
            catchError((err: unknown) => {
              this.failed.set(true);
              if (err instanceof HttpErrorResponse) {
                this.loadErrorStatus.set(err.status);
                const traceId = (err.error as { traceId?: unknown } | null)?.traceId;
                this.loadErrorTraceId.set(typeof traceId === 'string' && traceId ? traceId : null);
              }
              return EMPTY;
            }),
            finalize(() => this.loading.set(false)),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe(({ page, summary }) => {
        this.workTypes.set(page.items);
        this.totalCount.set(page.totalCount);
        if (summary) {
          this.summary.set(summary);
        } else if (
          !this.filterKeyword() &&
          !this.selectedKpiId() &&
          !this.selectedPositionId() &&
          !this.unassignedOnly()
        ) {
          this.summary.update((prev) => ({
            ...prev,
            totalCount: Math.max(prev.totalCount, page.totalCount),
            filteredTotalCount: page.totalCount,
          }));
        }
      });

    this.reload.next();
  }

  protected load(): void {
    this.reload.next();
  }

  protected onKeywordInput(value: string): void {
    this.keyword = value;
    this.keywordChanges.next(value);
  }

  protected onStatusFilter(value: WorkTypeStatus | ''): void {
    this.status = value;
    this.filterStatus.set(value);
    this.resetToFirstPageAndReload();
  }

  protected onKpiFilter(value: string): void {
    this.kpiId = value;
    this.selectedKpiId.set(value);
    this.resetToFirstPageAndReload();
  }

  protected onPositionFilter(value: string): void {
    this.positionId = value;
    this.selectedPositionId.set(value);
    if (value) this.unassignedOnly.set(false);
    this.resetToFirstPageAndReload();
  }

  protected selectTab(unassigned: boolean): void {
    this.unassignedOnly.set(unassigned);
    if (unassigned) {
      this.positionId = '';
      this.selectedPositionId.set('');
    }
    this.resetToFirstPageAndReload();
  }

  protected onPageSizeChange(size: number): void {
    this.pageSize = size;
    this.currentPageSize.set(size);
    this.resetToFirstPageAndReload();
  }

  protected clearKeyword(): void {
    this.keyword = '';
    this.filterKeyword.set('');
    this.resetToFirstPageAndReload();
  }

  protected clearFilter(): void {
    this.keyword = '';
    this.status = 'ACTIVE';
    this.kpiId = '';
    this.positionId = '';
    this.filterKeyword.set('');
    this.filterStatus.set('ACTIVE');
    this.selectedKpiId.set('');
    this.selectedPositionId.set('');
    this.unassignedOnly.set(false);
    this.sortBy.set('code');
    this.sortDir.set('asc');
    this.resetToFirstPageAndReload();
  }

  protected toggleSort(field: WorkTypeSortField): void {
    if (this.sortBy() === field) {
      this.sortDir.set(this.sortDir() === 'asc' ? 'desc' : 'asc');
    } else {
      this.sortBy.set(field);
      this.sortDir.set(field === 'openWorksCount' ? 'desc' : 'asc');
    }
    this.resetToFirstPageAndReload();
  }

  protected ariaSort(field: WorkTypeSortField): 'ascending' | 'descending' | 'none' {
    if (this.sortBy() !== field) return 'none';
    return this.sortDir() === 'asc' ? 'ascending' : 'descending';
  }

  protected sortArrow(field: WorkTypeSortField): string {
    if (this.sortBy() !== field) return '↕';
    return this.sortDir() === 'asc' ? '↑' : '↓';
  }

  protected goToPage(page: number): void {
    if (page < 1 || page > this.totalPages() || page === this.page) return;
    this.page = page;
    this.currentPage.set(page);
    this.reload.next();
  }

  protected itemPositions(workType: WorkTypeDetail): readonly WorkTypePosition[] {
    return workType.positions ?? [];
  }

  protected visiblePositions(workType: WorkTypeDetail): readonly WorkTypePosition[] {
    return this.itemPositions(workType).slice(0, MAX_VISIBLE_POSITIONS);
  }

  protected hiddenPositionCount(workType: WorkTypeDetail): number {
    return Math.max(0, this.itemPositions(workType).length - MAX_VISIBLE_POSITIONS);
  }

  protected allPositionNamesTooltip(workType: WorkTypeDetail): string {
    return this.i18n.translate('workTypes.morePositionsAria', {
      names: this.itemPositions(workType)
        .map((p) => p.title)
        .join(', '),
    });
  }

  protected assignedPositionNames(workType: WorkTypeDetail): readonly string[] {
    return this.itemPositions(workType).map((p) => p.title);
  }

  protected assignedPositionIds(workType: WorkTypeDetail): string[] {
    return this.itemPositions(workType).map((p) => p.id);
  }

  protected kpiRowTooltip(kpi: WorkTypeKpiDetail): string {
    return `${kpi.kpiCode} · ${kpi.kpiName} (×${kpi.multiplier})`;
  }

  protected openCount(workType: WorkTypeDetail): number | null {
    return workType.openWorksCount !== undefined ? workType.openWorksCount : null;
  }

  protected statusLabel(status: WorkTypeStatus): string {
    const t = this.localization.workTypes;
    return status === 'ACTIVE'
      ? t.statusActive
      : status === 'INACTIVE'
        ? t.statusInactive
        : t.statusArchived;
  }

  protected statusTone(status: WorkTypeStatus): StatusBadgeTone {
    if (status === 'ACTIVE') return 'success';
    return status === 'INACTIVE' ? 'warning' : 'neutral';
  }

  protected open(workType: WorkTypeDetail): void {
    this.selectedId.set(this.selectedId() === workType.id ? null : workType.id);
  }

  protected selectAdjacent(delta: -1 | 1): void {
    const next = this.workTypes()[this.selectedIndex() + delta];
    if (next) this.selectedId.set(next.id);
  }

  protected openCreate(): void {
    if (!this.canManage()) return;
    this.ensureConflictCatalog();
    this.editingTarget.set(null);
    this.formOpen.set(true);
  }

  protected openQuickEdit(workType: WorkTypeDetail, event: Event): void {
    event.stopPropagation();
    if (!this.canManage()) return;
    this.ensureConflictCatalog();
    this.editingTarget.set({ workType, openWorksCount: workType.openWorksCount ?? 0 });
    this.formOpen.set(true);
  }

  protected openEdit(event: { workType: WorkTypeDetail; openWorksCount: number }): void {
    if (!this.canManage()) return;
    this.ensureConflictCatalog();
    this.editingTarget.set(event);
    this.formOpen.set(true);
  }

  protected onCreated(result: WorkTypeCreatedResult): void {
    this.formOpen.set(false);
    this.editingTarget.set(null);
    this.highlightedId.set(result.workType.id);
    this.selectedId.set(result.workType.id);
    this.showToast(
      'success',
      this.i18n.translate('workTypes.createSuccess', { code: result.workType.code }),
    );
    this.reloadAfterMutation();
  }

  protected onUpdated(result: WorkTypeCreatedResult): void {
    this.formOpen.set(false);
    this.editingTarget.set(null);
    this.highlightedId.set(result.workType.id);
    this.selectedId.set(result.workType.id);
    this.showToast(
      'success',
      this.i18n.translate('workTypes.updateSuccess', { code: result.workType.code }),
    );
    this.reloadAfterMutation();
  }

  protected onStatusChanged(workType: WorkTypeDetail): void {
    this.showToast(
      'success',
      this.i18n.translate('workTypes.statusChangedSuccess', { code: workType.code }),
    );
    this.reloadAfterMutation();
  }

  protected onOpenExisting(id: string): void {
    this.formOpen.set(false);
    this.editingTarget.set(null);
    this.selectedId.set(id);
  }

  protected onForbidden(message: string): void {
    this.formOpen.set(false);
    this.editingTarget.set(null);
    this.showToast('error', message);
  }

  protected closeForm(): void {
    this.formOpen.set(false);
    this.editingTarget.set(null);
  }

  protected traceIdText(): string | null {
    const id = this.loadErrorTraceId();
    return id ? this.i18n.translate('workTypes.traceIdLabel', { traceId: id }) : null;
  }

  private resetToFirstPageAndReload(): void {
    this.page = 1;
    this.currentPage.set(1);
    this.reload.next();
  }

  private reloadAfterMutation(): void {
    this.catalogForConflict.set([]);
    this.load();
    this.loadLookups();
  }

  private showToast(tone: 'success' | 'error', text: string): void {
    if (this.toastTimer) clearTimeout(this.toastTimer);
    this.toastMessage.set({ tone, text });
    this.toastTimer = setTimeout(() => this.toastMessage.set(null), 5000);
  }

  private ensureConflictCatalog(): void {
    if (this.catalogForConflict().length > 0) return;
    this.api
      .list({ page: 1, pageSize: 100 })
      .pipe(
        catchError(() => of(null)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((res) => {
        if (res) this.catalogForConflict.set(res.items);
      });
  }

  private loadLookups(): void {
    this.api
      .kpis()
      .pipe(
        catchError(() => of([] as KpiOption[])),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((kpis) => this.kpiOptions.set(kpis));

    this.positionsApi
      .list({ status: 'ACTIVE', page: 1, pageSize: 100 })
      .pipe(
        catchError(() => of(null)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((res) => {
        if (res) this.positions.set(res.items);
      });
  }
}
