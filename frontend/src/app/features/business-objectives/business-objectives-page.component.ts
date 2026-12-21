import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, DestroyRef, HostListener, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { AuthService } from '../../core/auth.service';
import {
  BusinessObjective,
  BusinessObjectiveDetail,
  BusinessObjectiveKpiItem,
  BusinessObjectiveStatus,
} from '../../core/business-objective.models';
import { BusinessObjectiveService } from '../../core/business-objective.service';
import { DepartmentSummary } from '../../core/department.models';
import { DepartmentService } from '../../core/department.service';
import { ObjectiveDialogComponent } from './objective-dialog.component';
import { KpiPickerComponent } from './kpi-picker.component';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { normalizePermission } from '../../core/organization.guard';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import {
  StatusBadgeComponent,
  StatusBadgeTone,
  TablePaginationComponent,
  UiSearchInputComponent,
  UiSelectComponent,
} from '../../shared/ui';

interface ObjectiveTreeRow {
  item: BusinessObjective;
  depth: number;
  directChildCount: number;
  hasChildren: boolean;
  parentMissingFromView: boolean;
  parentTone: number | null;
  childrenTone: number | null;
}

const TREE_TONE_COUNT = 6;

@Component({
  selector: 'app-business-objectives-page',
  standalone: true,
  imports: [
    ObjectiveDialogComponent,
    KpiPickerComponent,
    HeaderComponent,
    SidebarComponent,
    StatusBadgeComponent,
    TablePaginationComponent,
    UiSearchInputComponent,
    UiSelectComponent,
  ],
  templateUrl: './business-objectives-page.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/workspace-page.scss',
    '../../shared/ui/workspace-page.part2.scss',
    '../../shared/ui/drawer.scss',
    '../../shared/ui/modal.scss',
    './business-objectives-page.component.scss',
    './business-objectives-page.component.part2.scss',
    './business-objectives-page.component.part3.scss',
  ],
})
export class BusinessObjectivesPageComponent extends LocalizedComponent {
  private readonly api = inject(BusinessObjectiveService);
  private readonly departmentApi = inject(DepartmentService);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly items = signal<BusinessObjective[]>([]);
  private readonly catalog = signal<BusinessObjective[]>([]);
  protected readonly collapsed = signal<ReadonlySet<string>>(new Set());
  protected readonly branches = signal<DepartmentSummary[]>([]);

  private readonly objectiveMap = computed<ReadonlyMap<string, BusinessObjective>>(() => {
    const map = new Map<string, BusinessObjective>();
    for (const item of this.catalog()) map.set(item.id, item);
    for (const item of this.items()) map.set(item.id, item);
    return map;
  });

