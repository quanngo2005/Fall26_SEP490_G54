import { Component, computed, effect, ElementRef, inject, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import { UnitChild } from '../../../../core/unit-dashboard.models';
import { UnitDashboardService } from '../../../../core/unit-dashboard.service';
import { RightDrawerComponent } from '../../../../shared/target/right-drawer/right-drawer.component';
import { BlockLoad, loadBlock } from '../block-load';
import { UnitBlockStatusComponent } from '../unit-block-status.component';
import { UnitDashboardDisplay } from '../unit-dashboard-display';
import { UnitDrawerFormulaComponent } from './unit-drawer-formula.component';
import { UnitDrawerKpiComponent } from './unit-drawer-kpi.component';
import { UnitDrawerListComponent } from './unit-drawer-list.component';
import { UnitDashboard } from '../../../../core/unit-dashboard.models';

/** Drill-down: unit → person → KPI → transactions. Every step is a history entry, so Back returns to the previous one. */
@Component({
  selector: 'app-unit-drawer',
  imports: [
    RightDrawerComponent,
    RouterLink,
    UnitBlockStatusComponent,
    UnitDrawerFormulaComponent,
    UnitDrawerKpiComponent,
    UnitDrawerListComponent,
  ],
  templateUrl: './unit-drawer.component.html',
  styles: `
    @use '../../sales-dashboard/sales-panel';

    .footer {
      display: flex;
      flex-wrap: wrap;
      justify-content: flex-end;
      gap: 4px 16px;
    }
  `,
  host: { '(document:keydown.escape)': 'onEscape($event)' },
})
export class UnitDrawerComponent extends UnitDashboardDisplay {
  private readonly api = inject(UnitDashboardService);
  private readonly element = inject<ElementRef<HTMLElement>>(ElementRef);

  /** Only a unit below the manager's own is loaded; the period is the one on the page. */
  private readonly otherUnit = computed(() => {
    const unitId = this.state.layer()?.unitId;
    const period = this.state.data()?.period.code;
    return unitId && period ? `${unitId}|${period}` : null;
  });
  protected readonly other = loadBlock(this.otherUnit, (key) => {
    const [unitId, period] = key.split('|');
    return this.api.get(unitId, period);
  });
  protected readonly load = computed<BlockLoad<UnitDashboard>>(() => {
    const unitId = this.state.layer()?.unitId;
    const load = unitId ? this.other.load() : this.state.load();
    // Until the request of a newly opened unit starts, the block still holds the unit opened before.
    return unitId && load.kind === 'ready' && load.data.unit.id !== unitId
      ? { kind: 'loading' }
      : load;
  });
  protected readonly unit = computed(() => {
    const load = this.load();
    return load.kind === 'ready' ? load.data : null;
  });
  protected readonly person = computed<UnitChild | null>(
    () => this.unit()?.children.find((child) => child.id === this.state.layer()?.personId) ?? null,
  );
  protected readonly kpi = computed(
    () => this.unit()?.kpis.find((kpi) => kpi.kpiId === this.state.layer()?.kpiId) ?? null,
  );
  protected readonly title = computed(() => {
    const layer = this.state.layer();
    const names = {
      KPI: this.kpi()?.name,
      UNIT: this.unit()?.unit.name,
      PERSON: this.person()?.name,
      FORMULA: this.localization.salesDashboard.formula,
    };
    return (layer && names[layer.kind]) ?? this.localization.unitDashboard.blockLoading;
  });
  protected readonly subtitle = computed(() => {
    const unit = this.unit();
    if (!unit) return null;
    switch (this.state.layer()?.kind) {
      case 'KPI':
        return [this.person()?.name, unit.unit.name].filter(Boolean).join(' · ');
      case 'UNIT':
        return this.unitMessage('staffCount', { count: this.number(unit.unit.salesStaffCount) });
      case 'FORMULA':
        return `${this.localization.salesDashboard.businessRate} · ${unit.unit.name}`;
      default:
        return unit.unit.name;
    }
  });
  /** Period handed to the performance page in the navigation state. */
  protected readonly periodState = computed(() => {
    const periodId = this.unit()?.period.periodId;
    return periodId ? { periodId } : undefined;
  });

  constructor() {
    super();
    let depth = 0;
    effect(() => {
      const count = this.state.view().layers.length;
      untracked(() => {
        if (count > depth) this.focusClose();
        else if (count < depth) this.state.restoreFocus(count);
        depth = count;
      });
    });
  }

  private focusClose(): void {
    queueMicrotask(() =>
      this.element.nativeElement
        .querySelector<HTMLElement>('.drawer-close')
        ?.focus({ preventScroll: true }),
    );
  }

  protected onEscape(event: Event): void {
    if (event.defaultPrevented || !this.state.layer()) return;
    event.preventDefault();
    this.state.close();
  }
}
