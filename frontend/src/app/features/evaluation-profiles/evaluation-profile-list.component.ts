import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { catchError, EMPTY, finalize, Subject, switchMap } from 'rxjs';
import { AuthService } from '../../core/auth.service';
import { BulkSubmitCandidate } from '../../core/batch-submit.models';
import { canManageEvaluationProfiles } from '../../core/evaluation-profile-permissions';
import {
  EvaluationProfileListItem,
  EvaluationProfileStatus,
} from '../../core/evaluation-profile.models';
import { EvaluationProfileService } from '../../core/evaluation-profile.service';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { HeaderComponent, LayoutIconComponent, SidebarComponent } from '../../shared/layout';
import {
  BulkSubmitBarComponent,
  SelectOption,
  StatusBadgeComponent,
  StatusBadgeTone,
  TablePaginationComponent,
  UiSelectComponent,
} from '../../shared/ui';
import { serverMessage } from '../campaigns/campaign.utils';
import { EvaluationProfileFormDialogComponent } from './evaluation-profile-form-dialog.component';
import { evaluationPeriodLabel, parseDate } from './evaluation-profile-period';
import { evaluationStatusLabel } from './evaluation-profile-status';

/** SCR-CFG-01: evaluation profile list for the system admin, branch manager and department manager. */
@Component({
  selector: 'app-evaluation-profile-list',
  standalone: true,
  imports: [
    FormsModule,
    HeaderComponent,
    SidebarComponent,
    LayoutIconComponent,
    BulkSubmitBarComponent,
    StatusBadgeComponent,
    TablePaginationComponent,
    UiSelectComponent,
    EvaluationProfileFormDialogComponent,
  ],
  templateUrl: './evaluation-profile-list.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/workspace-page.scss',
    './evaluation-profile-list.component.scss',
  ],
})
export class EvaluationProfileListComponent extends LocalizedComponent {
  private readonly api = inject(EvaluationProfileService);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly reload = new Subject<void>();

  protected readonly canManage = computed(() =>
    canManageEvaluationProfiles(this.auth.currentUser()?.permissions),
  );
  protected readonly formOpen = signal(false);
  protected readonly formProfileId = signal<string | null>(null);
  protected readonly submittingId = signal<string | null>(null);
  protected readonly bulkSubmitting = signal(false);
  protected readonly selectedIds = signal<ReadonlySet<string>>(new Set());
  protected readonly actionNotice = signal<{ tone: 'success' | 'error'; text: string } | null>(
    null,
  );

  protected readonly allProfiles = signal<EvaluationProfileListItem[]>([]);
  protected readonly loading = signal(true);
  protected readonly failed = signal(false);

  protected readonly filterKeyword = signal('');
  protected readonly filterPosition = signal('');
  protected readonly filterPeriod = signal('');
  protected readonly filterStatus = signal<EvaluationProfileStatus | ''>('');
  protected readonly currentPage = signal(1);
  protected readonly currentPageSize = signal(20);

  protected readonly pageSizes = [10, 20, 50];
  protected keyword = '';
  protected position = '';
  protected period = '';
  protected status: EvaluationProfileStatus | '' = '';
  protected pageSize = 20;

  protected readonly statuses: readonly EvaluationProfileStatus[] = [
    'DRAFT',
    'PENDING_APPROVAL',
    'REJECTED',
    'ACTIVE',
    'INACTIVE',
    'ARCHIVED',
  ];

  protected readonly positionOptions = computed(() => {
    const byId = new Map<string, string>();
    for (const item of this.allProfiles()) byId.set(item.jobPositionId, item.jobPositionTitle);
    return [...byId].map(([id, title]) => ({ id, title }));
  });

  protected readonly positionSelectOptions = computed<SelectOption[]>(() => [
    { value: '', label: this.localization.evaluationProfiles.positionAll },
    ...this.positionOptions().map((pos) => ({ value: pos.id, label: pos.title })),
  ]);

  protected readonly periodOptions = computed(() => [
    ...new Set(this.allProfiles().map((item) => this.periodLabel(item))),
  ]);

