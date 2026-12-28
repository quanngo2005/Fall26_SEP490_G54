import { Location } from '@angular/common';
import { computed, inject, Injectable, linkedSignal, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable, toSignal } from '@angular/core/rxjs-interop';
import { NavigationStart, Router } from '@angular/router';
import {
  catchError,
  combineLatest,
  filter,
  map,
  Observable,
  of,
  shareReplay,
  skip,
  startWith,
  Subject,
  switchMap,
  throwError,
} from 'rxjs';
import { RouteStateService, stateValue } from '../../../core/route-state.service';
import { SalesKpiFilter, SalesKpiStatus } from '../../../core/sales-dashboard.models';
import { UnitChild, UnitDashboard, UnitKpi, UnitTrend } from '../../../core/unit-dashboard.models';
import { UnitDashboardService } from '../../../core/unit-dashboard.service';
import { traceId } from '../sales-dashboard/sales-dashboard-display';

/** One step of the drawer. `unitId` null is the manager's own unit; a branch manager also opens the units below. */
export interface UnitDrawerLayer {
  kind: 'KPI' | 'UNIT' | 'PERSON' | 'FORMULA';
  unitId: string | null;
  kpiId?: string;
  personId?: string;
}

/** Everything that comes back when the manager returns to the page; kept in the history entry, never in the address. */
interface UnitView {
  period: string | null;
  kpiId: string | null;
  filter: SalesKpiFilter;
  onlyAtRisk: boolean;
  layers: UnitDrawerLayer[];
  /** History entries opened since the page without a drawer. */
  depth: number;
  scrollY: number;
}

export type UnitLoad =
  | { kind: 'loading' }
  | { kind: 'ready'; data: UnitDashboard }
  | { kind: 'error'; trace: string | null };

const VIEW_KEY = 'unitDashboard';
const EMPTY_VIEW: UnitView = {
  period: null,
  kpiId: null,
  filter: 'ATTENTION',
  onlyAtRisk: false,
  layers: [],
  depth: 0,
  scrollY: 0,
};

/** Selections and data shared by the blocks of one unit dashboard; provided by `UnitDashboardComponent`. */
@Injectable()
export class UnitDashboardState {
  private readonly api = inject(UnitDashboardService);
  private readonly router = inject(Router);
  private readonly location = inject(Location);
  private readonly routeState = inject(RouteStateService);
  private readonly reload = new Subject<void>();
  private readonly openers: (HTMLElement | null)[] = [];

  private readonly current = signal(readView(this.routeState.value(VIEW_KEY)));
  readonly view = this.current.asReadonly();
  private readonly period = computed(() => this.view().period);

  /** Trend of one unit+period, shared by the chart and the "Cách tính" drawer so it loads once per dashboard load. */
  private readonly trendCache = new Map<string, Observable<UnitTrend>>();

  /** A slower answer of the previous period is dropped, so the page never mixes two periods. */
  readonly load = toSignal(
    combineLatest([toObservable(this.period), this.reload.pipe(startWith(undefined))]).pipe(
      switchMap(([period]) => {
        // A fresh dashboard load (including a manual retry) starts a new trend answer for every key.
        this.trendCache.clear();
        return this.api.get(null, period).pipe(
          map((data): UnitLoad => ({ kind: 'ready', data })),
          catchError((error: unknown) => of<UnitLoad>({ kind: 'error', trace: traceId(error) })),
          startWith<UnitLoad>({ kind: 'loading' }),
        );
      }),
    ),
    { initialValue: { kind: 'loading' } satisfies UnitLoad as UnitLoad },
  );

  readonly data = computed(() => {
    const load = this.load();
    return load.kind === 'ready' ? load.data : null;
  });
  /** The last answer, so the page header stays while another period loads. */
  readonly latest = linkedSignal<UnitDashboard | null, UnitDashboard | null>({
    source: this.data,
    computation: (data, previous) => data ?? previous?.value ?? null,
  });
  readonly isBranch = computed(() => this.latest()?.unit.level === 'BRANCH');
  /** The chosen KPI, otherwise the first one that needs attention. */
  readonly selectedKpi = computed(() => {
    const data = this.data();
    const id = this.view().kpiId ?? data?.priorityKpiIds[0];
    return data?.kpis.find((kpi) => kpi.kpiId === id) ?? data?.kpis[0] ?? null;
  });
  readonly priorityKpis = computed(() => pickKpis(this.data()));
  readonly layer = computed(() => this.view().layers.at(-1) ?? null);
  /** "Theo KPI đang chọn" of the support list; choosing a KPI turns it on. */
  readonly supportByKpi = signal(false);

