import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { catchError, EMPTY, finalize, forkJoin, map, of, Subject, switchMap } from 'rxjs';
import { AuthService } from '../../core/auth.service';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { JobPositionSummary } from '../../core/job-position.models';
import { JobPositionService } from '../../core/job-position.service';
import { FULL_ACCESS_PERMISSION, normalizePermission } from '../../core/organization.guard';
import { KpiOption, WorkTypeDetail, WorkTypeStatus } from '../../core/work-type.models';
import { WorkTypeService } from '../../core/work-type.service';
import { OPEN_WORK_STATUSES } from '../../core/work.models';
import { WorkService } from '../../core/work.service';
import { HeaderComponent, LayoutIconComponent, SidebarComponent } from '../../shared/layout';
import {
  SelectOption,
  StatusBadgeComponent,
  StatusBadgeTone,
  TablePaginationComponent,
  UiSelectComponent,
} from '../../shared/ui';
import { WorkTypeDetailDrawerComponent } from './work-type-detail-drawer.component';
import { WorkTypeMultiplierPanelComponent } from './work-type-multiplier-panel.component';
import {
  WorkTypeCreatedResult,
  WorkTypeFormDialogComponent,
} from './work-type-form-dialog.component';

export const UNASSIGNED_POSITION_TAB = '__UNASSIGNED__';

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
  ],
})
export class WorkTypeListComponent extends LocalizedComponent {
  private readonly api = inject(WorkTypeService);
  private readonly auth = inject(AuthService);
  private readonly positionsApi = inject(JobPositionService);
  private readonly worksApi = inject(WorkService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly reload = new Subject<void>();
  private toastTimer: ReturnType<typeof setTimeout> | null = null;

  protected readonly unassignedTabId = UNASSIGNED_POSITION_TAB;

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

  protected readonly formOpen = signal(false);
  protected readonly editingTarget = signal<{
    workType: WorkTypeDetail;
    openWorksCount: number;
  } | null>(null);
  protected readonly highlightedId = signal<string | null>(null);
  protected readonly toastMessage = signal<{ tone: 'success' | 'error'; text: string } | null>(
    null,
  );

  protected readonly allWorkTypes = signal<WorkTypeDetail[]>([]);
  protected readonly positions = signal<JobPositionSummary[]>([]);
  protected readonly positionWorkTypeIds = signal<Record<string, readonly string[]>>({});
  protected readonly workTypePositionNames = signal<Record<string, readonly string[]>>({});
  protected readonly kpiOptions = signal<KpiOption[]>([]);
  protected readonly openWorkCounts = signal<Record<string, number>>({});

  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  protected readonly loadErrorStatus = signal<number | null>(null);
  protected readonly loadErrorTraceId = signal<string | null>(null);
  protected readonly selectedId = signal<string | null>(null);
  protected readonly selectedPositionId = signal<string>('');
  protected readonly selectedKpiId = signal<string>('');
  protected readonly filterKeyword = signal<string>('');
  protected readonly filterStatus = signal<WorkTypeStatus | ''>('ACTIVE');
  protected readonly currentPage = signal(1);
  protected readonly currentPageSize = signal(20);

  protected readonly pageSizes = [10, 20, 50];
  protected keyword = '';
  protected status: WorkTypeStatus | '' = 'ACTIVE';
  protected kpiId = '';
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

  protected readonly kpiFilterOptions = computed<SelectOption[]>(() => {
    const t = this.localization.workTypes;
    return [
      { value: '', label: t.kpiFilterAll },
      ...this.kpiOptions().map((kpi) => ({ value: kpi.id, label: `${kpi.code} · ${kpi.name}` })),
    ];
  });

  protected readonly activeCount = computed(
    () => this.allWorkTypes().filter((item) => item.status === 'ACTIVE').length,
  );
  protected readonly unassignedCount = computed(
    () =>
      this.allWorkTypes().filter(
        (item) => (this.workTypePositionNames()[item.id]?.length ?? 0) === 0,
      ).length,
  );
  protected readonly subtitleText = computed(() =>
    this.i18n.translate('workTypes.subtitleCounts', {
      total: this.allWorkTypes().length,
      active: this.activeCount(),
      unassigned: this.unassignedCount(),
    }),
  );

  protected readonly filteredWorkTypes = computed(() => {
    const keyword = this.filterKeyword().toLowerCase();
    const status = this.filterStatus();
    const posId = this.selectedPositionId();
    const kpiId = this.selectedKpiId();
    const posWorkIds =
      posId && posId !== UNASSIGNED_POSITION_TAB
        ? new Set(this.positionWorkTypeIds()[posId] ?? [])
        : null;

    return this.allWorkTypes().filter((item) => {
      if (status && item.status !== status) return false;
      if (posId === UNASSIGNED_POSITION_TAB) {
        if ((this.workTypePositionNames()[item.id]?.length ?? 0) > 0) return false;
      } else if (posWorkIds && !posWorkIds.has(item.id)) {
        return false;
      }
      if (kpiId && !item.kpis.some((k) => k.kpiDefinitionId === kpiId)) return false;
      if (keyword) {
        const matchCode = item.code.toLowerCase().includes(keyword);
        const matchName = item.name.toLowerCase().includes(keyword);
        const matchDesc = item.description?.toLowerCase().includes(keyword) ?? false;
        const matchProduct = item.productCode?.toLowerCase().includes(keyword) ?? false;
        if (!matchCode && !matchName && !matchDesc && !matchProduct) return false;
      }
      return true;
    });
  });

  protected readonly totalCount = computed(() => this.filteredWorkTypes().length);
  protected readonly workTypes = computed(() => {
    const start = (this.currentPage() - 1) * this.currentPageSize();
    return this.filteredWorkTypes().slice(start, start + this.currentPageSize());
  });
  protected readonly selected = computed(
    () => this.allWorkTypes().find((item) => item.id === this.selectedId()) ?? null,
  );

  protected totalPages(): number {
    return Math.max(1, Math.ceil(this.totalCount() / this.currentPageSize()));
  }

  constructor() {
    super();
    this.loadLookups();
    this.reload
      .pipe(
        switchMap(() => {
          this.loading.set(true);
          this.failed.set(false);
          this.loadErrorStatus.set(null);
          this.loadErrorTraceId.set(null);
          return this.api.list({ page: 1, pageSize: 100 }).pipe(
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
      .subscribe((result) => {
        this.allWorkTypes.set(result.items);
        this.loadOpenCounts(result.items);
      });
    this.reload.next();
  }

  protected load(): void {
    this.reload.next();
  }

  protected applyFilter(): void {
    this.page = 1;
    this.currentPage.set(1);
    this.currentPageSize.set(this.pageSize);
    this.filterKeyword.set(this.keyword.trim());
    this.filterStatus.set(this.status);
    this.selectedKpiId.set(this.kpiId);
  }

  protected onStatusFilter(value: WorkTypeStatus | ''): void {
    this.status = value;
    this.applyFilter();
  }

  protected onKpiFilter(value: string): void {
    this.kpiId = value;
    this.applyFilter();
  }

  protected onPageSizeChange(size: number): void {
    this.pageSize = size;
    this.applyFilter();
  }

  protected clearKeyword(): void {
    this.keyword = '';
    this.applyFilter();
  }

  protected selectPositionTab(positionId: string): void {
    this.selectedPositionId.set(positionId);
    this.page = 1;
    this.currentPage.set(1);
  }

  protected clearFilter(): void {
    this.keyword = '';
    this.status = 'ACTIVE';
    this.kpiId = '';
    this.selectedPositionId.set('');
    this.applyFilter();
  }

  protected goToPage(page: number): void {
    if (page < 1 || page > this.totalPages() || page === this.page) return;
    this.page = page;
    this.currentPage.set(page);
  }

  protected positionCount(position: JobPositionSummary): number {
    const mapped = this.positionWorkTypeIds()[position.id];
    return mapped ? mapped.length : position.workTypeCount;
  }

  protected assignedPositionNames(workTypeId: string): readonly string[] {
    return this.workTypePositionNames()[workTypeId] ?? [];
  }

  protected assignedPositionIds(workTypeId: string): string[] {
    const mapByPos = this.positionWorkTypeIds();
    return Object.entries(mapByPos)
      .filter(([, wtIds]) => wtIds.includes(workTypeId))
      .map(([posId]) => posId);
  }

  protected kpiTooltip(workType: WorkTypeDetail): string {
    return workType.kpis.map((k) => `${k.kpiCode} · ${k.kpiName}`).join('\n');
  }

  protected openCount(workTypeId: string): number | null {
    const count = this.openWorkCounts()[workTypeId];
    return count !== undefined ? count : null;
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

  protected openCreate(): void {
    if (!this.canManage()) return;
    this.editingTarget.set(null);
    this.formOpen.set(true);
  }

  protected openEdit(event: { workType: WorkTypeDetail; openWorksCount: number }): void {
    if (!this.canManage()) return;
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
    this.load();
    this.loadLookups();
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
    this.load();
    this.loadLookups();
  }

  protected onStatusChanged(workType: WorkTypeDetail): void {
    this.showToast(
      'success',
      this.i18n.translate('workTypes.statusChangedSuccess', { code: workType.code }),
    );
    this.load();
    this.loadLookups();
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

  private showToast(tone: 'success' | 'error', text: string): void {
    if (this.toastTimer) clearTimeout(this.toastTimer);
    this.toastMessage.set({ tone, text });
    this.toastTimer = setTimeout(() => this.toastMessage.set(null), 5000);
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
        switchMap((res) => {
          this.positions.set(res.items);
          if (res.items.length === 0) return of([]);
          return forkJoin(
            res.items.map((pos) =>
              this.positionsApi.workTypes(pos.id).pipe(
                map((wts) => ({ pos, wts })),
                catchError(() => of({ pos, wts: [] })),
              ),
            ),
          );
        }),
        catchError(() => of([])),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((entries) => {
        const byPos: Record<string, string[]> = {};
        const byWt: Record<string, string[]> = {};
        for (const { pos, wts } of entries) {
          byPos[pos.id] = wts.map((w) => w.id);
          for (const wt of wts) {
            const list = byWt[wt.id] ?? (byWt[wt.id] = []);
            if (!list.includes(pos.title)) list.push(pos.title);
          }
        }
        this.positionWorkTypeIds.set(byPos);
        this.workTypePositionNames.set(byWt);
      });
  }

  private loadOpenCounts(items: readonly WorkTypeDetail[]): void {
    if (items.length === 0) return;
    forkJoin(
      items.map((wt) =>
        this.worksApi
          .list({ workTypeId: wt.id, status: OPEN_WORK_STATUSES, page: 1, pageSize: 1 })
          .pipe(
            map((res) => [wt.id, res.totalCount] as const),
            catchError(() => of(null)),
          ),
      ),
    )
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((pairs) => {
        const next: Record<string, number> = {};
        for (const pair of pairs) {
          if (pair) next[pair[0]] = pair[1];
        }
        this.openWorkCounts.set(next);
      });
  }
}
