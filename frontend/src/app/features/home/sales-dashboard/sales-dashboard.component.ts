import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { catchError, map, of, startWith, Subject, switchMap } from 'rxjs';
import {
  SalesDashboard,
  SalesKpiFilter,
  SalesKpiStatus,
  SalesScopeName,
  SalesWorkTiming,
} from '../../../core/sales-dashboard.models';
import { SalesDashboardService } from '../../../core/sales-dashboard.service';
import { StatusBadgeComponent } from '../../../shared/ui/status-badge.component';
import { saveFile } from '../../performance-dashboard/performance-page';
import { SalesActivityComponent } from './sales-activity.component';
import { isVolumeKpi, SalesDashboardDisplay, traceId } from './sales-dashboard-display';
import { SalesInsightsComponent } from './sales-insights.component';
import { SalesKpiDrawerComponent } from './sales-kpi-drawer.component';
import { SalesKpiTableComponent } from './sales-kpi-table.component';
import { SalesPriorityComponent } from './sales-priority.component';

type DashboardState =
  | { kind: 'loading' | 'forbidden' }
  | { kind: 'ready'; data: SalesDashboard }
  | { kind: 'error'; trace: string | null };

@Component({
  selector: 'app-sales-dashboard',
  imports: [
    SalesActivityComponent,
    SalesInsightsComponent,
    SalesKpiDrawerComponent,
    SalesKpiTableComponent,
    SalesPriorityComponent,
    StatusBadgeComponent,
  ],
  templateUrl: './sales-dashboard.component.html',
  styleUrl: './sales-dashboard.component.scss',
})
export class SalesDashboardComponent extends SalesDashboardDisplay {
  private readonly api = inject(SalesDashboardService);
  private readonly reload = new Subject<void>();
  private opener: HTMLButtonElement | null = null;

  protected readonly state = toSignal(
    this.reload.pipe(
      startWith(undefined),
      switchMap(() =>
        this.api.get().pipe(
          map((data): DashboardState => ({ kind: 'ready', data })),
          catchError((error: unknown) =>
            of<DashboardState>(
              error instanceof HttpErrorResponse && error.status === 403
                ? { kind: 'forbidden' }
                : { kind: 'error', trace: traceId(error) },
            ),
          ),
          startWith<DashboardState>({ kind: 'loading' }),
        ),
      ),
    ),
    { requireSync: true },
  );

  protected readonly scope = signal<SalesScopeName>('MONTH');
  /** Reset to the attention KPIs whenever the dashboard is (re)loaded. */
  protected readonly kpiFilter = signal<SalesKpiFilter>('ATTENTION');
  protected readonly workTiming = signal<SalesWorkTiming | null>(null);
  protected readonly selectedKpiId = signal<string | null>(null);
  private readonly data = computed(() => {
    const state = this.state();
    return state.kind === 'ready' ? state.data : null;
  });
  protected readonly month = computed(() =>
    this.data()?.scopes.find((scope) => scope.scope === 'MONTH'),
  );
  protected readonly lateBusinessSources = computed(() => [
    ...new Set(
      this.month()
        ?.kpis.filter((kpi) => kpi.isPartial && isVolumeKpi(kpi))
        .map((kpi) => kpi.source),
    ),
  ]);
  protected readonly currentScope = computed(() =>
    this.data()?.scopes.find((scope) => scope.scope === this.scope()),
  );
  protected readonly selectedKpi = computed(() =>
    this.currentScope()?.kpis.find((kpi) => kpi.kpiId === this.selectedKpiId()),
  );
  protected readonly rateDifference = computed(() => {
    const overview = this.data()?.overview;
    if (overview?.closedBusinessRate == null || overview.expectedRate == null) return null;
    return overview.closedBusinessRate - overview.expectedRate;
  });

  protected readonly exporting = signal(false);
  protected readonly exportFailed = signal(false);

  protected exportReport(periodId: string, periodCode: string): void {
    this.exporting.set(true);
    this.exportFailed.set(false);
    this.api.export(periodId).subscribe({
      next: (blob) => {
        saveFile(blob, `dashboard-ca-nhan-${periodCode}.xlsx`);
        this.exporting.set(false);
      },
      error: () => {
        this.exportFailed.set(true);
        this.exporting.set(false);
      },
    });
  }

  protected retry(): void {
    this.kpiFilter.set('ATTENTION');
    this.reload.next();
  }

  protected toggleWorkTiming(timing: SalesWorkTiming, works: HTMLElement): void {
    this.workTiming.update((active) => (active === timing ? null : timing));
    this.jumpTo(works);
  }

  /** UX-03: one status from the month summary replaces the table filter on the month tab. */
  protected filterByStatus(status: SalesKpiStatus, table: HTMLElement): void {
    this.scope.set('MONTH');
    this.kpiFilter.set(status);
    this.jumpTo(table);
  }

  protected jumpTo(target: HTMLElement): void {
    target.focus({ preventScroll: true });
    target.scrollIntoView({ block: 'start' });
  }

  protected openKpi(selection: { kpiId: string; opener: HTMLButtonElement }): void {
    this.opener = selection.opener;
    this.selectedKpiId.set(selection.kpiId);
  }

  protected closeKpi(): void {
    this.selectedKpiId.set(null);
    this.opener?.focus();
    this.opener = null;
  }
}
