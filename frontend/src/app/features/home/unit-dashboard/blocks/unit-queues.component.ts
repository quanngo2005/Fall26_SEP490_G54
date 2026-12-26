import { Component, computed, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BlockLoad } from '../block-load';
import { UnitBlockStatusComponent } from '../unit-block-status.component';
import { UnitDashboardDisplay } from '../unit-dashboard-display';
import { UnitQueue, UnitQueueKey, UnitQueues } from '../unit-queues.service';

/** Where each queue is worked on, already narrowed to its state when that page can be. */
const LINKS: Record<UnitQueueKey, { path: string; query?: Record<string, string> }> = {
  verifications: { path: '/review-verify' },
  notMatched: { path: '/reconciliations', query: { status: 'NOT_MATCHED' } },
  inReview: { path: '/reconciliations', query: { status: 'IN_REVIEW' } },
  appeals: { path: '/appeals/department' },
  returned: { path: '/my-work', query: { view: 'monitor' } },
  overdue: { path: '/my-work', query: { view: 'monitor' } },
  rankings: { path: '/branch-performance/evaluations' },
  campaigns: { path: '/campaigns/approval' },
  kpis: { path: '/kpi-definitions' },
  profiles: { path: '/evaluation-profiles' },
  workTypes: { path: '/work-types' },
  branchAppeals: { path: '/appeals/department' },
};

/** Work that waits for the manager now, whatever period the page shows. */
@Component({
  selector: 'app-unit-queues',
  imports: [RouterLink, UnitBlockStatusComponent],
  templateUrl: './unit-queues.component.html',
  styleUrl: '../_unit-rows.scss',
})
export class UnitQueuesComponent extends UnitDashboardDisplay {
  readonly load = input.required<BlockLoad<UnitQueues>>();
  readonly retry = output<void>();

  protected readonly links = LINKS;
  protected readonly groups = computed(() => {
    const load = this.load();
    if (load.kind !== 'ready') return [];
    const text = this.localization.unitDashboard;
    const { waiting, watched } = load.data;
    if (!this.state.isBranch()) {
      return [
        { title: this.totalLabel(waiting), queues: waiting },
        { title: text.watched, queues: watched },
      ];
    }
    const appeals = waiting.filter((queue) => queue.key === 'branchAppeals');
    const approvals = waiting.filter((queue) => queue.key !== 'branchAppeals');
    return [
      { title: this.unitMessage('approvals', { count: this.sum(approvals) }), queues: approvals },
      {
        title: this.unitMessage('secondLevelAppeals', { count: this.sum(appeals) }),
        queues: appeals,
      },
    ];
  });

  private totalLabel(queues: UnitQueue[]): string {
    return this.unitMessage('waitingTotal', { count: this.sum(queues) });
  }

  private sum(queues: UnitQueue[]): string {
    return this.number(queues.reduce((total, queue) => total + queue.count, 0));
  }
}
