import { Directive, input } from '@angular/core';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { WorkListItem } from '../../core/work.models';
import { StatusBadgeTone } from '../../shared/ui';
import { dateOnly } from '../work-board/work-board.utils';
import {
  ACTION_ICON,
  actionOf,
  daysUntil,
  isClosed,
  KPI_TONE,
  stateOf,
  WorkAction,
} from './my-work.utils';

/** The words of one work, shared by the table and the board so both always say the same thing. */
@Directive()
export abstract class WorkDisplay extends LocalizedComponent {
  /** `YYYY-MM-DD`, the business day. */
  readonly today = input.required<string>();
  /** The signed-in employee; decides which button a work gets. */
  readonly me = input.required<string | null>();

  protected readonly icon = ACTION_ICON;
  protected readonly isClosed = isClosed;

  protected action(work: WorkListItem): WorkAction {
    return actionOf(work, this.me());
  }

  protected name(work: WorkListItem): string {
    return work.customerName || work.title;
  }

  protected hasCustomer(work: WorkListItem): boolean {
    return !!(work.customerName || work.customerCif || work.customerPhone);
  }

  protected state(work: WorkListItem): { tone: StatusBadgeTone; label: string } {
    const { key, tone } = stateOf(work, this.today());
    return { tone, label: this.localization.myWork.state[key] };
  }

  protected outcome(work: WorkListItem): string {
    return this.localization.myWork.outcome[work.outcome ?? 'SUCCESS'];
  }

  protected day(value: string): string {
    return this.i18n.formatDate(dateOnly(value));
  }

  protected relative(day: string): string {
    const days = daysUntil(day, this.today());
    const text = this.localization.myWork.relative;
    if (days === 0) return text.today;
    if (days === 1) return text.tomorrow;
    return this.i18n.translate(days < 0 ? 'myWork.relative.late' : 'myWork.relative.left', {
      count: Math.abs(days),
    });
  }

  /** Null when there is nothing for Core to confirm yet: the cell then says so in plain text. */
  protected kpi(work: WorkListItem): { tone: StatusBadgeTone; label: string; why: string } | null {
    const kpi = work.kpi;
    if (!kpi || (kpi.status === 'WAITING_CORE' && kpi.totalCount === 0)) return null;
    return {
      tone: KPI_TONE[kpi.status],
      label: this.localization.myWork.kpi[kpi.status],
      why: this.kpiReason(work),
    };
  }

  private kpiReason(work: WorkListItem): string {
    const kpi = work.kpi!;
    const reasons: Readonly<Record<string, string>> = this.localization.myWork.codeReason;
    switch (kpi.status) {
      case 'NEEDS_REVIEW':
        return reasons[kpi.reason ?? ''] ?? this.localization.myWork.codeReason.OTHER;
      case 'WAITING_CORE':
        return kpi.reason
          ? this.localization.myWork.kpiLate
          : this.localization.myWork.kpiWaitingFile;
      case 'NOT_APPLICABLE':
        return '';
      default:
        return this.i18n.translate('myWork.kpiMatched', {
          matched: kpi.matchedCount,
          total: kpi.totalCount,
        });
    }
  }
}
