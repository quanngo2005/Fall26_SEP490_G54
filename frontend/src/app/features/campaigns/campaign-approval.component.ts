import { Component, computed, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router, RouterLink } from '@angular/router';
import { catchError, EMPTY, finalize, Observable, startWith, Subject, switchMap, tap } from 'rxjs';
import { CampaignDetail, CampaignSummary } from '../../core/campaign.models';
import { CampaignService } from '../../core/campaign.service';
import { RouteStateService } from '../../core/route-state.service';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { PagedResult } from '../../core/paged-result.model';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { LayoutIconComponent } from '../../shared/layout/layout-icon.component';
import { AppDatePipe } from '../../shared/pipes';
import { TablePaginationComponent } from '../../shared/ui';
import { CampaignCheckPanelComponent } from './campaign-check-panel.component';
import { CampaignPlanCustomersModalComponent } from './campaign-plan-customers-modal.component';
import { CampaignPlanInfoComponent } from './campaign-plan-info.component';
import { CampaignRejectModalComponent } from './campaign-reject-modal.component';
import { CampaignStatusBadgeComponent } from './campaign-status-badge.component';
import {
  apiErrorCode,
  fillTemplate,
  issueCount,
  kpiFigures,
  serverMessage,
} from './campaign.utils';

const PAGE_SIZE = 20;

@Component({
  selector: 'app-campaign-approval',
  imports: [
    RouterLink,
    HeaderComponent,
    SidebarComponent,
    CampaignCheckPanelComponent,
    CampaignPlanCustomersModalComponent,
    CampaignPlanInfoComponent,
    CampaignRejectModalComponent,
    CampaignStatusBadgeComponent,
    AppDatePipe,
    LayoutIconComponent,
    TablePaginationComponent,
  ],
  templateUrl: './campaign-approval.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/workspace-page.scss',
    '../../shared/ui/workspace-page.part2.scss',
    './campaign-cards.scss',
    './campaign-approval.component.scss',
  ],
})
export class CampaignApprovalComponent extends LocalizedComponent {
  private readonly api = inject(CampaignService);
  private readonly routeState = inject(RouteStateService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly reload = new Subject<void>();

  protected readonly pageSize = PAGE_SIZE;
  protected readonly pending = signal<PagedResult<CampaignSummary> | null>(null);
  /** The plan being reviewed (from the navigation state); null shows the pending list. */
  protected readonly recordId = signal<string | null>(null);
  /** The plan was opened from the campaign list, so Back returns there. */
  protected readonly fromList = signal(false);
  protected readonly selected = signal<CampaignDetail | null>(null);
  protected readonly blocking = computed(() =>
    issueCount(this.selected()?.approvalIssues ?? [], true),
  );
  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  protected readonly deciding = signal(false);
  protected readonly notice = signal<string | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly customersOpen = signal(false);
  protected readonly rejectOpen = signal(false);

  protected page = 1;

  constructor() {
    super();
    this.routeState
      .watch('campaignId')
      .pipe(
        switchMap((id) => {
          this.recordId.set(id);
          this.selected.set(null);
          this.error.set(null);
          this.fromList.set(this.routeState.value('from') === 'list');
          this.customersOpen.set(false);
          this.rejectOpen.set(false);
          return this.reload.pipe(
            startWith(undefined),
            switchMap(() => {
              this.loading.set(true);
              this.failed.set(false);
              return (id ? this.loadRecord(id) : this.loadPending()).pipe(
                catchError(() => {
                  this.failed.set(true);
                  return EMPTY;
                }),
                finalize(() => this.loading.set(false)),
              );
            }),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe();
  }

  private loadRecord(id: string): Observable<unknown> {
    return this.api.detail(id).pipe(tap((campaign) => this.selected.set(campaign)));
  }

  private loadPending(): Observable<unknown> {
    return this.api
      .list({ status: 'PLANNED', page: this.page, pageSize: PAGE_SIZE })
      .pipe(tap((overview) => this.pending.set(overview.campaigns)));
  }

  protected goToPage(page: number): void {
    this.page = page;
    this.reload.next();
  }

  /** The query only gives the record its own history entry, so Back returns to the list; it names no record. */
  protected open(id: string): void {
    this.notice.set(null);
    void this.router.navigate(['/campaigns/approval'], {
      queryParams: { view: 'record' },
      state: { campaignId: id },
    });
  }

  protected back(): void {
    const target = this.fromList() ? '/campaigns' : '/campaigns/approval';
    void this.router.navigate([target], { replaceUrl: true });
  }

  protected approve(campaign: CampaignDetail): void {
    this.deciding.set(true);
    this.error.set(null);
    this.api
      .decide(campaign.id, { decision: 'APPROVE', note: null })
      .pipe(
        catchError((err: unknown) => {
          const text = this.localization.campaign;
          if (apiErrorCode(err) === 'CAMPAIGN_NOT_READY') {
            this.error.set(text.approval.refused);
            this.reload.next();
          } else {
            this.error.set(serverMessage(err) ?? text.genericError);
          }
          return EMPTY;
        }),
        finalize(() => this.deciding.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe(() => this.onDecided(this.localization.campaign.approval.approved, campaign));
  }

  /** Both decisions end at the list of waiting plans, wherever the plan was opened from. */
  protected onDecided(message: string, { code }: CampaignDetail): void {
    this.notice.set(fillTemplate(message, { code }));
    this.page = 1;
    void this.router.navigate(['/campaigns/approval'], { replaceUrl: true });
  }

  protected readonly fill = fillTemplate;

  /** "60 tài khoản", or that no target is set. */
  protected target(campaign: CampaignSummary): string {
    if (campaign.targetValue === null) return this.localization.campaign.notSet;
    const figures = kpiFigures(this.i18n, campaign.targetUnit, campaign.targetValue);
    return `${figures.value} ${figures.unit}`;
  }
}
