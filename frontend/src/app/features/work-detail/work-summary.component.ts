import { Component, computed, input, output } from '@angular/core';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { SubmissionDetail } from '../../core/result-submission.models';
import { WorkDetail, WorkRiskEvent } from '../../core/work.models';
import { LayoutIconComponent } from '../../shared/layout';
import { StatusBadgeComponent, StatusBadgeTone } from '../../shared/ui';
import { daysUntil, KPI_TONE, STATE_TONE } from '../my-work/my-work.utils';
import { dateOnly } from '../work-board/work-board.utils';
import {
  hasKpiToShow,
  isOpen,
  isReturned,
  isStopped,
  liveCodes,
  panelState,
  reminderOf,
  SUBMISSION_TONE,
  waitingCodes,
  wrongCodes,
} from './work-panel.utils';

const SOON_DAYS = 2;
const SEVERITY_TONE: Readonly<Record<WorkRiskEvent['severity'], StatusBadgeTone>> = {
  LOW: 'neutral',
  MEDIUM: 'warning',
  HIGH: 'danger',
  CRITICAL: 'danger',
};

/** The top of the work panel: time left, the three statuses, one reminder, risk events and what is still missing. */
@Component({
  selector: 'app-work-summary',
  imports: [LayoutIconComponent, StatusBadgeComponent],
  templateUrl: './work-summary.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    './work-panel.scss',
    './work-summary.component.scss',
  ],
})
export class WorkSummaryComponent extends LocalizedComponent {
  readonly work = input.required<WorkDetail>();
  readonly submissions = input.required<readonly SubmissionDetail[]>();
  readonly latest = input.required<SubmissionDetail | null>();
  /** `YYYY-MM-DD`, the business day. */
  readonly today = input.required<string>();
  readonly isAssignee = input.required<boolean>();
  readonly reopen = output<void>();

  protected readonly severityTone = SEVERITY_TONE;
  protected readonly stopped = computed(() => isStopped(this.work()));
  protected readonly reminder = computed(() =>
    reminderOf(this.work(), this.latest(), this.today()),
  );
  protected readonly risks = computed(() =>
    isOpen(this.work()) ? (this.work().riskEvents ?? []) : [],
  );

  protected readonly time = computed(() => {
    const work = this.work();
    const date = work.effectiveDeadline;
    if (!isOpen(work) || !date) return null;
    const days = daysUntil(date, this.today());
    const key = days < 0 ? 'late' : days === 0 ? 'today' : 'left';
    return {
      tone: days < 0 ? 'late' : days <= SOON_DAYS ? 'soon' : 'ok',
      text: this.i18n.translate(`workPanel.time.${key}`, { count: Math.abs(days) }),
      due: this.i18n.translate(
        isReturned(work, this.latest()) ? 'workPanel.time.more' : 'workPanel.time.due',
        { date: this.day(date) },
      ),
    };
  });

  protected readonly state = computed(() => {
    const key = panelState(this.work(), this.today());
    return { tone: STATE_TONE[key], label: this.localization.myWork.state[key] };
  });

  protected readonly submission = computed(() => {
    const names: Readonly<Record<string, string>> = this.localization.workPanel.submission;
    const status = this.latest()?.status ?? 'NONE';
    return { tone: SUBMISSION_TONE[status] ?? 'neutral', label: names[status] ?? status };
  });

  protected readonly kpi = computed(() => {
    const kpi = this.work().kpi;
    return hasKpiToShow(kpi)
      ? { tone: KPI_TONE[kpi.status], label: this.localization.myWork.kpi[kpi.status] }
      : null;
  });

  protected readonly core = computed(() => {
    const work = this.work();
    if (work.kpi?.status !== 'WAITING_CORE' || !hasKpiToShow(work.kpi)) return null;
    return work.coreDataThrough
      ? this.i18n.translate('workPanel.coreThrough', { date: this.day(work.coreDataThrough) })
      : this.localization.workPanel.coreNone;
  });

  protected readonly outcome = computed(
    () => this.localization.myWork.outcome[this.work().outcome ?? 'SUCCESS'],
  );

  /** What an open work still needs before it can be submitted. */
  protected readonly needs = computed(() => {
    const work = this.work();
    if (!isOpen(work)) return [];
    const text = this.localization.workPanel.need;
    const sent = this.submissions().filter((item) => item.status !== 'WITHDRAWN');
    const proof = liveCodes(work).length > 0 || sent.some((item) => item.evidences.length > 0);
    return [
      ...(work.relatedKpis?.length
        ? [{ name: text.value, ok: sent.some((item) => item.metrics.length > 0) }]
        : []),
      { name: text.proof, ok: proof },
    ];
  });

  protected readonly wrong = computed(() => {
    const code = wrongCodes(this.work())[0];
    if (!code) return null;
    const key = code.reason === 'PRODUCT_MISMATCH' ? 'PRODUCT_MISMATCH' : 'CUSTOMER_MISMATCH';
    return {
      title: this.i18n.translate(`workPanel.remind.wrong.${key}`, { code: code.transactionCode }),
      core: code.coreWorkTypeName
        ? this.i18n.translate('workPanel.remind.coreSays', {
            core: code.coreWorkTypeName,
            work: this.work().workTypeName ?? '',
          })
        : '',
    };
  });

  protected readonly returned = computed(() => {
    const date = this.latest()?.resubmitDeadline;
    return date
      ? this.i18n.translate('workPanel.remind.returnedBy', {
          date: this.day(date),
          relative: this.relative(date),
        })
      : this.localization.workPanel.remind.returnedOpen;
  });
  protected readonly returnedLate = computed(
    () => (this.latest()?.resubmitDeadline ?? this.today()) < this.today(),
  );

  protected readonly partial = computed(() => {
    const kpi = this.work().kpi;
    const waiting = waitingCodes(this.work())[0];
    return {
      title: this.i18n.translate('workPanel.remind.partial', {
        matched: kpi?.matchedCount ?? 0,
        total: kpi?.totalCount ?? 0,
      }),
      wait: waiting
        ? this.i18n.translate('workPanel.remind.partialWait', { code: waiting.transactionCode })
        : '',
    };
  });

  protected readonly submittedText = computed(() => {
    const text = this.localization.workPanel.remind;
    return liveCodes(this.work()).length > 0 ? text.submittedCode : text.submitted;
  });

  protected readonly overdueText = computed(() =>
    this.i18n.translate('workPanel.remind.overdue', {
      count: -daysUntil(this.work().effectiveDeadline ?? this.today(), this.today()),
    }),
  );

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

  protected riskName(event: WorkRiskEvent): string {
    const names: Readonly<Record<string, string>> = this.localization.riskEvents.types;
    return names[event.eventType] ?? event.eventType;
  }
}
