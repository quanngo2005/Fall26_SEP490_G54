import { Component, input } from '@angular/core';
import { AppealDetail } from '../../../core/appeal.models';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { AppDatePipe, AppNumberPipe } from '../../../shared/pipes';
import { StatusBadgeComponent, StatusBadgeTone } from '../../../shared/ui';

const TX_TONE: Readonly<Record<string, StatusBadgeTone>> = {
  MATCHED: 'success',
  NOT_MATCHED: 'danger',
  IN_REVIEW: 'warning',
};

@Component({
  selector: 'app-appeal-work-snapshot-card',
  imports: [AppDatePipe, AppNumberPipe, StatusBadgeComponent],
  template: `
    <section class="snapshot-card snapshot-card--work">
  <header class="snapshot-card__header">
    <div class="snapshot-card__title-group">
      <span class="snapshot-card__eyebrow">{{localization.appeals.type.WORK}}</span>
      <h3 class="snapshot-card__title">
        {{appeal().workCode || '—'}}
        @if (appeal().workTitle) {
          <span class="snapshot-card__subtitle">— {{appeal().workTitle}}</span>
        }
      </h3>
    </div>
    @if (appeal().submittedToHoAt) {
      <app-status-badge tone="success">{{localization.appeals.detail.hoSyncedBadge}}</app-status-badge>
    }
  </header>

  <dl class="snapshot-grid">
    <div>
      <dt>{{localization.appeals.detail.workType}}</dt>
      <dd>{{appeal().workTypeName || '—'}}</dd>
    </div>
    <div>
      <dt>{{localization.appeals.detail.productCode}}</dt>
      <dd>{{appeal().workProductCode || '—'}}</dd>
    </div>
    <div>
      <dt>{{localization.appeals.detail.customerName}}</dt>
      <dd>{{appeal().workCustomerName || '—'}}</dd>
    </div>
    <div>
      <dt>{{localization.appeals.detail.customerCif}}</dt>
      <dd class="mono">{{appeal().workCustomerCif || '—'}}</dd>
    </div>
    <div>
      <dt>{{localization.appeals.detail.targetValue}}</dt>
      <dd>
        {{appeal().workTargetValue !== null ? (appeal().workTargetValue | appNumber) : '—'}}
      </dd>
    </div>
    @if (appeal().submittedToHoAt) {
      <div>
        <dt>{{localization.appeals.detail.submittedToHoAt}}</dt>
        <dd>{{appeal().submittedToHoAt | appDate: 'dd/MM/yyyy HH:mm'}}</dd>
      </div>
    }
  </dl>

  @if (appeal().workKpis && appeal().workKpis!.length > 0) {
    <div class="snapshot-section">
      <h4 class="snapshot-section__title">{{localization.appeals.detail.linkedKpis}}</h4>
      <div class="kpi-chips">
        @for (kpi of appeal().workKpis!; track kpi.kpiDefinitionId) {
          <span class="kpi-chip">
            <strong>{{kpi.kpiCode}}</strong> {{kpi.kpiName}} (×{{kpi.multiplier}})
          </span>
        }
      </div>
    </div>
  }

  <div class="snapshot-section">
    <h4 class="snapshot-section__title">{{localization.appeals.detail.coreReconciliation}}</h4>
    @if (appeal().transactions.length === 0) {
      <p class="snapshot-empty">{{localization.appeals.detail.noCoreTransactions}}</p>
    } @else {
      <div class="tx-table-wrap">
        <table class="tx-table">
          <thead>
            <tr>
              <th>{{localization.appeals.detail.txCode}}</th>
              <th>{{localization.appeals.detail.txCoreCif}}</th>
              <th>{{localization.appeals.detail.txProduct}}</th>
              <th>{{localization.appeals.detail.txAmount}}</th>
              <th>{{localization.appeals.detail.txStatus}}</th>
              <th>{{localization.appeals.detail.txReason}}</th>
            </tr>
          </thead>
          <tbody>
            @for (tx of appeal().transactions; track tx.transactionCode) {
              <tr [class.tx-row--mismatch]="tx.status !== 'MATCHED'">
                <td class="mono">{{tx.transactionCode}}</td>
                <td class="mono">{{tx.coreCustomerCif || '—'}}</td>
                <td>{{tx.productCode || '—'}}</td>
                <td>
                  {{tx.amount !== null && tx.amount !== undefined ? (tx.amount | appNumber) : '—'}}
                </td>
                <td>
                  <app-status-badge [tone]="txTone(tx.status)">{{tx.status}}</app-status-badge>
                </td>
                <td>{{tx.reason || '—'}}</td>
              </tr>
            }
          </tbody>
        </table>
      </div>
    }
  </div>
</section>
  `,
  styleUrls: ['./appeal-snapshot-cards.scss'],
})
export class AppealWorkSnapshotCardComponent extends LocalizedComponent {
  readonly appeal = input.required<AppealDetail>();

  protected txTone(status: string): StatusBadgeTone {
    return TX_TONE[status] ?? 'neutral';
  }
}
