import { Component, computed, input, output } from '@angular/core';
import { WorkGroup, WorkListItem } from '../../core/work.models';
import { LayoutIconComponent } from '../../shared/layout';
import { AppDatePipe } from '../../shared/pipes';
import { StatusBadgeComponent } from '../../shared/ui';
import { timingOf, WorkActionEvent } from './my-work.utils';
import { WorkDisplay } from './work-display.directive';

interface RowGroup {
  key: WorkGroup | null;
  works: WorkListItem[];
}

const GROUP_ICON: Readonly<Record<WorkGroup, string>> = {
  FIX: 'pen',
  LATE: 'bell',
  TODAY: 'calendar',
  NEXT: 'tasks',
  WON: 'check',
  LOST: 'close',
};

/** The table of M1. The server already ordered the rows by group, so a page only has to be cut where the group changes. */
@Component({
  selector: 'app-work-rows',
  imports: [AppDatePipe, LayoutIconComponent, StatusBadgeComponent],
  templateUrl: './work-rows.component.html',
  styleUrl: './work-rows.component.scss',
})
export class WorkRowsComponent extends WorkDisplay {
  readonly works = input.required<readonly WorkListItem[]>();
  /** `groups`: split by group; `team`: with source and assignee; `results`: what was sent and when. */
  readonly layout = input<'groups' | 'plain' | 'team' | 'results'>('plain');
  readonly groupCounts = input<Partial<Record<WorkGroup, number>>>({});
  readonly showOutcome = input(false);
  readonly selectedId = input<string | null>(null);
  readonly act = output<WorkActionEvent>();

  protected readonly groupIcon = GROUP_ICON;
  protected readonly groups = computed<RowGroup[]>(() => {
    if (this.layout() !== 'groups') return [{ key: null, works: [...this.works()] }];
    const groups: RowGroup[] = [];
    for (const work of this.works()) {
      const key = work.group ?? 'NEXT';
      const last = groups.at(-1);
      if (last?.key === key) last.works.push(work);
      else groups.push({ key, works: [work] });
    }
    return groups;
  });

  protected timing(work: WorkListItem): string {
    return this.isClosed(work) || work.column === 'REVIEW' ? '' : timingOf(work, this.today());
  }

  protected open(work: WorkListItem): void {
    this.act.emit({ work, action: 'view' });
  }

  protected run(event: Event, work: WorkListItem): void {
    event.stopPropagation();
    this.act.emit({ work, action: this.action(work) });
  }
}
