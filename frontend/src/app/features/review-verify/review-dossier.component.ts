import { Component, computed, input, linkedSignal, output } from '@angular/core';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { VerificationDecisionPayload } from '../../core/verification.models';
import { StatusBadgeComponent } from '../../shared/ui';
import { KPI_TONE, STATE_TONE } from '../my-work/my-work.utils';
import { dateOnly } from '../work-board/work-board.utils';
import { CustomerServicesComponent } from '../work-detail/customer-services.component';
import { SubmissionContentComponent } from '../work-detail/submission-content.component';
import { SubmissionVersionsComponent } from '../work-detail/submission-versions.component';
import { WorkCodesComponent } from '../work-detail/work-codes.component';
import {
  hasKpiToShow,
  panelState,
  SUBMISSION_TONE,
  wrongCodes,
} from '../work-detail/work-panel.utils';
import { ReturnFormComponent } from './return-form.component';
import { hasKpi, ReviewRecord } from './review-verify.utils';

/** One submission with what Core says, and the two decisions. */
@Component({
  selector: 'app-review-dossier',
  imports: [
    CustomerServicesComponent,
    ReturnFormComponent,
    StatusBadgeComponent,
    SubmissionContentComponent,
    SubmissionVersionsComponent,
    WorkCodesComponent,
  ],
  templateUrl: './review-dossier.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../work-detail/work-panel.scss',
    './review-dossier.component.scss',
  ],
})
export class ReviewDossierComponent extends LocalizedComponent {
  readonly record = input.required<ReviewRecord>();
  /** Business day, `YYYY-MM-DD`. */
  readonly today = input.required<string>();
  /** The reviewer submitted it. */
  readonly own = input.required<boolean>();
  /** The reviewer may open works. */
  readonly canOpenWork = input.required<boolean>();
  readonly hasNext = input.required<boolean>();
  readonly saving = input(false);
  readonly openWork = output<string>();
  readonly decide = output<VerificationDecisionPayload>();
  readonly next = output<void>();

  /** Another submission always starts without the return form. */
  protected readonly returning = linkedSignal({ source: this.record, computation: () => false });
  protected readonly dossier = computed(() => this.record().dossier);
  protected readonly work = computed(() => this.dossier().work);
  protected readonly workRef = computed(() => ({ id: this.dossier().workId }));
  protected readonly isWaiting = computed(() => this.dossier().status === 'SUBMITTED');
  protected readonly byCore = computed(() => this.record().submission.approvedBy === 'CORE');
  protected readonly countsKpi = computed(() => hasKpi(this.dossier()));

  protected readonly state = computed(() => {
    const key = panelState({ ...this.work(), effectiveDeadline: null }, this.today());
    return { tone: STATE_TONE[key], label: this.localization.myWork.state[key] };
  });
  protected readonly submission = computed(() => {
    const names: Readonly<Record<string, string>> = this.localization.workPanel.submission;
    const status = this.dossier().status;
    return { tone: SUBMISSION_TONE[status] ?? 'neutral', label: names[status] ?? status };
  });
  protected readonly kpi = computed(() => {
    const kpi = this.work().kpi ?? undefined;
    return hasKpiToShow(kpi)
      ? { tone: KPI_TONE[kpi.status], label: this.localization.myWork.kpi[kpi.status] }
      : null;
  });
  protected readonly wrong = computed(() => {
    return wrongCodes(this.work()).map((code) =>
      this.i18n.translate(`workPanel.remind.wrong.${code.reason}`, {
        code: code.transactionCode,
      }),
    );
  });

  protected day(value: string | null): string {
    return value ? this.i18n.formatDate(dateOnly(value)) : this.localization.workPanel.none;
  }

  protected approve(): void {
    this.decide.emit({
      decision: 'APPROVED',
      feedback: null,
      resubmitDeadline: null,
      reasonCategory: null,
    });
  }
}
