import { TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { AppealService } from '../../../core/appeal.service';
import { CampaignService } from '../../../core/campaign.service';
import { EvaluationProfileService } from '../../../core/evaluation-profile.service';
import { EvaluationService } from '../../../core/evaluation.service';
import { KpiDefinitionService } from '../../../core/kpi-definition.service';
import { ReconciliationService } from '../../../core/reconciliation.service';
import { VerificationService } from '../../../core/verification.service';
import { WorkTypeService } from '../../../core/work-type.service';
import { WorkFilter } from '../../../core/work.models';
import { WorkService } from '../../../core/work.service';
import { UnitQueues, UnitQueuesService } from './unit-queues.service';

describe('UnitQueuesService', () => {
  const page = (totalCount: number) => of({ totalCount });
  const appeals = jasmine.createSpy('appeals').and.returnValue(page(2));
  let service: UnitQueuesService;

  beforeEach(() => {
    appeals.calls.reset();
    TestBed.configureTestingModule({
      providers: [
        { provide: VerificationService, useValue: { queue: () => page(75) } },
        {
          provide: ReconciliationService,
          useValue: { list: () => of({ counts: { notMatched: 3, inReview: 1 } }) },
        },
        { provide: AppealService, useValue: { list: appeals } },
        {
          provide: WorkService,
          useValue: {
            list: ({ status, hideLongOverdue }: WorkFilter) =>
              page(status?.[0] === 'OVERDUE' ? (hideLongOverdue ? 47 : 230) : 13),
          },
        },
        {
          provide: CampaignService,
          useValue: { list: () => of({ campaigns: { totalCount: 4 } }) },
        },
        { provide: KpiDefinitionService, useValue: { summary: () => of({ pendingApproval: 5 }) } },
        { provide: EvaluationProfileService, useValue: { list: () => page(6) } },
        { provide: WorkTypeService, useValue: { multiplierQueue: () => of([{}]) } },
        {
          provide: EvaluationService,
          useValue: {
            branchPeriods: () =>
              of({ periods: [{ submittedDepartmentCount: 4, approvedDepartmentCount: 1 }] }),
          },
        },
      ],
    });
    service = TestBed.inject(UnitQueuesService);
  });

  const counts = (queues: UnitQueues['waiting']) => queues.map(({ key, count }) => [key, count]);

  it('separates the decisions of a department manager from the works only followed', () => {
    let result: UnitQueues | undefined;
    service.department().subscribe((queues) => (result = queues));
    expect(counts(result?.waiting ?? [])).toEqual([
      ['verifications', 75],
      ['notMatched', 3],
      ['appeals', 2],
    ]);
    expect(counts(result?.watched ?? [])).toEqual([
      ['inReview', 1],
      ['returned', 13],
      ['overdue', 47],
    ]);
  });

  it('counts for a branch manager only what still waits for a decision', () => {
    let result: UnitQueues | undefined;
    service.branch().subscribe((queues) => (result = queues));
    expect(counts(result?.waiting ?? [])).toEqual([
      ['rankings', 3],
      ['campaigns', 4],
      ['kpis', 5],
      ['profiles', 6],
      ['workTypes', 1],
      ['branchAppeals', 2],
    ]);
    expect(appeals).toHaveBeenCalledOnceWith(
      jasmine.objectContaining({ status: ['FORWARDED_TO_BM'] }),
    );
  });
});
