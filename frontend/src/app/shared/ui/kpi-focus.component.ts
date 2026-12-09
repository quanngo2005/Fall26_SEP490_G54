import { Component, input, ViewEncapsulation } from '@angular/core';
import type { FocusKpiSummary } from '../../core/evaluation.models';

/** Panel listing the focus KPIs of a period; renders nothing when there are none. */
@Component({
  selector: 'app-kpi-focus',
  template: `
    @if (kpis().length > 0) {
  <section class="side-card focus-kpi-panel" role="note">
    <h2 class="side-card-title">{{title()}}</h2>
    <div class="focus-kpi-chips">
      @for (kpi of kpis(); track kpi.id) {
        <span class="focus-kpi-chip"
          ><strong>{{kpi.code}}</strong> Â· {{kpi.name}}</span
        >
      }
    </div>
  </section>
}
  `,
  styleUrls: ['./side-cards.scss'],
  encapsulation: ViewEncapsulation.None,
  styles: `
    :host {
      display: block;
    }
    .focus-kpi-chips {
      display: flex;
      flex-wrap: wrap;
      gap: 6px;
      min-width: 0;
    }
    .focus-kpi-chip {
      display: inline-flex;
      align-items: center;
      gap: 4px;
      padding: 3px 8px;
      border-radius: 999px;
      font-size: 12px;
      background: #fef9c3;
      border: 1px solid #fde68a;
      color: #854d0e;
    }
  `,
})
export class KpiFocusComponent {
  readonly title = input.required<string>();
  readonly kpis = input.required<readonly FocusKpiSummary[]>();
}
