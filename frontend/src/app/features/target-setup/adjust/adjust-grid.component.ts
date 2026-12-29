import {
  Component,
  computed,
  contentChild,
  input,
  output,
  signal,
  TemplateRef,
} from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { ActionIconComponent, ActionIconName } from '../../../shared/ui';
import { WIDE_SCREEN } from '../plan/plan-grid.component';
import { Level } from '../plan/progress/plan-forecast';
import { SplitState, SplitStateComponent } from './split-state.component';

export type AdjustCell =
  | {
      readonly kind: 'text';
      readonly text: string;
      readonly tone?: 'muted' | 'strong' | 'out' | 'more' | 'extra';
      /** Smaller, after the text. */
      readonly note?: string;
    }
  /** A number and what it becomes; once when they are the same. */
  | { readonly kind: 'change'; readonly from: string; readonly to: string }
  | {
      readonly kind: 'rate';
      readonly from: string;
      readonly to: string;
      readonly level: Level | null;
    }
  | {
      readonly kind: 'input';
      readonly value: string;
      readonly label: string;
      readonly tone: 'typed' | 'suggested' | 'out' | 'extra';
    }
  /** Widths in % of the track: what is done and forecast over the target, `before` marks the target in effect. */
  | {
      readonly kind: 'bars';
      readonly actual: number;
      readonly forecast: number;
      readonly target: number;
      readonly before: number | null;
      /** The secondary target behind `target`. */
      readonly extra?: number;
    }
  /** What was given out, followed by a tick or by what is missing. */
  | { readonly kind: 'split'; readonly text: string; readonly state: SplitState | null }
  /** Where someone stands with the change; `action` names a button next to it. */
  | {
      readonly kind: 'state';
      readonly text: string;
      readonly tone: 'due' | 'wait' | 'done';
      readonly action?: string;
    };

export interface AdjustColumn {
  readonly id: string;
  readonly label: string;
  /** Pixels; the first column takes what is left. */
  readonly width: number;
  readonly group?: string;
  readonly start?: boolean;
  /** Cells are of the kind `split`; the heading stands over their numbers. */
  readonly split?: boolean;
  /** `edit` where numbers are typed, `near` for its neighbours, `extra` for secondary targets. */
  readonly tint?: 'edit' | 'near' | 'extra';
}

export interface AdjustRow {
  readonly id: string;
  /** `band`: the title of a KPI group, in `name`. */
  readonly kind: 'kpi' | 'person' | 'actions' | 'band';
  readonly code: string;
  readonly name: string;
  /** Drawn before the name. */
  readonly icon?: ActionIconName;
  /** Null for a row that does not open. */
  readonly open?: boolean | null;
  /** Null for a row without a box. */
  readonly checked?: boolean | null;
  readonly locked?: boolean;
  /** Marks after the name; `short` takes the place of the text in a narrow column. */
  readonly tags?: readonly {
    readonly text: string;
    readonly short?: string;
    readonly tone: 'amber' | 'teal';
  }[];
  readonly out?: boolean;
  readonly cells: Readonly<Record<string, AdjustCell | undefined>>;
}

export interface AdjustEdit {
  readonly row: string;
  readonly column: string;
  readonly input: HTMLInputElement;
  /** The number before the change, to put back when the new one is refused. */
  readonly before: string;
}

const NARROW_NAME = 230;

/** KPIs that open to the people (or departments) behind them, with the numbers before and after a change. */
@Component({
  selector: 'app-adjust-grid',
  imports: [NgTemplateOutlet, ActionIconComponent, SplitStateComponent],
  templateUrl: './adjust-grid.component.html',
  styleUrls: [
    './adjust-grid.component.scss',
    './adjust-cells.scss',
    '../plan/progress/progress-levels.scss',
    './level-pill.scss',
  ],
  host: { '(window:resize)': 'onResize()' },
})
export class AdjustGridComponent extends LocalizedComponent {
  readonly caption = input.required<string>();
  readonly columns = input.required<readonly AdjustColumn[]>();
  readonly rows = input.required<readonly AdjustRow[]>();

  readonly toggleRow = output<string>();
  readonly checkRow = output<string>();
  readonly edit = output<AdjustEdit>();
  /** The button of a `state` cell; gives the row. */
  readonly act = output<string>();

  /** The buttons of an `actions` row; gets the row. */
  protected readonly actions = contentChild<TemplateRef<{ $implicit: AdjustRow }>>('actions');
  /** The people of one KPI only: nothing opens, the last row adds them up. */
  protected readonly flat = computed(() => this.rows().every((r) => r.open === undefined));
  /** There is room for the charts, as in the plan. */
  readonly wide = signal(window.innerWidth >= WIDE_SCREEN);
  protected readonly shown = computed(() =>
    this.wide()
      ? this.columns()
      : this.columns()
          .filter((c) => c.id !== 'bars')
          .map((c) => (c.id === 'name' ? { ...c, width: Math.min(c.width, NARROW_NAME) } : c)),
  );
  protected readonly width = computed(() => this.shown().reduce((sum, c) => sum + c.width, 0));
  /** Neighbouring columns of one group, for the first line of the heading; null when nothing is grouped. */
  protected readonly groups = computed(() => {
    const spans: { label: string; span: number; tint: AdjustColumn['tint'] }[] = [];
    for (const c of this.shown()) {
      const last = spans.at(-1);
      if (last && c.group && last.label === c.group) {
        last.span++;
      } else {
        spans.push({ label: c.group ?? '', span: 1, tint: c.tint });
      }
    }
    return spans.some((s) => s.label) ? spans : null;
  });

  protected onResize(): void {
    this.wide.set(window.innerWidth >= WIDE_SCREEN);
  }

  protected canOpen(row: AdjustRow): boolean {
    return row.open !== null && row.open !== undefined;
  }

  /** The whole name opens a row, as in the plan; the checkbox before it does not. */
  protected toggle(row: AdjustRow, event: Event): void {
    if (this.canOpen(row) && !(event.target instanceof HTMLInputElement)) {
      this.toggleRow.emit(row.id);
    }
  }

  /** Enter and the arrows go to the box above or below, Escape puts the number back: like the cells of the plan. */
  protected onKey(event: KeyboardEvent, before: string): void {
    const box = event.target as HTMLInputElement;
    if (event.key === 'Escape') {
      box.value = before;
      box.select();
      return;
    }
    const step = event.key === 'ArrowUp' ? -1 : ['Enter', 'ArrowDown'].includes(event.key) ? 1 : 0;
    if (!step) {
      return;
    }
    event.preventDefault();
    const boxes = Array.from(
      box
        .closest('table')!
        .querySelectorAll<HTMLInputElement>(`.number[data-column="${box.dataset['column']}"]`),
    );
    // leaving the box is what saves its number
    (boxes[boxes.indexOf(box) + step] ?? box).focus();
    if (document.activeElement === box) {
      box.blur();
    }
  }
}
