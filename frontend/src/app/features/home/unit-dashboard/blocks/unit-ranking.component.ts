import { Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { map, Observable, of, switchMap } from 'rxjs';
import {
  DepartmentEvaluationDashboard,
  DepartmentEvaluationTrendPoint,
} from '../../../../core/evaluation.models';
import { EvaluationService } from '../../../../core/evaluation.service';
import { loadBlock } from '../block-load';
import { UnitBlockStatusComponent } from '../unit-block-status.component';
import { UnitDashboardDisplay } from '../unit-dashboard-display';

interface Ranking {
  /** The last month with an average score; null when no month has one. */
  scored: DepartmentEvaluationDashboard | null;
  /** Ended months after it that have no score yet. */
  unscored: DepartmentEvaluationTrendPoint[];
}

/** DM: the department's evaluation of the last month that has scores. The running month is never shown as a result. */
@Component({
  selector: 'app-unit-ranking',
  imports: [RouterLink, UnitBlockStatusComponent],
  templateUrl: './unit-ranking.component.html',
  styleUrl: '../_unit-rows.scss',
})
export class UnitRankingComponent extends UnitDashboardDisplay {
  private readonly evaluations = inject(EvaluationService);
  private readonly unit = computed(() => this.state.latest()?.unit.id ?? null);
  protected readonly block = loadBlock(this.unit, () => this.fetch());
  protected readonly data = computed(() => {
    const load = this.block.load();
    return load.kind === 'ready' ? load.data : null;
  });

  private fetch(): Observable<Ranking> {
    const months = (this.state.latest()?.availablePeriods ?? [])
      .filter((period) => period.type === 'MONTH' && period.isEnded)
      .sort((a, b) => b.startDate.localeCompare(a.startDate))
      .flatMap((period) => period.periodId ?? []);
    return this.lastScored(months, []);
  }

  /** `months` are ended months, newest first. The trend of one covers a few months before it, so older ones take another call. */
  private lastScored(
    months: string[],
    unscored: DepartmentEvaluationTrendPoint[],
  ): Observable<Ranking> {
    if (months.length === 0) return of({ scored: null, unscored });
    return this.evaluations.departmentDashboard(months[0]).pipe(
      switchMap((dashboard) => {
        const { trend } = dashboard.performance;
        const index = trend.map((point) => point.average !== null).lastIndexOf(true);
        const missing = [...trend.slice(index + 1), ...unscored];
        if (index < 0) {
          const seen = new Set(trend.map((point) => point.periodId));
          return this.lastScored(
            months.slice(1).filter((id) => !seen.has(id)),
            missing,
          );
        }
        const { periodId } = trend[index];
        return periodId === months[0]
          ? of({ scored: dashboard, unscored: missing })
          : this.evaluations
              .departmentDashboard(periodId)
              .pipe(map((scored) => ({ scored, unscored: missing })));
      }),
    );
  }

  protected month(code: string): string {
    return this.monthLabel(`${code}-01`);
  }

  protected tiers(scored: DepartmentEvaluationDashboard): string {
    return scored.tierDistribution.tiers
      .filter((tier) => tier.count > 0)
      .map((tier) => `${tier.tierCode}: ${this.number(tier.count)}`)
      .join(' · ');
  }
}
