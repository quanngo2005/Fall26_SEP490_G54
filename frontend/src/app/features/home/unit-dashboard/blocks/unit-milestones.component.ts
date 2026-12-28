import { Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { forkJoin, map, Observable, of } from 'rxjs';
import { EvaluationService } from '../../../../core/evaluation.service';
import { BranchApprovalOverview } from '../../../../core/evaluation.models';
import { PlanVersion, YearPlanSummary } from '../../../../core/target-plan.models';
import { TargetPlanService } from '../../../../core/target-plan.service';
import { UnitDashboard, UnitPeriod } from '../../../../core/unit-dashboard.models';
import {
  StatusBadgeComponent,
  StatusBadgeTone,
} from '../../../../shared/ui/status-badge.component';
import { loadBlock } from '../block-load';
import { UnitBlockStatusComponent } from '../unit-block-status.component';
import { UnitDashboardDisplay } from '../unit-dashboard-display';

interface Milestones {
  periods: { period: UnitPeriod; approval: BranchApprovalOverview }[];
  plans: YearPlanSummary[];
}

const versionTone: Record<PlanVersion['status'], StatusBadgeTone> = {
  DRAFT: 'neutral',
  PENDING_DM: 'warning',
  APPLIED: 'success',
  SUPERSEDED: 'neutral',
};

/** BM: when the system locks the last two months, and the target plans of this year and the next. */
@Component({
  selector: 'app-unit-milestones',
  imports: [RouterLink, StatusBadgeComponent, UnitBlockStatusComponent],
  templateUrl: './unit-milestones.component.html',
  styleUrl: '../_unit-rows.scss',
})
export class UnitMilestonesComponent extends UnitDashboardDisplay {
  private readonly evaluations = inject(EvaluationService);
  private readonly plans = inject(TargetPlanService);
  protected readonly versionTone = versionTone;
  protected readonly block = loadBlock(this.state.data, (data) => this.fetch(data));
  protected readonly data = computed(() => {
    const load = this.block.load();
    return load.kind === 'ready' ? load.data : null;
  });
  protected readonly year = computed(() => this.state.data()?.systemDate.slice(0, 4) ?? '');

  private fetch(data: UnitDashboard): Observable<Milestones> {
    const today = data.systemDate;
    const months = data.availablePeriods
      .filter((period) => period.type === 'MONTH' && period.startDate <= today)
      .sort((a, b) => b.startDate.localeCompare(a.startDate))
      .slice(0, 2)
      .reverse();
    const year = Number(today.slice(0, 4));
    return forkJoin({
      periods: months.length
        ? forkJoin(
            months.map((period) =>
              this.evaluations
                .getBranchApprovals(period.periodId ?? '')
                .pipe(map((approval) => ({ period, approval }))),
            ),
          )
        : of([]),
      plans: this.plans
        .list(data.unit.id)
        .pipe(map((plans) => plans.filter((plan) => plan.year === year || plan.year === year + 1))),
    });
  }

  protected isLocked(approval: BranchApprovalOverview): boolean {
    return approval.period.status === 'LOCKED' || approval.period.status === 'CLOSED';
  }

  protected waiting(approval: BranchApprovalOverview): number {
    return approval.departments.filter((department) => department.status === 'IN_REVIEW').length;
  }

  protected lockTime(value: string): string {
    return this.i18n.formatDate(value, `HH:mm ${this.i18n.currentFormatConfig().date}`);
  }
}
