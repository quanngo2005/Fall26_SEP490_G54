import { Component, computed, inject, input, linkedSignal, output } from '@angular/core';
import { BusinessDateService } from '../../../core/business-date.service';
import { AdjustPerson, TargetChangeRequestDetail } from '../../../core/target-change.models';
import { ActionIconComponent } from '../../../shared/ui';
import { AdjustGridComponent } from '../adjust/adjust-grid.component';
import { AdjustSheetComponent } from '../adjust/adjust-sheet.component';
import { ChangeScope } from '../adjust/change-figures';
import { ChangeSheet, ChangeSheetText } from '../adjust/change-sheet';
import { ChangeText } from '../adjust/change-text';
import { PersonAvatarComponent } from '../adjust/person-avatar.component';
import { RequestIconComponent, RequestStatusComponent } from '../adjust/request-badges.component';
import { clockOf } from '../plan/progress/plan-forecast';
import { summaryOf } from './request-summary';

export interface RequestAnswer {
  readonly approve: boolean;
  readonly note: string | null;
}

/** A request as the branch manager judges it: four numbers, the reason, everyone before and after, and the answer. */
@Component({
  selector: 'app-request-detail',
  imports: [
    ActionIconComponent,
    AdjustGridComponent,
    AdjustSheetComponent,
    PersonAvatarComponent,
    RequestIconComponent,
    RequestStatusComponent,
  ],
  templateUrl: './request-detail.component.html',
  styleUrls: [
    './request-detail.component.scss',
    '../plan/progress/progress-levels.scss',
    '../plan-buttons.scss',
  ],
})
export class RequestDetailComponent extends ChangeText {
  private readonly date = inject(BusinessDateService);

  readonly detail = input.required<TargetChangeRequestDetail>();
  readonly busy = input(false);
  readonly answered = output<RequestAnswer>();

  protected readonly request = computed(() => this.detail().request);
  /** Typed for this request only. */
  protected readonly note = linkedSignal({
    source: () => this.request().id,
    computation: () => '',
  });
  protected readonly noteMissing = linkedSignal({
    source: () => this.request().id,
    computation: () => false,
  });

  private readonly kpi = computed(() => this.detail().adjustment.kpis[0]);
  private readonly period = computed(() => {
    const { months, quarters } = this.detail().adjustment;
    return [...months, ...quarters].find((p) => p.code === this.request().period);
  });
  private readonly scope = computed<ChangeScope>(() => ({
    kind: this.request().kind,
    index: (this.period()?.index ?? 1) - 1,
    year: this.request().year,
    clock: clockOf(this.request().year, this.date.today()),
  }));
  private readonly sheetText = computed<ChangeSheetText>(() => ({
    words: this.words,
    progress: this.text,
    split: this.localization.targetPlan.split,
    number: (v, unit) => this.num(v, unit),
    percent: (v) => this.percent(v),
    unit: (unit) => this.unitOf({ unit }),
  }));
  protected readonly sheet = computed(
    () =>
      new ChangeSheet(
        this.scope(),
        this.sheetText(),
        'read',
        this.period()?.state !== 'UPCOMING',
        this.request().status !== 'PENDING',
      ),
  );
  /** Who gives first, then the others. */
  private readonly lines = computed(() =>
    this.request()
      .lines.map((l) => ({ id: l.employeeId, from: l.from, to: l.to }))
      .sort((a, b) => Number(b.to < b.from) - Number(a.to < a.from)),
  );
  protected readonly summary = computed(() => {
    const kpi = this.kpi();
    return kpi
      ? summaryOf(
          this.request(),
          kpi,
          this.scope(),
          this.sheet().people(kpi, this.lines()),
          this.periodText(this.request().period),
          this.sheetText(),
        )
      : [];
  });
  protected readonly rows = computed(() => {
    const kpi = this.kpi();
    if (!kpi) {
      return [];
    }
    const known = new Map(this.detail().adjustment.employees.map((e) => [e.id, e]));
    const persons = new Map(
      this.request().lines.map((l): [string, AdjustPerson] => [
        l.employeeId,
        known.get(l.employeeId) ?? {
          id: l.employeeId,
          code: l.employeeCode,
          name: l.employeeName,
          active: false,
          joinedMonth: null,
        },
      ]),
    );
    return [
      ...this.sheet().personRows(kpi, this.lines(), persons),
      this.sheet().totalRow(kpi, this.lines(), {
        id: 'total',
        code: this.words.detail.total,
        name: '',
      }),
    ];
  });
  /** "Tháng 11/2026 · ngày 20/30" while the month runs. */
  protected readonly when = computed(() => {
    const { period, year, kind } = this.request();
    const name = this.periodText(period, year);
    if (kind !== 'MONTH' || this.period()?.state !== 'CURRENT') {
      return name;
    }
    const day = this.words.detail.day
      .replace('{day}', `${this.date.today().getDate()}`)
      .replace('{days}', `${new Date(year, Number(period.slice(1)), 0).getDate()}`);
    return `${name} · ${day}`;
  });

  protected answer(approve: boolean): void {
    const note = this.note().trim();
    if (!approve && !note) {
      this.noteMissing.set(true);
      return;
    }
    this.answered.emit({ approve, note: note || null });
  }
}
