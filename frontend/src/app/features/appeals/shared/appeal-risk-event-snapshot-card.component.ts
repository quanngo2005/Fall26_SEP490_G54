import { Component, input } from '@angular/core';
import { AppealRiskEvent } from '../../../core/appeal.models';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { AppDatePipe } from '../../../shared/pipes';
import { StatusBadgeComponent, StatusBadgeTone } from '../../../shared/ui';

const SEVERITY_TONE: Readonly<Record<string, StatusBadgeTone>> = {
  CRITICAL: 'danger',
  HIGH: 'danger',
  MEDIUM: 'warning',
  LOW: 'info',
};

@Component({
  selector: 'app-appeal-risk-event-snapshot-card',
  imports: [AppDatePipe, StatusBadgeComponent],
  template: `
    <section class="snapshot-card snapshot-card--risk">
  <header class="snapshot-card__header">
    <div class="snapshot-card__title-group">
      <span class="snapshot-card__eyebrow">{{localization.appeals.type.RISK_EVENT}}</span>
      <h3 class="snapshot-card__title">
        {{riskEvent().code}}
        <span class="snapshot-card__subtitle">— {{riskEvent().eventType}}</span>
      </h3>
    </div>
    <div class="snapshot-card__badges">
      <app-status-badge [tone]="severityTone(riskEvent().severity)">
        {{riskEvent().severity}}
      </app-status-badge>
      <app-status-badge [tone]="riskEvent().status === 'REVERSED' ? 'success' : 'neutral'">
        {{riskEvent().status}}
      </app-status-badge>
    </div>
  </header>

  <dl class="snapshot-grid">
    <div>
      <dt>{{localization.appeals.detail.riskPenalty}}</dt>
      <dd class="penalty-value">-{{riskEvent().penaltyPoints}}</dd>
    </div>
    <div>
      <dt>{{localization.appeals.detail.riskOccurredAt}}</dt>
      <dd>{{riskEvent().occurredAt | appDate: 'dd/MM/yyyy'}}</dd>
    </div>
    <div>
      <dt>{{localization.appeals.detail.riskRecordedBy}}</dt>
      <dd>{{riskEvent().recordedByName || '—'}}</dd>
    </div>
    @if (riskEvent().workCode) {
      <div>
        <dt>{{localization.appeals.detail.riskRelatedWork}}</dt>
        <dd class="mono">{{riskEvent().workCode}}</dd>
      </div>
    }
  </dl>

  <div class="snapshot-section">
    <h4 class="snapshot-section__title">{{localization.appeals.detail.riskDescription}}</h4>
    <p class="snapshot-body">{{riskEvent().description || '—'}}</p>
  </div>

  @if (riskEvent().reversedAt) {
    <div class="snapshot-reversal">
      <strong>{{localization.appeals.detail.riskReversedLabel}}</strong>
      <span>{{riskEvent().reversedAt | appDate: 'dd/MM/yyyy HH:mm'}}</span>
      @if (riskEvent().reversalReason) {
        <p>{{riskEvent().reversalReason}}</p>
      }
    </div>
  }
</section>
  `,
  styleUrls: ['./appeal-snapshot-cards.scss'],
})
export class AppealRiskEventSnapshotCardComponent extends LocalizedComponent {
  readonly riskEvent = input.required<AppealRiskEvent>();

  protected severityTone(severity: string): StatusBadgeTone {
    return SEVERITY_TONE[severity] ?? 'neutral';
  }
}
