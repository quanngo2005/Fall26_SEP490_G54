import { Component, computed, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { catchError, debounceTime, EMPTY, finalize, Subject, switchMap } from 'rxjs';
import {
  CampaignDetail,
  CampaignListOverview,
  CampaignObjective,
  CampaignOverviewMetrics,
  CampaignStatus,
  CampaignSummary,
} from '../../core/campaign.models';
import { CampaignService } from '../../core/campaign.service';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { LayoutIconComponent } from '../../shared/layout/layout-icon.component';
import { AppDatePipe } from '../../shared/pipes';
import {
  SelectOption,
  TablePaginationComponent,
  UiSearchInputComponent,
  UiSelectComponent,
} from '../../shared/ui';
import { CampaignCreateModalComponent } from './campaign-create-modal.component';
import {
  CAMPAIGN_STATUS_ICON,
  CampaignStatusBadgeComponent,
} from './campaign-status-badge.component';
import {
  CampaignPeriod,
  daysBetween,
  fillTemplate,
  handledText,
  kpiFigures,
  periodRange,
} from './campaign.utils';

type StatusTab = CampaignStatus | '';

interface TabDefinition {
  status: StatusTab;
  count: keyof CampaignOverviewMetrics;
  icon: string;
}

const PAGE_SIZE = 10;
const SEARCH_DEBOUNCE_MS = 300;

@Component({
  selector: 'app-campaign-list',
  imports: [
    FormsModule,
    RouterLink,
    HeaderComponent,
    SidebarComponent,
    CampaignCreateModalComponent,
    AppDatePipe,
    LayoutIconComponent,
    CampaignStatusBadgeComponent,
    TablePaginationComponent,
    UiSearchInputComponent,
    UiSelectComponent,
  ],
  templateUrl: './campaign-list.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/workspace-page.scss',
    '../../shared/ui/workspace-page.part2.scss',
    './campaign-cards.scss',
    './campaign-list.component.scss',
  ],
})
export class CampaignListComponent extends LocalizedComponent {
  private readonly api = inject(CampaignService);
  private readonly router = inject(Router);
  private readonly reload = new Subject<void>();
  private readonly searched = new Subject<void>();

  protected readonly pageSize = PAGE_SIZE;
  protected readonly tabs: readonly TabDefinition[] = [
    { status: '', count: 'totalCampaigns', icon: 'dashboard' },
    { status: 'PLANNED', count: 'plannedCampaigns', icon: CAMPAIGN_STATUS_ICON.PLANNED },
    { status: 'RUNNING', count: 'runningCampaigns', icon: CAMPAIGN_STATUS_ICON.RUNNING },
    { status: 'COMPLETED', count: 'completedCampaigns', icon: CAMPAIGN_STATUS_ICON.COMPLETED },
  ];
  protected readonly overview = signal<CampaignListOverview | null>(null);
  protected readonly objectives = signal<CampaignObjective[]>([]);
  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  protected readonly createOpen = signal(false);
  protected readonly notice = signal<string | null>(null);

  protected status: StatusTab = '';
  protected search = '';
  protected objectiveId = '';
  protected workTypeId = '';
  protected departmentId = '';
  protected period: CampaignPeriod = '';
  protected from = '';
  protected to = '';
  protected page = 1;

  protected readonly totalCount = computed(() => this.overview()?.campaigns.totalCount ?? 0);

  /** Each filter, with "all" as the first option. */
  protected readonly objectiveOptions = computed(() =>
    this.options(this.localization.campaign.allObjectives, this.objectives()),
  );
  protected readonly productOptions = computed(() =>
    this.options(this.localization.campaign.allProducts, this.overview()?.workTypeOptions),
  );
  protected readonly departmentOptions = computed(() =>
    this.options(this.localization.campaign.allDepartments, this.overview()?.departmentOptions),
  );
  /** A caller who reads one department sees neither the department filter nor its column. */
  protected readonly manyDepartments = computed(() => this.departmentOptions().length > 1);
  protected readonly timeOptions = computed<SelectOption<CampaignPeriod>[]>(() => {
    const text = this.localization.campaign.periods;
    return [
      { value: '', label: text.all },
      { value: 'month', label: text.month },
      { value: 'quarter', label: text.quarter },
      { value: 'year', label: text.year },
      { value: 'custom', label: text.custom },
    ];
  });

  constructor() {
    super();
    const destroyRef = inject(DestroyRef);
    this.reload
      .pipe(
        switchMap(() => {
          this.loading.set(true);
          this.failed.set(false);
          return this.api
            .list({
              search: this.search.trim(),
              status: this.status,
              objectiveId: this.objectiveId,
              workTypeId: this.workTypeId,
              departmentId: this.departmentId,
              ...(this.rangeInvalid() ? {} : { from: this.from, to: this.to }),
              page: this.page,
              pageSize: PAGE_SIZE,
            })
            .pipe(
              catchError(() => {
                this.failed.set(true);
                return EMPTY;
              }),
              finalize(() => this.loading.set(false)),
            );
        }),
        takeUntilDestroyed(destroyRef),
      )
      .subscribe((overview) => this.overview.set(overview));
    this.searched
      .pipe(debounceTime(SEARCH_DEBOUNCE_MS), takeUntilDestroyed(destroyRef))
      .subscribe(() => this.refresh(true));
    this.api
      .objectives()
      .pipe(
        catchError(() => EMPTY),
        takeUntilDestroyed(destroyRef),
      )
      .subscribe((objectives) => this.objectives.set(objectives));
    this.refresh();
  }

