import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { catchError, EMPTY, finalize, map, startWith, Subject, switchMap } from 'rxjs';
import { CampaignDetail } from '../../core/campaign.models';
import { CampaignService } from '../../core/campaign.service';
import { RouteStateService } from '../../core/route-state.service';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { LayoutIconComponent } from '../../shared/layout/layout-icon.component';
import { AppDatePipe } from '../../shared/pipes';
import { CampaignCheckPanelComponent } from './campaign-check-panel.component';
import { CampaignCreateModalComponent } from './campaign-create-modal.component';
import { CampaignCustomerAllocateModalComponent } from './campaign-customer-allocate-modal.component';
import { CampaignCustomersTabComponent } from './campaign-customers-tab.component';
import { CampaignLifecycleModalComponent } from './campaign-lifecycle-modal.component';
import { CampaignOverviewComponent, CustomerPreset } from './campaign-overview.component';
import { CampaignStatusBadgeComponent } from './campaign-status-badge.component';
import { fillTemplate } from './campaign.utils';

type DetailTab = 'overview' | 'customers';

@Component({
  selector: 'app-campaign-detail',
  imports: [
    RouterLink,
    HeaderComponent,
    SidebarComponent,
    LayoutIconComponent,
    CampaignCheckPanelComponent,
    CampaignCreateModalComponent,
    CampaignCustomerAllocateModalComponent,
    CampaignCustomersTabComponent,
    CampaignLifecycleModalComponent,
    CampaignOverviewComponent,
    CampaignStatusBadgeComponent,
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
  protected readonly reload = new Subject<void>();

  protected readonly campaign = signal<CampaignDetail | null>(null);
  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  protected readonly notFound = signal(false);
  protected readonly tab = signal<DetailTab>('overview');
  protected readonly allocateOpen = signal(false);
  protected readonly preset = signal<CustomerPreset>({});
  protected readonly editOpen = signal(false);
  protected readonly notice = signal<string | null>(null);
  protected readonly lifecycle = signal<'complete' | 'cancel' | null>(null);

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

  protected fill = fillTemplate;

  /** A figure of the overview opens the customers behind it. */
  protected openCustomers(preset: CustomerPreset): void {
    this.preset.set(preset);
    this.tab.set('customers');
  }

  protected endedText(campaign: CampaignDetail): string {
    const text = this.localization.campaignOverview;
    return fillTemplate(campaign.status === 'CANCELLED' ? text.cancelledOn : text.completedOn, {
      date: this.i18n.formatDate(campaign.endedAt ?? ''),
    });
  }

  protected onAllocated(): void {
    this.allocateOpen.set(false);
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
