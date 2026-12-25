import { inject, Injectable } from '@angular/core';
import { forkJoin, map, Observable } from 'rxjs';
import { AppealService } from '../../../core/appeal.service';
import { CampaignService } from '../../../core/campaign.service';
import { EvaluationProfileService } from '../../../core/evaluation-profile.service';
import { EvaluationService } from '../../../core/evaluation.service';
import { KpiDefinitionService } from '../../../core/kpi-definition.service';
import { ReconciliationService } from '../../../core/reconciliation.service';
import { VerificationService } from '../../../core/verification.service';
import { WorkTypeService } from '../../../core/work-type.service';
import { WorkService } from '../../../core/work.service';

export type UnitQueueKey =
  | 'verifications'
  | 'notMatched'
  | 'appeals'
  | 'inReview'
  | 'returned'
  | 'overdue'
  | 'rankings'
  | 'campaigns'
  | 'kpis'
  | 'profiles'
  | 'workTypes'
  | 'branchAppeals';

export interface UnitQueue {
  key: UnitQueueKey;
  count: number;
}

/** `waiting` is what the manager decides; `watched` is only followed and never added to the total. */
export interface UnitQueues {
  waiting: UnitQueue[];
  watched: UnitQueue[];
}

/** Counts from the same endpoints as the pages the queues open, so both show the same number. Overdue works late by
 * more than the `dashboardOverdueMaxDays` system parameter are left out here only. */
@Injectable({ providedIn: 'root' })
export class UnitQueuesService {
  private readonly verifications = inject(VerificationService);
  private readonly reconciliations = inject(ReconciliationService);
  private readonly appeals = inject(AppealService);
  private readonly works = inject(WorkService);
  private readonly campaigns = inject(CampaignService);
  private readonly kpis = inject(KpiDefinitionService);
  private readonly profiles = inject(EvaluationProfileService);
  private readonly workTypes = inject(WorkTypeService);
  private readonly evaluations = inject(EvaluationService);

  department(): Observable<UnitQueues> {
    return forkJoin({
      verifications: this.verifications.queue(1),
      results: this.reconciliations.list({ pageSize: 1 }),
      appeals: this.appeals.list({ scope: 'TEAM', status: ['OPEN', 'UNDER_REVIEW'], pageSize: 1 }),
      returned: this.works.list({ status: ['REJECTED'], pageSize: 1 }),
      overdue: this.works.list({ status: ['OVERDUE'], hideLongOverdue: true, pageSize: 1 }),
    }).pipe(
      map(({ verifications, results, appeals, returned, overdue }) => ({
        waiting: [
          { key: 'verifications', count: verifications.totalCount },
          { key: 'notMatched', count: results.counts.notMatched },
          { key: 'appeals', count: appeals.totalCount },
        ],
        watched: [
          { key: 'inReview', count: results.counts.inReview },
          { key: 'returned', count: returned.totalCount },
          { key: 'overdue', count: overdue.totalCount },
        ],
      })),
    );
  }

  branch(): Observable<UnitQueues> {
    return forkJoin({
      periods: this.evaluations.branchPeriods(null, null, 'IN_REVIEW'),
      campaigns: this.campaigns.list({ status: 'PLANNED', pageSize: 1 }),
      kpis: this.kpis.summary(),
      profiles: this.profiles.list({ status: 'PENDING_APPROVAL', pageSize: 1 }),
      workTypes: this.workTypes.multiplierQueue(),
      appeals: this.appeals.list({ scope: 'TEAM', status: ['FORWARDED_TO_BM'], pageSize: 1 }),
    }).pipe(
      map(({ periods, campaigns, kpis, profiles, workTypes, appeals }) => ({
        waiting: [
          {
            key: 'rankings',
            count: periods.periods.reduce(
              (sum, period) =>
                sum + period.submittedDepartmentCount - period.approvedDepartmentCount,
              0,
            ),
          },
          { key: 'campaigns', count: campaigns.campaigns.totalCount },
          { key: 'kpis', count: kpis.pendingApproval },
          { key: 'profiles', count: profiles.totalCount },
          { key: 'workTypes', count: workTypes.length },
          { key: 'branchAppeals', count: appeals.totalCount },
        ],
        watched: [],
      })),
    );
  }
}