  protected readonly treeRows = computed<ObjectiveTreeRow[]>(() => {
    const list = this.items();
    const idSet = new Set(list.map((item) => item.id));
    const childrenMap = new Map<string, BusinessObjective[]>();
    const roots: BusinessObjective[] = [];
    for (const item of list) {
      if (item.parentObjectiveId && idSet.has(item.parentObjectiveId)) {
        const siblings = childrenMap.get(item.parentObjectiveId) ?? [];
        siblings.push(item);
        childrenMap.set(item.parentObjectiveId, siblings);
      } else {
        roots.push(item);
      }
    }
    const collapsed = this.collapsed();
    const visited = new Set<string>();
    const hidden = new Set<string>();
    const rows: ObjectiveTreeRow[] = [];
    const hideDescendants = (id: string): void => {
      for (const child of childrenMap.get(id) ?? []) {
        if (hidden.has(child.id)) continue;
        hidden.add(child.id);
        hideDescendants(child.id);
      }
    };
    let nextTone = 0;
    const allocateTone = (avoid: number | null): number => {
      let tone = nextTone++ % TREE_TONE_COUNT;
      if (avoid !== null && tone === avoid) {
        tone = nextTone++ % TREE_TONE_COUNT;
      }
      return tone;
    };
    const visit = (item: BusinessObjective, depth: number, parentTone: number | null): void => {
      if (visited.has(item.id)) return;
      visited.add(item.id);
      const children = childrenMap.get(item.id) ?? [];
      const parentMissingFromView = !!item.parentObjectiveId && !idSet.has(item.parentObjectiveId);
      const childrenTone = children.length > 0 ? allocateTone(parentTone) : null;
      rows.push({
        item,
        depth,
        directChildCount: children.length,
        hasChildren: children.length > 0,
        parentMissingFromView,
        parentTone,
        childrenTone,
      });
      if (collapsed.has(item.id)) {
        hideDescendants(item.id);
      } else {
        for (const child of children) visit(child, depth + 1, childrenTone);
      }
    };
    for (const root of roots) visit(root, 0, null);
    for (const item of list) {
      if (!visited.has(item.id) && !hidden.has(item.id)) visit(item, 0, null);
    }
    return rows;
  });
  protected readonly detail = signal<BusinessObjectiveDetail | null>(null);
  protected readonly loading = signal(false);
  protected readonly detailLoading = signal(false);
  protected readonly failed = signal(0);
  protected readonly detailFailed = signal(0);
  protected readonly selectedId = signal<string | null>(null);
  protected readonly notice = signal<
    | 'deleted'
    | 'unlinked'
    | 'kpiInUse'
    | 'conflict'
    | 'notFound'
    | 'actionError'
    | 'created'
    | 'updatedNotice'
    | 'stateChanged'
    | 'linkedNotice'
    | ''
  >('');
  protected readonly traceId = signal('');
  protected readonly dialog = signal<'delete' | 'blocked' | 'unlink' | null>(null);
  protected readonly selectedKpi = signal<BusinessObjectiveKpiItem | null>(null);
  protected readonly saving = signal(false);
  protected formOpen = false;
  protected editing = false;
  protected pickerOpen = false;
  protected formSaved(objective: BusinessObjective): void {
    this.formOpen = false;
    this.notice.set(this.editing ? 'updatedNotice' : 'created');
    this.load();
    this.open(objective.id);
  }
  protected formStateChanged(): void {
    this.formOpen = false;
    this.notice.set('stateChanged');
    const id = this.selectedId();
    if (id) this.open(id);
    this.load();
  }
  protected pickerClosed(changed: boolean): void {
    this.pickerOpen = false;
    if (changed) {
      this.notice.set('linkedNotice');
      const id = this.selectedId();
      if (id) this.open(id);
    }
  }
  protected keyword = '';
  protected status: BusinessObjectiveStatus | '' = '';
  protected branchId = '';
  protected page = 1;
  protected pageSize = 10;
  private requestId = 0;
  private detailRequestId = 0;

