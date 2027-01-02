import {
  Component,
  computed,
  DestroyRef,
  effect,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { catchError, EMPTY, forkJoin, Subject, switchMap } from 'rxjs';
import {
  CampaignCustomerSummary,
  CustomerGroup,
  LostReason,
} from '../../core/campaign-customer.models';
import { CampaignCustomerService } from '../../core/campaign-customer.service';
import { CampaignDetail, CampaignWeeklyProgress } from '../../core/campaign.models';
import { CampaignService } from '../../core/campaign.service';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { AppDatePipe } from '../../shared/pipes';
import { CampaignGroupsChartComponent } from './campaign-groups-chart.component';
import { CampaignStaffChartComponent } from './campaign-staff-chart.component';
import { CampaignWeeklyChartComponent } from './campaign-weekly-chart.component';
import { fillTemplate, kpiFigures, percentOf } from './campaign.utils';

/** What a click on the overview shows in the customer tab; one filter at a time. */
export interface CustomerPreset {
  group?: CustomerGroup;
  assigneeId?: string;
  departmentId?: string;
  lostReason?: LostReason;
  waitingCore?: boolean;
}

/** Tab "Tổng quan" of a campaign (docs/api/CAMPAIGN_CONTRACT.md §5.10): is it on time, and where is it stuck. */
@Component({
  selector: 'app-campaign-overview',
  imports: [
    AppDatePipe,
    CampaignGroupsChartComponent,
    CampaignStaffChartComponent,
    CampaignWeeklyChartComponent,
  ],
  templateUrl: './campaign-overview.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/workspace-page.scss',
    '../../shared/ui/workspace-page.part2.scss',
    './campaign-overview.component.scss',
  ],
})
export class CampaignOverviewComponent extends LocalizedComponent {
  private readonly api = inject(CampaignCustomerService);
  private readonly campaigns = inject(CampaignService);

  readonly campaign = input.required<CampaignDetail>();
  readonly opened = output<CustomerPreset>();
  readonly allocate = output<void>();

  protected readonly summary = signal<CampaignCustomerSummary | null>(null);
  protected readonly weekly = signal<CampaignWeeklyProgress | null>(null);
  protected readonly failed = signal(false);
  protected readonly fill = fillTemplate;
  protected readonly percent = percentOf;
  private readonly load = new Subject<string>();

  protected readonly running = computed(() => this.campaign().status === 'RUNNING');
  /** Whole points the progress is ahead of (or, negative, behind) the elapsed time. */
  protected readonly pace = computed(() => {
    const { progressPercent, timeElapsedPercent } = this.campaign().metrics;
    return Math.round(progressPercent - timeElapsedPercent);
  });
  /** Agreed customers without any code yet. */
  protected readonly withoutCode = computed(() => {
    const m = this.campaign().metrics;
    return m.customerClosed - m.customerVerified - m.customerWaitingCore;
  });
  protected readonly result = computed(() => {
    const c = this.campaign();
    return kpiFigures(this.i18n, c.targetUnit, c.actualValue ?? 0, c.targetValue);
  });
  /** Best conversion first; comparing needs two departments. */
  protected readonly departments = computed(() => {
    const rows = (this.campaign().byDepartment ?? []).map((d) => ({
      ...d,
      reach: percentOf(d.reached, d.assigned),
      conversion: percentOf(d.confirmed, d.assigned),
      result: kpiFigures(this.i18n, this.campaign().targetUnit, d.actualValue ?? 0),
    }));
    return rows.length < 2 ? [] : rows.sort((a, b) => b.conversion - a.conversion);
  });

  constructor() {
    super();
    this.load
      .pipe(
        switchMap((id) =>
          forkJoin({
            list: this.api.list(id, { page: 1, pageSize: 1 }),
            weekly: this.campaigns.weeklyProgress(id),
          }).pipe(
            catchError(() => {
              this.failed.set(true);
              return EMPTY;
            }),
          ),
        ),
        takeUntilDestroyed(inject(DestroyRef)),
      )
      .subscribe(({ list, weekly }) => {
        this.summary.set(list.summary);
        this.weekly.set(weekly);
      });
    effect(() => this.reload(this.campaign().id));
  }

  protected get text() {
    return this.localization.campaignOverview;
  }

  protected reload(id = this.campaign().id): void {
    this.failed.set(false);
    this.load.next(id);
  }

  protected paceText(): string {
    const gap = this.pace();
    if (gap === 0) return this.text.paceOn;
    return fillTemplate(gap < 0 ? this.text.paceSlow : this.text.paceFast, {
      points: Math.abs(gap),
    });
  }
}