  constructor() {
    this.router.events
      .pipe(
        filter((event) => event instanceof NavigationStart),
        filter((event) => event.navigationTrigger === 'imperative'),
        takeUntilDestroyed(),
      )
      .subscribe(() => this.store(this.view(), true));
    // Back and Forward: the router reports the history entry that is current now.
    this.routeState
      .watchState()
      .pipe(skip(1), takeUntilDestroyed())
      .subscribe((state) => this.current.set(readView(stateValue(state, VIEW_KEY))));
  }

  retry(): void {
    this.reload.next();
  }

  /** Same unit+period requested twice (chart, then "Cách tính") shares one HTTP call; errors are never cached. */
  trend(unitId: string, period: string): Observable<UnitTrend> {
    const key = `${unitId}|${period}`;
    const cached = this.trendCache.get(key);
    if (cached) return cached;
    const shared: Observable<UnitTrend> = this.api.trend(unitId, period).pipe(
      catchError((error: unknown) => {
        // A load in between may already have cleared this entry, or replaced it with a newer request.
        if (this.trendCache.get(key) === shared) this.trendCache.delete(key);
        return throwError(() => error);
      }),
      shareReplay({ bufferSize: 1, refCount: false }),
    );
    this.trendCache.set(key, shared);
    return shared;
  }

  selectPeriod(code: string): void {
    this.go({ ...EMPTY_VIEW, period: code, kpiId: this.view().kpiId }, true);
  }

  selectKpi(kpiId: string): void {
    this.supportByKpi.set(true);
    this.go({ ...this.view(), kpiId }, true);
  }

  filterKpis(status: SalesKpiFilter): void {
    this.go({ ...this.view(), filter: status }, true);
  }

  filterChildren(onlyAtRisk: boolean): void {
    this.go({ ...this.view(), onlyAtRisk }, true);
  }

  /** From the page a new drawer replaces the open one; from inside a drawer it is one step deeper. */
  open(layer: UnitDrawerLayer, opener: HTMLElement | null): void {
    const view = this.view();
    const inside = opener?.closest('app-right-drawer') != null;
    const replaces = !inside && view.layers.length > 0;
    const layers = inside ? [...view.layers, layer] : [layer];
    if (!inside) this.openers.length = 0;
    this.openers.push(opener);
    this.go({ ...view, layers, depth: replaces ? view.depth : view.depth + 1 }, replaces);
  }

  /** The same as the browser's Back button. */
  back(): void {
    this.location.historyGo(-1);
  }

  close(): void {
    const { depth } = this.view();
    if (depth > 0) this.location.historyGo(-depth);
  }

  /** Focus goes back to what opened the layers that were just closed. */
  restoreFocus(layerCount: number): void {
    const opener = this.openers[layerCount];
    if (opener === undefined) return;
    this.openers.length = layerCount;
    if (opener?.isConnected) opener.focus({ preventScroll: true });
  }

  private go(view: UnitView, replace: boolean): void {
    // Keep where the page stands in the entry that is left, so Back returns there.
    if (!replace) this.store(this.view(), true);
    this.store(view, replace);
    this.current.set(view);
  }

  private store(view: UnitView, replace: boolean): void {
    const path = this.location.path(true);
    const stored: unknown = this.location.getState();
    const state = {
      ...(typeof stored === 'object' ? stored : null),
      [VIEW_KEY]: JSON.stringify({ ...view, scrollY: Math.round(window.scrollY) }),
    };
    if (replace) this.location.replaceState(path, '', state);
    else this.location.go(path, '', state);
  }
}

/** KPIs that need attention, in the API's priority order. */
export function pickKpis(data: UnitDashboard | null): UnitKpi[] {
  return (data?.priorityKpiIds ?? []).flatMap(
    (id) => data?.kpis.find((kpi) => kpi.kpiId === id) ?? [],
  );
}

export function cellOf(child: UnitChild, kpiId: string) {
  return child.cells.find((cell) => cell.kpiId === kpiId) ?? null;
}

/** The status that the risk card counts: at risk while the period runs, not met once it is over. */
export function riskStatus(data: UnitDashboard): SalesKpiStatus {
  return data.period.isEnded ? 'NOT_MET' : 'AT_RISK';
}

function readView(stored: string | null): UnitView {
  if (!stored) return EMPTY_VIEW;
  try {
    return { ...EMPTY_VIEW, ...(JSON.parse(stored) as Partial<UnitView>) };
  } catch {
    return EMPTY_VIEW;
  }
}