  constructor() {
    super();
    this.departmentApi
      .list({ levelType: 'BRANCH', status: 'ACTIVE', pageSize: 100 })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => this.branches.set(result.items.filter((d) => d.code !== 'HQ')),
        error: () => this.branches.set([]),
      });
    this.load();
  }
  protected get canManage(): boolean {
    return this.hasPermission('OBJECTIVE_MANAGE');
  }
  protected get canManageKpi(): boolean {
    return this.canManage;
  }
  private hasPermission(expected: string): boolean {
    return (this.auth.currentUser()?.permissions ?? []).some((permission) =>
      ['FULL_ACCESS', expected].includes(normalizePermission(permission)),
    );
  }
  protected get branchOptions() {
    const t = this.localization.businessObjectives;
    return [
      { value: '', label: t.branchAll },
      ...this.branches().map((branch) => ({ value: branch.id, label: branch.name })),
    ];
  }
  protected branchLabel(branchName?: string | null): string {
    return branchName || this.localization.businessObjectives.branchHqShort;
  }
  protected get statusOptions() {
    const t = this.localization.businessObjectives;
    return [
      { value: '', label: t.statusAll },
      { value: 'ACTIVE', label: t.statusActive },
      { value: 'DRAFT', label: t.statusDraft },
      { value: 'CLOSED', label: t.statusClosed },
      { value: 'CANCELLED', label: t.statusCancelled },
    ];
  }
  protected statusLabel(status: BusinessObjectiveStatus): string {
    const t = this.localization.businessObjectives;
    return {
      ACTIVE: t.statusActive,
      DRAFT: t.statusDraft,
      CLOSED: t.statusClosed,
      CANCELLED: t.statusCancelled,
    }[status];
  }
  protected tone(status: BusinessObjectiveStatus): StatusBadgeTone {
    return { ACTIVE: 'success', DRAFT: 'neutral', CLOSED: 'warning', CANCELLED: 'danger' }[
      status
    ] as StatusBadgeTone;
  }
  protected get locked(): boolean {
    return ['CLOSED', 'CANCELLED'].includes(this.detail()?.objective.status ?? '');
  }
  protected get usageTotal(): number {
    const u = this.detail()?.usage;
    return u ? u.kpiCount + u.targetCount + u.campaignCount + u.childObjectiveCount : 0;
  }
  protected parent(id: string | null): string {
    return this.parentOf(id)?.code ?? this.localization.businessObjectives.none;
  }
  protected parentOf(id: string | null): BusinessObjective | null {
    return id ? (this.objectiveMap().get(id) ?? null) : null;
  }
  protected childrenOf(id: string): BusinessObjective[] {
    const children: BusinessObjective[] = [];
    for (const item of this.objectiveMap().values()) {
      if (item.parentObjectiveId === id) children.push(item);
    }
    return children;
  }
  protected isCollapsed(id: string): boolean {
    return this.collapsed().has(id);
  }
  protected toggleExpand(id: string, event: Event): void {
    event.stopPropagation();
    const next = new Set(this.collapsed());
    if (next.has(id)) next.delete(id);
    else next.add(id);
    this.collapsed.set(next);
    const total = this.treeRows().length;
    if (total > 0 && (this.page - 1) * this.pageSize >= total) {
      this.page = Math.max(1, Math.ceil(total / this.pageSize));
    }
  }
  protected toggleExpandLabel(item: BusinessObjective): string {
    return this.i18n.translate(
      this.isCollapsed(item.id) ? 'businessObjectives.expand' : 'businessObjectives.collapse',
      { name: item.name },
    );
  }
  protected onBranchHookClick(row: ObjectiveTreeRow, event: Event): void {
    const targetId = row.hasChildren
      ? row.item.id
      : !row.parentMissingFromView
        ? row.item.parentObjectiveId
        : null;
    if (targetId) this.toggleExpand(targetId, event);
    else event.stopPropagation();
  }
  protected branchToggleExpanded(row: ObjectiveTreeRow): boolean | null {
    const targetId = row.hasChildren
      ? row.item.id
      : !row.parentMissingFromView
        ? row.item.parentObjectiveId
        : null;
    return targetId ? !this.isCollapsed(targetId) : null;
  }
  protected branchToggleLabel(row: ObjectiveTreeRow): string {
    const target = row.hasChildren ? row.item : this.parentOf(row.item.parentObjectiveId);
    return target ? this.toggleExpandLabel(target) : '';
  }
  protected childCountLabel(count: number): string {
    return this.i18n.translate('businessObjectives.childCountBadge', { count });
  }
  protected hasParent(id: string | null): boolean {
    return !!this.parentOf(id);
  }
  protected get isErrorNotice(): boolean {
    return ['kpiInUse', 'conflict', 'notFound', 'actionError'].includes(this.notice());
  }
  protected formatPeriodDate(iso: string): string {
    const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(iso.trim());
    const date = match ? new Date(Number(match[1]), Number(match[2]) - 1, Number(match[3])) : iso;
    return this.i18n.formatDate(date, this.i18n.currentFormatConfig().date);
  }
  protected formatTimestamp(value: string): string {
    return this.i18n.formatDate(value, this.i18n.currentFormatConfig().dateTime);
  }
  @HostListener('document:keydown.escape')
  protected onEscape(): void {
    if (this.formOpen || this.pickerOpen) return;
    if (this.dialog()) {
      if (!this.saving()) this.dialog.set(null);
      return;
    }
    if (this.selectedId()) this.close();
  }
  protected get visibleRows(): ObjectiveTreeRow[] {
    return this.treeRows().slice((this.page - 1) * this.pageSize, this.page * this.pageSize);
  }
  protected get totalRowCount(): number {
    return this.treeRows().length;
  }
  protected load(): void {
    const request = ++this.requestId;
    const trimmedKeyword = this.keyword.trim();
    const isUnfiltered = !trimmedKeyword && !this.status && !this.branchId;
    this.loading.set(true);
    this.failed.set(0);
    this.api
      .list({ keyword: trimmedKeyword, status: this.status, branchId: this.branchId })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (items) => {
          if (request !== this.requestId) return;
          if (isUnfiltered) this.catalog.set(items);
          this.items.set(items);
          this.loading.set(false);
        },
        error: (error: unknown) => {
          if (request !== this.requestId) return;
          this.failed.set(error instanceof HttpErrorResponse ? error.status || -1 : -1);
          this.loading.set(false);
        },
      });
  }
  protected filter(): void {
    this.page = 1;
    this.load();
  }
  protected selectStatus(value: string): void {
    this.status = value as BusinessObjectiveStatus | '';
    this.filter();
  }
  protected selectBranch(value: string): void {
    this.branchId = value;
    this.filter();
  }
  protected toggleRow(id: string): void {
    if (this.selectedId() === id) {
      this.close();
      return;
    }
    this.open(id);
  }
  protected open(id: string): void {
    this.selectedId.set(id);
    this.detail.set(null);
    this.detailLoading.set(true);
    this.detailFailed.set(0);
    const request = ++this.detailRequestId;
    this.api
      .detail(id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (detail) => {
          if (request !== this.detailRequestId) return;
          this.detail.set(detail);
          this.detailLoading.set(false);
        },
        error: (error: unknown) => {
          if (request !== this.detailRequestId) return;
          this.detailLoading.set(false);
          if (error instanceof HttpErrorResponse && error.status === 404) {
            this.close();
            this.notice.set('notFound');
            this.load();
          } else {
            this.detailFailed.set(error instanceof HttpErrorResponse ? error.status || -1 : -1);
          }
        },
      });
  }
  protected close(): void {
    ++this.detailRequestId;
    this.selectedId.set(null);
    this.detail.set(null);
    this.dialog.set(null);
  }
  protected askDelete(): void {
    this.dialog.set(this.usageTotal ? 'blocked' : 'delete');
  }
  protected askUnlink(kpi: BusinessObjectiveKpiItem): void {
    this.selectedKpi.set(kpi);
    this.dialog.set('unlink');
  }
  protected confirm(): void {
    const id = this.selectedId();
    const action = this.dialog();
    const kpi = this.selectedKpi();
    if (!id || this.saving() || (action !== 'delete' && action !== 'unlink')) return;
    this.saving.set(true);
    const operation =
      action === 'delete'
        ? this.api.remove(id)
        : kpi
          ? this.api.removeKpi(id, kpi.kpiDefinitionId)
          : null;
    if (!operation) {
      this.saving.set(false);
      return;
    }
    operation.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.saving.set(false);
        this.dialog.set(null);
        this.notice.set(action === 'delete' ? 'deleted' : 'unlinked');
        if (action === 'delete') {
          this.close();
          this.load();
        } else this.open(id);
      },
      error: (error: unknown) => {
        this.saving.set(false);
        this.dialog.set(null);
        if (
          error instanceof HttpErrorResponse &&
          error.status === 409 &&
          error.error?.errorCode === 'BUSINESS_OBJECTIVE_IN_USE'
        ) {
          this.traceId.set(error.error.traceId ?? '');
          this.notice.set('conflict');
          this.open(id);
        } else if (
          error instanceof HttpErrorResponse &&
          error.status === 409 &&
          error.error?.errorCode === 'OBJECTIVE_KPI_IN_USE_BY_RUNNING_CAMPAIGN'
        ) {
          this.notice.set('kpiInUse');
          this.open(id);
        } else if (error instanceof HttpErrorResponse && error.status === 404) {
          this.close();
          this.notice.set('notFound');
          this.load();
        } else this.notice.set('actionError');
      },
    });
  }
}