  protected refresh(resetPage = false): void {
    if (resetPage) this.page = 1;
    this.reload.next();
  }

  protected selectTab(status: StatusTab): void {
    this.status = status;
    this.refresh(true);
  }

  protected onSearch(value: string): void {
    this.search = value;
    this.searched.next();
  }

  /** A preset fills the range from the server's day; "custom" starts empty, which filters nothing. */
  protected selectPeriod(period: CampaignPeriod): void {
    this.period = period;
    const range = periodRange(period, this.overview()?.businessDate ?? '');
    this.from = range.from;
    this.to = range.to;
    this.refresh(true);
  }

  protected selectRange(): void {
    if (!this.rangeInvalid()) this.refresh(true);
  }

  protected rangeInvalid(): boolean {
    return !!this.from && !!this.to && this.to < this.from;
  }

  protected filtering(): boolean {
    return !!(
      this.search.trim() ||
      this.objectiveId ||
      this.workTypeId ||
      this.departmentId ||
      this.period
    );
  }

  protected clearFilters(): void {
    this.search = '';
    this.objectiveId = '';
    this.workTypeId = '';
    this.departmentId = '';
    this.selectPeriod('');
  }

  protected goToPage(page: number): void {
    this.page = page;
    this.refresh();
  }

  protected tabLabel(status: StatusTab): string {
    const text = this.localization.campaign;
    switch (status) {
      case 'PLANNED':
        return text.tabPlanned;
      case 'RUNNING':
        return text.tabRunning;
      case 'COMPLETED':
        return text.tabCompleted;
      default:
        return text.tabAll;
    }
  }

  /** "còn 27 ngày", "quá 3 ngày" or "bắt đầu sau 8 ngày"; null when there is nothing to count. */
  protected days(campaign: CampaignSummary): { text: string; late: boolean } | null {
    const text = this.localization.campaign;
    const today = this.overview()?.businessDate;
    if (!today) return null;
    const toStart = daysBetween(today, campaign.startDate);
    const toEnd = daysBetween(today, campaign.endDate);
    if (campaign.status === 'PLANNED' && toStart > 0)
      return { text: fillTemplate(text.daysToStart, { days: toStart }), late: false };
    if (campaign.status !== 'RUNNING') return null;
    return toEnd < 0
      ? { text: fillTemplate(text.daysLate, { days: -toEnd }), late: true }
      : { text: fillTemplate(text.daysLeft, { days: toEnd }), late: false };
  }

  /** "120/200 khách" once the campaign has run and has something to handle. */
  protected progress(campaign: CampaignSummary): string | null {
    const empty = campaign.customerTotal === 0 && campaign.generatedWorksCount === 0;
    return empty || campaign.status === 'PLANNED' ? null : handledText(this.i18n, campaign);
  }

  protected imported(campaign: CampaignSummary): string {
    const text = this.localization.campaign;
    return campaign.customerTotal === 0
      ? text.noCustomers
      : fillTemplate(text.customersImported, {
          count: this.i18n.formatNumber(campaign.customerTotal),
        });
  }

  protected pace(campaign: CampaignSummary): string {
    const text = this.localization.campaign.detail;
    const points = Math.round(Math.abs(campaign.paceGap));
    if (points === 0) return text.paceOn;
    return fillTemplate(campaign.paceGap < 0 ? text.paceSlow : text.paceFast, { points });
  }

  /** "36" and "/60 tài khoản"; null when the campaign has no KPI to measure or has not started without a target. */
  protected result(
    campaign: CampaignSummary,
  ): { actual: string; rest: string; noTarget: boolean } | null {
    const { targetValue, targetUnit } = campaign;
    const planned = campaign.status === 'PLANNED';
    const actual = planned ? 0 : campaign.actualValue;
    if (actual === null || (planned && targetValue === null)) return null;
    const figures = kpiFigures(this.i18n, targetUnit, actual, targetValue);
    const [value, target] = figures.value.split('/');
    return {
      actual: value,
      rest: `${target ? `/${target}` : ''} ${figures.unit}`,
      noTarget: targetValue === null,
    };
  }

  protected rangeText(): string {
    const total = this.totalCount();
    const from = total === 0 ? 0 : (this.page - 1) * PAGE_SIZE + 1;
    const to = Math.min(this.page * PAGE_SIZE, total);
    return `${from}–${to} / ${total} ${this.localization.campaign.campaigns}`;
  }

  /** A plan waiting for the reader's approval opens its file; any other campaign opens its detail. */
  protected open(campaign: CampaignSummary): void {
    if (campaign.status === 'PLANNED' && this.overview()?.canReview) {
      void this.router.navigate(['/campaigns/approval'], {
        queryParams: { view: 'record' },
        state: { campaignId: campaign.id, from: 'list' },
      });
    } else {
      void this.router.navigate(['/campaigns/detail'], { state: { campaignId: campaign.id } });
    }
  }

  protected onCreated(campaign: CampaignDetail): void {
    this.createOpen.set(false);
    this.notice.set(
      fillTemplate(this.localization.campaign.detail.created, { code: campaign.code }),
    );
    this.status = 'PLANNED';
    this.clearFilters();
  }

  private options(all: string, items: { id: string; name: string }[] = []): SelectOption[] {
    return [
      { value: '', label: all },
      ...items.map(({ id, name }) => ({ value: id, label: name })),
    ];
  }
}
