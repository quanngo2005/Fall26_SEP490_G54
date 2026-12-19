import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

export interface PeriodChartBar {
  readonly label: string;
  readonly target: number;
  readonly actual: number | null;
  readonly targetText: string;
  readonly actualText: string;
  /** % of the plan reached, shown under the label; empty when there is no actual yet. */
  readonly pctText: string;
  readonly tone: 'ok' | 'warn' | 'err' | 'none';
  readonly current: boolean;
  readonly future: boolean;
}

export interface PeriodChartModel {
  readonly title: string;
  readonly sub: string;
  readonly hint: string;
  readonly legend: { readonly target: string; readonly actual: string; readonly future: string };
  readonly aria: string;
  readonly bars: readonly PeriodChartBar[];
  /** Today as a fractional bar index, or null outside the period. */
  readonly today: number | null;
  readonly todayLabel: string;
}

const W = 1000;
const H = 210;
const LEFT = 16;
const TOP = 34;
const BASE = 160;

/** Plan / actual columns of one KPI by month or week, with the values on the bars and % of plan under each label. */
@Component({
  selector: 'app-employee-period-chart',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './employee-period-chart.component.html',
  styleUrl: './employee-period-chart.component.scss',
})
export class EmployeePeriodChartComponent {
  readonly model = input.required<PeriodChartModel>();

  protected readonly w = W;
  protected readonly h = H;
  protected readonly base = BASE;

  protected readonly layout = computed(() => {
    const m = this.model();
    const max = Math.max(1, ...m.bars.flatMap((b) => [b.target, b.actual ?? 0])) * 1.12;
    const slot = (W - LEFT * 2) / Math.max(1, m.bars.length);
    const bar = Math.min(34, slot * 0.28);
    const y = (v: number) => BASE - ((BASE - TOP) * v) / max;
    return {
      bars: m.bars.map((b, i) => {
        const x = LEFT + i * slot + slot / 2;
        return {
          ...b,
          x,
          slotX: LEFT + i * slot + 2,
          slotW: slot - 4,
          tx: x - bar - 2,
          ax: x + 2,
          w: bar,
          ty: y(b.target),
          th: BASE - y(b.target),
          ay: y(b.actual ?? 0),
          ah: b.actual === null ? 0 : BASE - y(b.actual),
        };
      }),
      todayX: m.today === null ? null : LEFT + m.today * slot,
    };
  });
}
