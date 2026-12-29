import { Component, computed, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { BusinessDateService } from '../../../core/business-date.service';
import { ApiResponse } from '../../../core/api-response.model';
import { EmployeeService } from '../../../core/employee.service';
import { AdjustKpi, TargetChangeReason } from '../../../core/target-change.models';
import { TargetChangeService } from '../../../core/target-change.service';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import { ActionIconComponent, UiSelectComponent } from '../../../shared/ui';
import {
  AdjustEdit,
  AdjustGridComponent,
  AdjustRow,
} from '../../target-setup/adjust/adjust-grid.component';
import { AdjustSheetComponent } from '../../target-setup/adjust/adjust-sheet.component';
import { banded } from '../../target-setup/adjust/adjust-cells';
import { ChangeSheet } from '../../target-setup/adjust/change-sheet';
import { ChangeText, REASON_ICONS, REASONS } from '../../target-setup/adjust/change-text';
import { isMet } from '../../target-setup/adjust/outlook';
import { ReasonBarComponent, ReasonOption } from '../../target-setup/adjust/reason-bar.component';
import {
  FilterSegment,
  PlanFiltersComponent,
} from '../../target-setup/plan/plan-filters.component';
import { isBalance, isSplit } from '../../target-setup/plan/plan-engine';
import { fromInput, maxExceeded } from '../../target-setup/plan/plan-number';
import { ChangePeriodsComponent, PeriodCard } from './change-periods.component';
import { EmployeeChangeStore } from './employee-change.store';
import { SecondaryTabsComponent } from './secondary-tabs.component';

type Filter = 'all' | 'changed' | 'waiting' | 'given' | 'ahead';
const MONTHS_IN_QUARTER = 3;
/** The card of the average and ratio KPIs, next to the months. */
const RATIO = 'RATIO';

/**
 * DM changes of a sent year (contract "Employee plan: adjust targets"). `/target-allocation/:year/adjust` moves numbers
 * between employees within a month, or sets the level of a ratio KPI; `/target-allocation/:year/secondary` adds
 * secondary targets to a quarter. What the department may decide takes effect at once, the rest goes to the branch
 * manager.
 */
@Component({
  selector: 'app-employee-change-page',
  imports: [
    HeaderComponent,
    SidebarComponent,
    ActionIconComponent,
    AdjustGridComponent,
    AdjustSheetComponent,
    ChangePeriodsComponent,
    PlanFiltersComponent,
    ReasonBarComponent,
    SecondaryTabsComponent,
    UiSelectComponent,
  ],
  providers: [EmployeeChangeStore],
  templateUrl: './employee-change-page.component.html',
  styleUrls: [
    '../../../shared/ui/ui-controls.scss',
    '../../../shared/ui/workspace-page.scss',
    '../../target-setup/plan/target-plan-page.component.scss',
    './employee-change-page.component.scss',
    '../../target-setup/plan-buttons.scss',
  ],
})
export class EmployeeChangePageComponent extends ChangeText implements OnInit {
  protected readonly store = inject(EmployeeChangeStore);
  private readonly date = inject(BusinessDateService);
  private readonly api = inject(TargetChangeService);
  private readonly employeeApi = inject(EmployeeService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly year = Number(this.route.snapshot.paramMap.get('year'));
  protected readonly secondary = this.route.snapshot.data['kind'] === 'SECONDARY';
  protected readonly department = signal<{ id: string; name: string } | null>(null);
  protected readonly failed = signal(false);
  /** Why the server refused to load, when it says so. */
  protected readonly failure = signal<string | null>(null);
  protected readonly saving = signal(false);
  protected readonly message = signal<{ kind: 'ok' | 'error'; text: string } | null>(null);
  /** Requests sent so far, next to the tab. */
  protected readonly sent = signal<number | null>(null);

  protected readonly quarter = signal(0);
  protected readonly picked = signal<TargetChangeReason | null>(null);
  protected readonly note = signal('');
  protected readonly query = signal('');
  protected readonly filter = signal<Filter>('all');
  protected readonly group = signal('');
  protected readonly unit = signal('');
  private readonly opened = signal<ReadonlySet<string>>(new Set());

  /** The reason picked while the kind of change allows it, else the usual one. */
  protected readonly reason = computed<TargetChangeReason>(() => {
    const allowed = REASONS[this.store.kind()];
    const picked = this.picked();
    return picked && allowed.includes(picked) ? picked : allowed[0];
  });
  protected readonly reasons = computed<ReasonOption[]>(() =>
    REASONS[this.store.kind()].map((id) => ({
      id,
      label: this.words.reasons[id],
      icon: REASON_ICONS[id],
    })),
  );
  protected readonly quarters = computed(() =>
    (this.store.data()?.quarters ?? []).flatMap((q, i) =>
      q.open ? [{ value: `${i}`, label: this.periodText(q.code) }] : [],
    ),
  );
  /** The months of the quarter, then the ratio KPIs, which change from the first open quarter on. */
  protected readonly cards = computed<PeriodCard[]>(() => {
    const data = this.store.data();
    const { state, effect } = this.words;
    const first = this.quarter() * MONTHS_IN_QUARTER;
    const months = (data?.months ?? [])
      .slice(first, first + MONTHS_IN_QUARTER)
      .map((m): PeriodCard => {
        const running = m.state === 'CURRENT';
        const now = this.date.today();
        return {
          code: m.code,
          title: this.periodText(m.code),
          state: (!m.open && m.state !== 'ENDED' ? state.LOCKED : state[m.state])
            .replace('{day}', `${now.getDate()}`)
            .replace('{days}', `${new Date(this.year, m.index, 0).getDate()}`),
          effect: !m.open ? effect.closed : running ? effect.approval : effect.now,
          tone: !m.open ? 'closed' : running ? 'approval' : 'now',
        };
      });
    const from = this.firstOpenQuarter();
    return from < 0
      ? months
      : [
          ...months,
          {
            code: RATIO,
            title: this.words.ratio,
            state: this.words.ratioFrom.replace('{n}', `${from + 1}`),
            effect: this.words.ratioEffect,
            tone: 'ratio',
          },
        ];
  });
  protected readonly groups = computed(() => [
    ...new Set(this.store.kpis().map((k) => k.groupName)),
  ]);
  protected readonly units = computed(() => {
    const ids = new Set(this.store.kpis().flatMap((k) => this.store.lines(k).map((l) => l.id)));
    return [...this.store.persons().values()]
      .filter((e) => ids.has(e.id))
      .map((e) => ({ value: e.id, label: e.name, sublabel: e.code }));
  });
  /** KPIs left by the search, the group and the employee. */
  private readonly candidates = computed(() => {
    const q = this.query().trim().toLowerCase();
    const has = (text: string) => text.toLowerCase().includes(q);
    return this.store.kpis().filter((k) => {
      const lines = this.store.lines(k);
      return (
        (!this.group() || k.groupName === this.group()) &&
        (!this.unit() || lines.some((l) => l.id === this.unit())) &&
        (!q ||
          has(k.code) ||
          has(k.name) ||
          lines.some((l) => has(this.store.persons().get(l.id)?.name ?? '')))
      );
    });
  });
  private readonly filters = computed<{ id: Filter; kpis: readonly AdjustKpi[] }[]>(() => {
    const all = this.candidates();
    return this.secondary
      ? [
          { id: 'all', kpis: all },
          {
            id: 'given',
            kpis: all.filter((k) => this.store.lines(k).some((l) => l.to > 0)),
          },
          {
            id: 'ahead',
            kpis: all.filter((k) => this.isAhead(k)),
          },
        ]
      : [
          { id: 'all', kpis: all },
          { id: 'changed', kpis: all.filter((k) => this.store.isChanged(k)) },
          { id: 'waiting', kpis: all.filter((k) => this.store.isWaiting(k)) },
        ];
  });
  protected readonly segments = computed<FilterSegment[]>(() =>
    this.filters().map((f) => ({ id: f.id, label: this.words.filters[f.id], n: f.kpis.length })),
  );
  protected readonly shown = computed(
    () => this.filters().find((f) => f.id === this.filter())?.kpis ?? [],
  );
  protected readonly sheet = computed(
    () =>
      new ChangeSheet(
        this.store.scope(),
        {
          words: this.words,
          progress: this.text,
          split: this.localization.targetPlan.split,
          number: (v, unit) => this.num(v, unit),
          percent: (v) => this.percent(v),
          unit: (unit) => this.unitOf({ unit }),
        },
        'edit',
        this.store.period()?.state !== 'UPCOMING',
      ),
  );
  protected readonly rows = computed<AdjustRow[]>(() =>
    banded(this.shown(), (kpi) => {
      const lines = this.store.lines(kpi);
      const waiting = this.store.isWaiting(kpi);
      const open = this.opened().has(kpi.kpiId);
      const editable = !waiting && this.store.period()?.open === true;
      // a month shows it where it says how far the numbers add up
      const tagged = waiting && this.store.kind() !== 'MONTH';
      const head = this.sheet().totalRow(
        kpi,
        lines,
        {
          id: kpi.kpiId,
          code: kpi.code,
          name: kpi.name,
          open,
          tags: [
            ...(tagged ? [{ text: this.words.tags.waiting, tone: 'amber' as const }] : []),
            // what moves of a balance stays moved
            ...(isBalance(kpi) ? [{ text: this.words.tags.onwards, tone: 'teal' as const }] : []),
          ],
        },
        waiting,
      );
      return !open
        ? [head]
        : [
            head,
            ...this.sheet().personRows(kpi, lines, this.store.persons(), editable),
            ...(editable
              ? [
                  {
                    id: `${kpi.kpiId}|actions`,
                    kind: 'actions' as const,
                    code: '',
                    name: '',
                    cells: {},
                  },
                ]
              : []),
          ];
    }),
  );
  protected readonly heading = computed(() =>
    this.secondary
      ? this.words.addSecondary
      : this.store.kind() === 'RATIO'
        ? this.words.ratio
        : this.text.primary,
  );
  protected readonly summary = computed(() =>
    this.store.changed().length
      ? (this.secondary ? this.words.addedCount : this.words.changedCount).replace(
          '{n}',
          `${this.store.changed().length}`,
        )
      : '',
  );
  protected readonly canSave = computed(
    () => !this.saving() && this.store.ready() && this.note().trim().length > 0,
  );

  ngOnInit(): void {
    this.load();
  }

  protected load(): void {
    this.failed.set(false);
    this.employeeApi
      .me()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (me) => {
          this.department.set({ id: me.departmentId, name: me.departmentName });
          this.open(true);
        },
        error: (error: unknown) => this.fail(error),
      });
  }

  /** Loads the numbers; `start` also picks the period to begin with. */
  private open(start: boolean): void {
    const id = this.department()!.id;
    this.api
      .adjustment(id, this.year)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (data) => {
          this.store.open(data);
          if (start) {
            const params = this.route.snapshot.queryParamMap;
            this.start(params.get('month'));
            this.show(params.get('kpi'));
          }
        },
        error: (error: unknown) => this.fail(error),
      });
    if (this.secondary) {
      this.api
        .sent(id)
        .pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe({ next: (list) => this.sent.set(list.length), error: () => undefined });
    }
  }

  /** The month asked for, else the running one, else the first that can change. */
  private start(asked: string | null): void {
    const months = this.store.data()?.months ?? [];
    const first = months.findIndex((m) => m.open);
    const wanted = months.findIndex((m) => m.index === Number(asked) && m.open);
    const month = wanted < 0 ? first : wanted;
    this.quarter.set(month < 0 ? this.firstOpenQuarter() : Math.floor(month / MONTHS_IN_QUARTER));
    if (this.secondary) {
      this.store.pick('SECONDARY', this.quarter());
    } else if (month < 0) {
      this.pick(RATIO);
    } else {
      this.store.pick('MONTH', month);
    }
    this.openFirst();
  }

  /** Only the KPI asked for, on the card it belongs to. */
  private show(kpiId: string | null): void {
    const kpi = this.store.data()?.kpis.find((k) => k.kpiId === kpiId);
    if (!kpi) {
      return;
    }
    if (!this.secondary && !isSplit(kpi)) {
      this.pick(RATIO);
    }
    this.opened.set(new Set([kpi.kpiId]));
    this.query.set(kpi.code);
  }

  protected pick(code: string): void {
    this.message.set(null);
    if (code === RATIO) {
      this.store.pick('RATIO', this.firstOpenQuarter());
    } else {
      this.store.pick('MONTH', Number(code.slice(1)) - 1);
    }
    this.openFirst();
  }

  /** Another quarter: its first month that can change, or its secondary targets. */
  protected setQuarter(quarter: number): void {
    this.quarter.set(quarter);
    if (this.secondary) {
      this.store.pick('SECONDARY', quarter);
      return;
    }
    const first = quarter * MONTHS_IN_QUARTER;
    const months = this.store.data()?.months ?? [];
    const open = [first, first + 1, first + 2].find((i) => months[i]?.open) ?? first;
    this.store.pick('MONTH', open);
  }

  /** Shows the people of the first KPI, unless some are open already. */
  private openFirst(): void {
    const kpis = this.store.kpis();
    if (kpis.length && !kpis.some((k) => this.opened().has(k.kpiId))) {
      this.opened.update((set) => new Set(set).add(kpis[0].kpiId));
    }
  }

  /** The department is forecast to reach the KPI: there is room for more. */
  private isAhead(kpi: AdjustKpi): boolean {
    return isMet(this.store.figures(kpi).after);
  }

  protected suggestAll(): void {
    this.store.suggest(this.shown().filter((k) => this.isAhead(k)));
  }

  private firstOpenQuarter(): number {
    return (this.store.data()?.quarters ?? []).findIndex((q) => q.open);
  }

  protected toggle(id: string): void {
    this.opened.update((set) => {
      const next = new Set(set);
      return next.delete(id) ? next : next.add(id);
    });
  }

  protected kpiOf(rowId: string): AdjustKpi | undefined {
    return this.store.kpis().find((k) => rowId.startsWith(k.kpiId));
  }

  protected edit(event: AdjustEdit): void {
    const kpi = this.kpiOf(event.row);
    const employeeId = event.row.split('|')[1];
    const line = kpi && this.store.lines(kpi).find((l) => l.id === employeeId);
    if (!kpi || !line) {
      return;
    }
    const value = fromInput(event.input.value, kpi.unit, 'trieu');
    this.message.set(null);
    if (value === undefined || (value ?? 0) < 0) {
      this.message.set({ kind: 'error', text: this.words.invalid });
      event.input.value = event.before;
      return;
    }
    const max = maxExceeded(value, kpi.unit);
    if (max !== null) {
      const { overMax } = this.localization.targetPlan.formula;
      this.message.set({ kind: 'error', text: overMax.replace('{max}', `${max}`) });
      event.input.value = event.before;
      return;
    }
    const next = (this.secondary ? line.from : 0) + (value ?? 0);
    const person = this.store.persons().get(employeeId);
    if (person && !person.active && this.store.kind() === 'MONTH' && next > line.from) {
      this.message.set({
        kind: 'error',
        text: this.words.leaving.replace('{name}', person.name),
      });
      event.input.value = event.before;
      return;
    }
    this.store.set(kpi, employeeId, next);
  }

  protected save(): void {
    const department = this.department();
    const period = this.store.period();
    if (!department || !period || !this.canSave()) {
      return;
    }
    const { words } = this;
    // a request can be taken back; what takes effect at once has to be confirmed by the employees again
    if (
      !this.store.needsApproval() &&
      !window.confirm(
        words.confirm
          .replace('{n}', `${this.store.changed().length}`)
          .replace('{period}', this.periodText(period.code, this.year).toLowerCase()),
      )
    ) {
      return;
    }
    this.saving.set(true);
    this.message.set(null);
    this.api
      .save({
        departmentId: department.id,
        year: this.year,
        kind: this.store.kind(),
        period: period.code,
        reasonType: this.reason(),
        reason: this.note().trim(),
        cells: this.store.cells(),
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: ({ applied, requested }) => {
          this.saving.set(false);
          const text = [
            applied.length ? words.savedNow.replace('{n}', `${applied.length}`) : '',
            requested.length ? words.savedSent.replace('{n}', `${requested.length}`) : '',
          ]
            .filter(Boolean)
            .join(' ');
          if (requested.length) {
            this.go([this.year, 'requests'], text);
            return;
          }
          this.message.set({ kind: 'ok', text });
          this.note.set('');
          this.open(false);
        },
        error: (error: unknown) => {
          this.saving.set(false);
          this.message.set({
            kind: 'error',
            text: words.saveFailed.replace('{message}', reasonOf(error)),
          });
        },
      });
  }

  protected go(path: (string | number)[], notice?: string): void {
    void this.router.navigate(['/target-allocation', ...path], notice ? { state: { notice } } : {});
  }

  private fail(error: unknown): void {
    this.failure.set(error instanceof HttpErrorResponse ? reasonOf(error) || null : null);
    this.failed.set(true);
  }
}

function reasonOf(error: unknown): string {
  const body =
    error instanceof HttpErrorResponse ? (error.error as ApiResponse<unknown> | null) : null;
  return [body?.message ?? (error as Error | undefined)?.message ?? '', ...(body?.errors ?? [])]
    .filter(Boolean)
    .join(' ');
}
