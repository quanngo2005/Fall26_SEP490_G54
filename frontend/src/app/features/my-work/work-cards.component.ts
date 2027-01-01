import { Component, computed, input, output, signal } from '@angular/core';
import { WorkColumn, WorkColumnCount, WorkListItem } from '../../core/work.models';
import { LayoutIconComponent } from '../../shared/layout';
import { StatusBadgeComponent } from '../../shared/ui';
import { daysUntil, Timing, timingOf, WorkActionEvent } from './my-work.utils';
import { WorkDisplay } from './work-display.directive';

export type BoardColumns = Readonly<Record<WorkColumn, readonly WorkListItem[]>>;

const COLUMNS: readonly { key: WorkColumn; icon: string }[] = [
  { key: 'NEW', icon: 'clock' },
  { key: 'DOING', icon: 'tasks' },
  { key: 'REVIEW', icon: 'check' },
  { key: 'CLOSED', icon: 'lock' },
];

/** M1 by column. Late is a mark on the card, not a column; the late cards come first. */
@Component({
  selector: 'app-work-cards',
  imports: [LayoutIconComponent, StatusBadgeComponent],
  templateUrl: './work-cards.component.html',
  styleUrls: ['./work-cards.component.scss', './work-cards.component.part2.scss'],
})
export class WorkCardsComponent extends WorkDisplay {
  readonly columns = input.required<BoardColumns>();
  readonly counts = input.required<readonly WorkColumnCount[]>();
  /** The manager's board names the employee on each card. */
  readonly team = input(false);
  readonly selectedId = input<string | null>(null);
  readonly busy = input(false);
  readonly act = output<WorkActionEvent>();
  readonly more = output<WorkColumn>();

  /** The one column a narrow screen shows. */
  protected readonly current = signal<WorkColumn>('DOING');
  protected readonly folded = signal<ReadonlySet<WorkColumn>>(new Set<WorkColumn>(['CLOSED']));

  protected readonly view = computed(() =>
    COLUMNS.map((column) => {
      const count = this.counts().find((c) => c.column === column.key);
      const works = this.columns()[column.key];
      const timed = column.key === 'NEW' || column.key === 'DOING';
      return {
        ...column,
        works,
        total: count?.total ?? 0,
        left: Math.max(0, (count?.total ?? 0) - works.length),
        folded: this.folded().has(column.key),
        bar: timed && count ? barOf(count) : [],
      };
    }),
  );

  protected returnedLine(work: WorkListItem): string {
    const reason = work.latestSubmission?.returnReason;
    const returned = this.localization.myWork.returned;
    return reason ? `${returned}: ${reason}` : returned;
  }

  protected toggle(key: WorkColumn): void {
    this.folded.update((folded) => {
      const next = new Set(folded);
      if (!next.delete(key)) next.add(key);
      return next;
    });
  }

  protected timing(work: WorkListItem): Timing | '' {
    return work.column === 'REVIEW' || work.column === 'CLOSED' ? '' : timingOf(work, this.today());
  }

  protected service(work: WorkListItem): string {
    return [work.workTypeName ?? this.localization.myWork.noType, work.campaignCode]
      .filter(Boolean)
      .join(' · ');
  }

  protected dateLine(work: WorkListItem): string {
    const text = this.localization.myWork;
    if (work.column === 'CLOSED') {
      return `${text.closedOn} ${this.i18n.formatDate(work.completedAt ?? work.updatedAt)}`;
    }
    const sent = work.latestSubmission;
    if (work.column === 'REVIEW' && sent) {
      const waited = -daysUntil(this.i18n.formatDate(sent.submittedAt, 'YYYY-MM-DD'), this.today());
      const wait =
        waited > 0 ? this.i18n.translate('myWork.waited', { count: waited }) : text.relative.today;
      return `${text.sentOn} ${this.i18n.formatDate(sent.submittedAt, 'DD/MM')} · ${wait}`;
    }
    const due = work.effectiveDeadline;
    if (!due) return text.noDue;
    const label = sent?.status === 'UNDER_REVIEW' ? text.resubmitBy : text.due;
    return `${label} ${this.day(due)} · ${this.relative(due)}`;
  }

  protected run(event: Event, work: WorkListItem): void {
    event.stopPropagation();
    this.act.emit({ work, action: this.action(work) });
  }

  protected open(work: WorkListItem): void {
    this.act.emit({ work, action: 'view' });
  }
}

function barOf(count: WorkColumnCount): { timing: Timing; count: number }[] {
  const parts: { timing: Timing; count: number }[] = [
    { timing: 'late', count: count.late },
    { timing: 'today', count: count.today },
    { timing: 'next', count: count.next },
    { timing: 'none', count: count.noDate },
  ];
  return parts.filter((part) => part.count > 0);
}