  protected readonly periodSelectOptions = computed<SelectOption[]>(() => [
    { value: '', label: this.localization.evaluationProfiles.periodAll },
    ...this.periodOptions().map((label) => ({ value: label, label })),
  ]);

  protected readonly statusSelectOptions = computed<SelectOption<EvaluationProfileStatus | ''>[]>(
    () => [
      { value: '', label: this.localization.evaluationProfiles.statusAll },
      ...this.statuses.map((item) => ({ value: item, label: this.statusLabel(item) })),
    ],
  );

  protected readonly pendingProfiles = computed(() =>
    this.allProfiles().filter((item) => item.status === 'PENDING_APPROVAL'),
  );

  protected readonly subtitleText = computed(() => {
    const positions = this.positionOptions();
    return this.i18n.translate('evaluationProfiles.subtitleCounts', {
      count: positions.length,
      names: positions.map((p) => p.title).join(', '),
    });
  });

  protected readonly pendingBannerText = computed(() => {
    const first = this.pendingProfiles()[0];
    return first
      ? this.i18n.translate('evaluationProfiles.bannerTitle', {
          profile: first.name,
          period: this.periodLabel(first),
        })
      : '';
  });

  protected readonly filteredProfiles = computed(() => {
    const keyword = this.filterKeyword().toLowerCase();
    const position = this.filterPosition();
    const period = this.filterPeriod();
    const status = this.filterStatus();
    const priority: Record<EvaluationProfileStatus, number> = {
      DRAFT: 0,
      REJECTED: 1,
      PENDING_APPROVAL: 2,
      ACTIVE: 3,
      INACTIVE: 4,
      ARCHIVED: 5,
    };
    return this.allProfiles()
      .filter((item) => {
        if (position && item.jobPositionId !== position) return false;
        if (period && this.periodLabel(item) !== period) return false;
        if (status && item.status !== status) return false;
        if (
          keyword &&
          !item.name.toLowerCase().includes(keyword) &&
          !item.code.toLowerCase().includes(keyword)
        )
          return false;
        return true;
      })
      .sort((a, b) => priority[a.status] - priority[b.status]);
  });

  protected readonly totalCount = computed(() => this.filteredProfiles().length);
  protected readonly profiles = computed(() => {
    const start = (this.currentPage() - 1) * this.currentPageSize();
    return this.filteredProfiles().slice(start, start + this.currentPageSize());
  });
  protected readonly totalPages = computed(() =>
    Math.max(1, Math.ceil(this.totalCount() / this.currentPageSize())),
  );
  protected readonly eligibleOnPage = computed(() =>
    this.profiles().filter((item) => this.canSelectRow(item)),
  );
  protected readonly allEligibleSelected = computed(() => {
    const eligible = this.eligibleOnPage();
    const picked = this.selectedIds();
    return eligible.length > 0 && eligible.every((item) => picked.has(item.id));
  });
  protected readonly someEligibleSelected = computed(() => {
    const eligible = this.eligibleOnPage();
    const picked = this.selectedIds();
    return !this.allEligibleSelected() && eligible.some((item) => picked.has(item.id));
  });
  protected readonly selectedCandidates = computed<BulkSubmitCandidate[]>(() => {
    const picked = this.selectedIds();
    return this.profiles()
      .filter((item) => picked.has(item.id))
      .map((item) => ({
        id: item.id,
        code: `${item.code} v${item.version}`,
        name: item.name,
        meta: `${item.jobPositionTitle} · ${this.periodLabel(item)}`,
      }));
  });

