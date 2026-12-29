import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { ForecastRow, isOver, Level } from './plan-forecast';
import { impactBars, impactScale } from './impact-bars';
import { SecondaryLine } from './progress-people';
import { ProgressText } from './progress-text';

export interface ProgressUnit {
  /** null for the branch. */
  readonly id: string | null;
  readonly name: string;
  readonly rows: readonly ForecastRow[];
  /** Null while they are not loaded. */
  readonly secondary: readonly SecondaryLine[] | null;
}

const CARD_UP = 9;

/** The branch, then its departments: how many KPIs are forecast on target and a small chart of all of them. */
@Component({
  selector: 'app-progress-units',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './progress-units.component.html',
  styleUrl: './progress-units.component.scss',
})
export class ProgressUnitsComponent extends ProgressText {
  readonly units = input.required<readonly ProgressUnit[]>();
  readonly selected = input<string | null>(null);
  readonly picked = output<string | null>();

  protected readonly groups = computed(() => {
    const cards = this.units().map((u) => this.card(u));
    return [
      { name: this.text.branchGroup, cards: cards.filter((c) => c.id === null) },
      { name: this.text.departmentGroup, cards: cards.filter((c) => c.id !== null) },
    ].filter((g) => g.cards.length > 0);
  });

  private card(unit: ProgressUnit) {
    const count = (...levels: Level[]) =>
      unit.rows.filter((r) => r.forecast.level && levels.includes(r.forecast.level)).length;
    return {
      ...unit,
      total: unit.rows.length,
      over: isOver(unit.rows[0]?.forecast),
      measured: unit.rows.some((r) => r.forecast.level !== null),
      met: count('high', 'met'),
      near: count('short'),
      low: count('far'),
      given: unit.secondary?.length ?? null,
      givenMet: unit.secondary?.filter((l) => l.level === 'met').length ?? 0,
      bars: impactBars(unit.rows, impactScale(unit.rows, CARD_UP)),
    };
  }
}
