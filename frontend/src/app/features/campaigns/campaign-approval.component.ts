import { Component, computed, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { catchError, EMPTY, finalize, Observable, startWith, Subject, switchMap, tap } from 'rxjs';
import {
  CampaignDecision,
  CampaignDetail,
  CampaignStatus,
  CampaignSummary,
} from '../../core/campaign.models';
import { CampaignService } from '../../core/campaign.service';
import { RouteStateService } from '../../core/route-state.service';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { AppDatePipe } from '../../shared/pipes';
import { CampaignCheckPanelComponent } from './campaign-check-panel.component';
import {
  apiErrorCode,
  fillTemplate,
  issueCount,
  kpiFigures,
  serverMessage,
} from './campaign.utils';

const PENDING_PAGE_SIZE = 50;

@Component({
  selector: 'app-campaign-approval',
  imports: [
    FormsModule,
    RouterLink,
    HeaderComponent,
    SidebarComponent,
    CampaignCheckPanelComponent,
    AppDatePipe,
  ],
  templateUrl: './campaign-approval.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/workspace-page.scss',
    '../../shared/ui/workspace-page.part2.scss',
    './campaign-approval.component.scss',
  ],
})
export class CampaignApprovalComponent extends LocalizedComponent {
  private readonly api = inject(CampaignService);
  private readonly routeState = inject(RouteStateService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly reload = new Subject<void>();

  protected readonly pending = signal<CampaignSummary[]>([]);
  /** The plan being reviewed (from the navigation state); null shows the pending list. */
  protected readonly recordId = signal<string | null>(null);
  protected readonly selected = signal<CampaignDetail | null>(null);
  protected readonly blocking = computed(() =>
    issueCount(this.selected()?.approvalIssues ?? [], true),
  );
  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  protected readonly forbidden = signal(false);
  protected readonly deciding = signal(false);
  protected readonly notice = signal<string | null>(null);
  protected readonly error = signal<string | null>(null);

  protected search = '';
  protected note = '';

  constructor() {
    super();
    this.routeState
      .watch('campaignId')
      .pipe(
        switchMap((id) => {
          this.recordId.set(id);
          this.selected.set(null);
          this.error.set(null);
          this.note = '';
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
      .list({ status: 'PLANNED', search: this.search.trim(), pageSize: PENDING_PAGE_SIZE })
      .pipe(
        tap((overview) => {
          this.forbidden.set(!overview.canReview);
          this.pending.set(overview.canReview ? overview.campaigns.items : []);
        }),
      );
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
    void this.router.navigate(['/campaigns/approval'], { replaceUrl: true });
  }

  protected canSubmit(decision: CampaignDecision): boolean {
    const campaign = this.selected();
    if (!campaign || !campaign.canApprove || this.deciding()) return false;
    return decision === 'APPROVE' ? this.blocking() === 0 : this.note.trim().length > 0;
  }

  protected decide(decision: CampaignDecision): void {
    const campaign = this.selected();
    if (!campaign || !this.canSubmit(decision)) return;
    this.deciding.set(true);
    this.error.set(null);
    this.api
      .decide(campaign.id, { decision, note: this.note.trim() || null })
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
      .subscribe((result) => {
        this.notice.set(result.message);
        this.back();
      });
  }

  protected statusLabel(status: CampaignStatus): string {
    return this.localization.campaign.status[status] ?? status;
  }

  protected readonly fill = fillTemplate;

  /** "60 tài khoản", or that no target is set. */
  protected target(campaign: CampaignSummary | CampaignDetail): string {
    if (campaign.targetValue === null) return this.localization.campaign.noTarget;
    const figures = kpiFigures(this.i18n, campaign.targetUnit, campaign.targetValue);
    return `${figures.value} ${figures.unit}`;
  }

  /** Participant count per job position, e.g. "5 RM, 3 QA"; empty when no position is known. */
  protected positionBreakdown(campaign: CampaignDetail): string {
    const counts = new Map<string, number>();
    for (const { jobPositionTitle } of campaign.participants) {
      if (jobPositionTitle) counts.set(jobPositionTitle, (counts.get(jobPositionTitle) ?? 0) + 1);
    }
    return [...counts].map(([title, count]) => `${count} ${title}`).join(', ');
  }
}