  constructor() {
    super();
    this.reload
      .pipe(
        switchMap(() => {
          this.loading.set(true);
          this.failed.set(false);
          return this.api.list({ page: 1, pageSize: 100 }).pipe(
            catchError(() => {
              this.failed.set(true);
              return EMPTY;
            }),
            finalize(() => this.loading.set(false)),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((result) => {
        this.allProfiles.set(result.items);
        this.pruneSelection();
      });
    this.reload.next();
  }

  protected load(): void {
    this.reload.next();
  }

  protected applyFilter(): void {
    this.currentPage.set(1);
    this.currentPageSize.set(this.pageSize);
    this.filterKeyword.set(this.keyword.trim());
    this.filterPosition.set(this.position);
    this.filterPeriod.set(this.period);
    this.filterStatus.set(this.status);
    this.clearSelection();
  }

  protected onPositionFilter(value: string): void {
    this.position = value;
    this.applyFilter();
  }

  protected onPeriodFilter(value: string): void {
    this.period = value;
    this.applyFilter();
  }

  protected onStatusFilter(value: EvaluationProfileStatus | ''): void {
    this.status = value;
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

  protected clearFilter(): void {
    this.keyword = '';
    this.position = '';
    this.period = '';
    this.status = '';
    this.applyFilter();
  }

  protected goToPage(page: number): void {
    if (page < 1 || page > this.totalPages() || page === this.currentPage()) return;
    this.currentPage.set(page);
    this.clearSelection();
  }

  protected periodLabel(item: EvaluationProfileListItem): string {
    return evaluationPeriodLabel(
      item.effectiveFrom,
      item.effectiveTo,
      (value) => this.i18n.formatDate(value, 'DD/MM/YYYY'),
      this.localization.evaluationProfiles.openEnded,
    );
  }

  /** SCR-CFG-01-D1: the whole row opens the profile detail. */
  protected openDetail(item: EvaluationProfileListItem): void {
    void this.router.navigate(['/evaluation-profiles/detail'], { state: { profileId: item.id } });
  }

  /** The row button views an approved or locked profile and edits any other. */
  protected openRowAction(item: EvaluationProfileListItem): void {
    if (this.isViewOnly(item)) this.openDetail(item);
    else this.openForm(item.id);
  }

  /** SCR-CFG-01-M1: `null` creates a profile, an id edits that profile. */
  protected openForm(profileId: string | null): void {
    if (!this.canManage()) return;
    this.formProfileId.set(profileId);
    this.formOpen.set(true);
  }

  protected closeForm(): void {
    this.formOpen.set(false);
  }

  protected onSaved(result?: { submitted: boolean; submitError?: string }): void {
    this.formOpen.set(false);
    if (result?.submitError) {
      this.actionNotice.set({ tone: 'error', text: result.submitError });
    } else if (result?.submitted) {
      this.actionNotice.set({
        tone: 'success',
        text: this.localization.evaluationProfiles.submitSuccess,
      });
    }
    this.load();
  }

  /** A profile whose effective period has ended, or that is archived, is read-only. */
  protected isLocked(item: EvaluationProfileListItem): boolean {
    if (item.status === 'ARCHIVED') return true;
    if (!item.effectiveTo) return false;
    return parseDate(item.effectiveTo).getTime() < this.startOfTodayUtc();
  }

  /** An approved profile (ACTIVE, or INACTIVE once replaced) and any locked profile can only be viewed. */
  protected isViewOnly(item: EvaluationProfileListItem): boolean {
    return (
      !this.canManage() ||
      item.status === 'PENDING_APPROVAL' ||
      item.status === 'ACTIVE' ||
      item.status === 'INACTIVE' ||
      this.isLocked(item)
    );
  }

  protected canSubmitRow(item: EvaluationProfileListItem): boolean {
    return (
      this.canManage() &&
      !this.isLocked(item) &&
      (item.status === 'DRAFT' || item.status === 'REJECTED')
    );
  }

  protected canSelectRow(item: EvaluationProfileListItem): boolean {
    return this.canSubmitRow(item) && Math.abs(item.totalWeightPercent - 100) < 0.0001;
  }

  protected rowCheckboxTitle(item: EvaluationProfileListItem): string {
    const t = this.localization.evaluationProfiles;
    if (this.isLocked(item)) return t.bulkIneligibleLocked;
    if (item.status !== 'DRAFT' && item.status !== 'REJECTED') return t.bulkIneligibleStatus;
    if (Math.abs(item.totalWeightPercent - 100) >= 0.0001) return t.bulkIneligibleWeight;
    return this.i18n.translate('evaluationProfiles.bulkSelectRow', { name: item.name });
  }

  protected isRowSelected(item: EvaluationProfileListItem): boolean {
    return this.selectedIds().has(item.id);
  }

  protected toggleRowSelection(item: EvaluationProfileListItem): void {
    if (!this.canSelectRow(item) || this.bulkSubmitting()) return;
    this.selectedIds.update((current) => {
      const next = new Set(current);
      if (next.has(item.id)) next.delete(item.id);
      else next.add(item.id);
      return next;
    });
  }

  protected toggleSelectAllPage(): void {
    if (this.bulkSubmitting()) return;
    const eligible = this.eligibleOnPage();
    if (eligible.length === 0) return;
    if (this.allEligibleSelected()) {
      this.clearSelection();
      return;
    }
    this.selectedIds.set(new Set(eligible.map((item) => item.id)));
  }

  protected clearSelection(): void {
    if (this.selectedIds().size > 0) this.selectedIds.set(new Set());
  }

  protected submitSelectedBatch(): void {
    const ids = [...this.selectedIds()];
    if (ids.length === 0 || this.bulkSubmitting()) return;
    this.bulkSubmitting.set(true);
    this.actionNotice.set(null);
    this.api
      .submitBatch(ids)
      .pipe(
        finalize(() => this.bulkSubmitting.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (result) => {
          if (result.failedCount === 0) {
            this.clearSelection();
            this.actionNotice.set({
              tone: 'success',
              text: this.i18n.translate('evaluationProfiles.bulkSuccess', {
                count: result.succeededCount,
              }),
            });
            this.load();
            return;
          }
          this.selectedIds.set(new Set(result.failed.map((f) => f.id)));
          const reasons = result.failed.map((f) => `${f.code ?? f.id}: ${f.message}`).join('; ');
          const msgKey =
            result.succeededCount > 0
              ? 'evaluationProfiles.bulkPartial'
              : 'evaluationProfiles.bulkAllFailed';
          this.actionNotice.set({
            tone: 'error',
            text: this.i18n.translate(msgKey, {
              succeeded: result.succeededCount,
              failed: result.failedCount,
              reasons,
            }),
          });
          if (result.succeededCount > 0) this.load();
        },
        error: (error: unknown) => {
          this.actionNotice.set({
            tone: 'error',
            text: serverMessage(error) ?? this.localization.evaluationProfiles.submitError,
          });
        },
      });
  }

  private pruneSelection(): void {
    const current = this.selectedIds();
    if (current.size === 0) return;
    const eligibleIds = new Set(
      this.profiles()
        .filter((item) => this.canSelectRow(item))
        .map((item) => item.id),
    );
    const pruned = new Set([...current].filter((id) => eligibleIds.has(id)));
    if (pruned.size !== current.size) this.selectedIds.set(pruned);
  }

  protected submitForApproval(item: EvaluationProfileListItem): void {
    if (!this.canSubmitRow(item) || this.submittingId()) return;
    this.submittingId.set(item.id);
    this.actionNotice.set(null);
    this.api
      .submitForApproval(item.id)
      .pipe(
        finalize(() => this.submittingId.set(null)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: () => {
          this.actionNotice.set({
            tone: 'success',
            text: this.localization.evaluationProfiles.submitSuccess,
          });
          this.load();
        },
        error: (error: unknown) => {
          this.actionNotice.set({
            tone: 'error',
            text: serverMessage(error) ?? this.localization.evaluationProfiles.submitError,
          });
        },
      });
  }

  protected statusLabel(status: EvaluationProfileStatus): string {
    return evaluationStatusLabel(this.localization.evaluationProfiles, status);
  }

  protected statusTone(status: EvaluationProfileStatus): StatusBadgeTone {
    switch (status) {
      case 'ACTIVE':
        return 'success';
      case 'PENDING_APPROVAL':
        return 'warning';
      case 'REJECTED':
        return 'danger';
      default:
        return 'neutral';
    }
  }

  protected weightText(value: number): string {
    return `${this.i18n.formatNumber(value)}%`;
  }

  private startOfTodayUtc(): number {
    const now = new Date();
    return Date.UTC(now.getFullYear(), now.getMonth(), now.getDate());
  }
}
