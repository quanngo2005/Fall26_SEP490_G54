import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router, RouterLink } from '@angular/router';
import { catchError, EMPTY, finalize, map, startWith, Subject, switchMap } from 'rxjs';
import { BatchWorkResult, CampaignDetail, CampaignStatus } from '../../core/campaign.models';
import { CampaignService } from '../../core/campaign.service';
import { AuthService } from '../../core/auth.service';
import { canManageCampaigns } from '../../core/campaign-permissions';
import { RouteStateService } from '../../core/route-state.service';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { AppDatePipe } from '../../shared/pipes';
import { CampaignBatchModalComponent } from './campaign-batch-modal.component';
import { CampaignCheckPanelComponent } from './campaign-check-panel.component';
import { CampaignCreateModalComponent } from './campaign-create-modal.component';
import { CampaignCustomersTabComponent } from './campaign-customers-tab.component';
import { CampaignLifecycleModalComponent } from './campaign-lifecycle-modal.component';
import { fillTemplate, kpiFigures, statusBadgeClass, worksProgress } from './campaign.utils';

type DetailTab = 'overview' | 'participants' | 'works' | 'customers';

const DAY_MS = 24 * 60 * 60 * 1000;

@Component({
  selector: 'app-campaign-detail',
  imports: [
    RouterLink,
    HeaderComponent,
    SidebarComponent,
    CampaignBatchModalComponent,
    CampaignCheckPanelComponent,
    CampaignCreateModalComponent,
    CampaignCustomersTabComponent,
    CampaignLifecycleModalComponent,
    AppDatePipe,
  ],
  templateUrl: './campaign-detail.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/workspace-page.scss',
    '../../shared/ui/workspace-page.part2.scss',
    './campaign-detail.component.scss',
  ],
})
export class CampaignDetailComponent extends LocalizedComponent {
  private readonly api = inject(CampaignService);
  private readonly routeState = inject(RouteStateService);
  private readonly router = inject(Router);
  private readonly auth = inject(AuthService);
  protected readonly reload = new Subject<void>();

  protected readonly campaign = signal<CampaignDetail | null>(null);
  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  protected readonly notFound = signal(false);
  protected readonly tab = signal<DetailTab>('overview');
  protected readonly batchOpen = signal(false);
  protected readonly editOpen = signal(false);
  protected readonly notice = signal<string | null>(null);
  protected readonly lifecycle = signal<'complete' | 'cancel' | null>(null);
  protected readonly canManage = canManageCampaigns(this.auth.currentUser()?.permissions);

  protected readonly badgeClass = statusBadgeClass;
  protected readonly progress = worksProgress;

  constructor() {
    super();
    const createdCode = this.routeState.value('createdCode');
    if (createdCode) {
      this.notice.set(
        fillTemplate(this.localization.campaign.detail.created, { code: createdCode }),
      );
    }
    this.routeState
      .watch('campaignId')
      .pipe(
        map((id) => id ?? ''),
        switchMap((id) =>
          this.reload.pipe(
            startWith(undefined),
            switchMap(() => {
              this.loading.set(true);
              this.failed.set(false);
              this.notFound.set(false);
              return this.api.detail(id).pipe(
                catchError((error: unknown) => {
                  this.failed.set(true);
                  this.notFound.set(
                    error instanceof HttpErrorResponse &&
                      (error.status === 404 || error.status === 403),
                  );
                  return EMPTY;
                }),
                finalize(() => this.loading.set(false)),
              );
            }),
          ),
        ),
        takeUntilDestroyed(inject(DestroyRef)),
      )
      .subscribe((campaign) => this.campaign.set(campaign));
  }

  protected statusLabel(status: CampaignStatus): string {
    return this.localization.campaign.status[status] ?? status;
  }

  /** Whole days from today until the campaign ends; negative once it is over. */
  protected daysLeft(campaign: CampaignDetail): number {
    const end = new Date(`${campaign.endDate}T23:59:59`).getTime();
    return Math.ceil((end - Date.now()) / DAY_MS);
  }

  /** Whole points the progress is ahead of (or, negative, behind) the elapsed time. */
  protected paceGap({ metrics }: CampaignDetail): number {
    return Math.round(metrics.progressPercent - metrics.timeElapsedPercent);
  }

  protected paceText(gap: number): string {
    const text = this.localization.campaign.detail;
    if (gap === 0) return text.paceOn;
    return fillTemplate(gap < 0 ? text.paceSlow : text.paceFast, { points: Math.abs(gap) });
  }

  protected figures(campaign: CampaignDetail, ...values: (number | null)[]) {
    return kpiFigures(this.i18n, campaign.targetUnit, ...values);
  }

  protected fill = fillTemplate;

  protected back(): void {
    void this.router.navigate(['/campaigns']);
  }

  protected onGenerated(result: BatchWorkResult): void {
    this.batchOpen.set(false);
    this.notice.set(result.message || this.localization.campaign.batch.done);
    this.reload.next();
  }

  protected onEdited(): void {
    this.editOpen.set(false);
    this.notice.set(this.localization.campaign.detail.saved);
    this.reload.next();
  }

  protected onLifecycleDone(mode: 'complete' | 'cancel'): void {
    this.lifecycle.set(null);
    this.notice.set(
      mode === 'complete'
        ? this.localization.campaignCustomers.lifecycle.doneComplete
        : this.localization.campaignCustomers.lifecycle.doneCancel,
    );
    this.reload.next();
  }
}
