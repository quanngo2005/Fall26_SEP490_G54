import { Component, input, output } from '@angular/core';
import { SalesDashboardDisplay } from '../sales-dashboard/sales-dashboard-display';
import { BlockLoad } from './block-load';

/** Loading and error state of one block. */
@Component({
  selector: 'app-unit-block-status',
  template: `
    @let current = load();
@if (current.kind === 'loading') {
  <p class="muted" role="status" aria-busy="true">{{localization.unitDashboard.blockLoading}}</p>
} @else if (current.kind === 'error') {
  <div role="alert">
    <p>{{localization.unitDashboard.blockError}}</p>
    @if (current.trace) {
      <p class="muted">{{message('trace', { id: current.trace })}}</p>
    }
    <button class="control" type="button" (click)="retry.emit()">
      {{localization.salesDashboard.retry}}
    </button>
  </div>
}
  `,
  styleUrl: '../sales-dashboard/_sales-panel.scss',
})
export class UnitBlockStatusComponent extends SalesDashboardDisplay {
  readonly load = input.required<BlockLoad<unknown>>();
  readonly retry = output<void>();
}
