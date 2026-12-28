import {
  afterRenderEffect,
  ChangeDetectionStrategy,
  Component,
  computed,
  contentChild,
  DestroyRef,
  ElementRef,
  inject,
  input,
  output,
  signal,
  TemplateRef,
  viewChild,
} from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { ActionIconComponent } from '../../../shared/ui';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { SplitState, SplitStateComponent } from '../adjust/split-state.component';
import { Level } from './progress/plan-forecast';

/** A column of the grid. `frozen` columns stay visible while scrolling sideways. */
export interface GridColumn {
  key: string;
  label: string;
  /** Width in px; the first column takes the room that is left. */
  width: number;
  frozen?: boolean;
  numeric?: boolean;
  /** The input column (blue heading). */
  editable?: boolean;
  /** Locked period column (read-only with lock indicator). */
  locked?: boolean;
  /** Heading over neighbouring columns with the same group. */
  group?: string;
  /** Cells show their change after the number, in a fixed width so the numbers stay aligned (wide screens). */
  deltas?: boolean;
  /** Tooltip of the heading. */
  hint?: string;
  /** On wide screens the cells draw their `compare` bars before the text, under a heading of their own. */
  chart?: { width: number; group: string; colors: { past: string; plan: string; mark: string } };
  /** Cells carry a `split`; the heading stands over their numbers. */
  split?: boolean;
}

/**
 * A row: `band` rows are group titles, `slot` rows are drawn by the parent across the table (section titles, buttons,
 * a chart), everything else is a data row identified by `id`.
 */
export interface GridRow {
  id: string;
  band?: string;
  slot?: string;
  /** A slot row whose parts line up with the columns: as wide as the table, it scrolls with them. */
  wide?: boolean;
  /** Under another row: 1 leaves room for the arrow, 2 is a child row. */
  level?: 1 | 2;
  /** The row opens and closes; undefined: it has nothing inside. */
  open?: boolean;
  /** `note`: a small grey row (shares). */
  kind?: 'note';
}

export type CellTone =
  'user' | 'sug' | 'imp' | 'changed' | 'off' | 'empty' | 'na' | 'ro' | 'ok' | 'warn' | 'bad';

export interface GridCell {
  /** Text shown in the cell. */
  text: string;
  /** Full number put in the editor and on the clipboard (defaults to `text`). */
  raw?: string;
  edit?: boolean;
  tone?: CellTone;
  /** Numeric value used by the selection total, with its unit. */
  value?: number | null;
  unit?: string;
  /** Small change chip after the value, e.g. "+12%". */
  delta?: { text: string; good: boolean } | null;
  /** Small secondary text under / after the value. */
  sub?: string;
  /** A mark after the text: the row is new; `short` takes its place in a narrow column. */
  tag?: { readonly text: string; readonly short: string };
  /** Pinned lock icon on the left edge of the cell (never shifts with number width). */
  locked?: boolean;
  /** The number follows another one: a link icon before it. */
  linked?: boolean;
  /** The number before a change, before the new one. */
  was?: string;
  /** Tooltip of the cell. */
  title?: string;
  /** Bold number (totals the rows below add up to). */
  strong?: boolean;
  /** The text is a rate, drawn as a box in the colour of its level. */
  level?: Level | null;
  /** The text is what was given out, followed by a tick or by what is missing. */
  split?: SplitState;
  /** Bars in percent of last year's result (its own bar is always 100), in a column with a `chart`. */
  compare?: { plan: number | null; target: number | null };
  /** Label of a ✕ button that removes the row. */
  remove?: string | null;
}

/** Parsed input: a raw value (null clears) or an error message for the user. */
export type GridParse = { value: number | null } | { error: string };

/** A message for the page banner: `ok` for done actions, `error` for refused input, `clear` once that input is right. */
export interface GridNotice {
  kind: 'ok' | 'error' | 'clear';
  text: string;
  /** The grid refused what was typed; nothing was lost, so leaving the step takes the message away. */
  refused?: boolean;
}

export interface GridChange {
  rowId: string;
  colKey: string;
  value: number | null;
}

interface Pos {
  r: number;
  c: number;
}

/** A cell held by the id of its row: rows above it can come and go. */
interface Cursor extends Pos {
  id: string;
  /** The rows at that time, to find the next one when this one goes away. */
  rows: GridRow[];
}

/** From this width the charts fit. */
export const WIDE_SCREEN = 1660;
/** Room a change takes after the number; left out on narrow screens. */
const DELTA_WIDTH = 36;
/** Percent at the end of a `compare` bar; a longer one is cut there. */
const COMPARE_MAX = 150;

/**
 * Excel-like table of the year plan. Click / drag / Shift+click selects a range; arrows, Tab and Enter move; typing
 * or F2 / double click edits; Delete clears; Ctrl+C / Ctrl+V copy and paste blocks (also from Excel); Ctrl+D fills
 * down; Ctrl+Z undoes the grid's own edits; Space opens and closes a row. The parent owns the data: the grid reads
 * cells through `cell` and reports edits through `commit`.
 */
@Component({
  selector: 'app-plan-grid',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './plan-grid.component.html',
  styleUrls: [
    './progress/progress-levels.scss',
    '../adjust/level-pill.scss',
    './plan-grid.component.scss',
    './plan-grid.component.part2.scss',
  ],
  imports: [NgTemplateOutlet, ActionIconComponent, SplitStateComponent],
  host: { '(window:resize)': 'onResize()' },
})
export class PlanGridComponent extends LocalizedComponent {
  readonly columns = input.required<GridColumn[]>();
  readonly rows = input.required<GridRow[]>();
  readonly removeRow = output<GridRow>();
  readonly cell = input.required<(row: GridRow, col: GridColumn) => GridCell>();
  readonly parse = input.required<(row: GridRow, col: GridColumn, text: string) => GridParse>();
  readonly formatTotal = input<(value: number, unit: string) => string>((value) => `${value}`);
  /** Bumped by the parent after the data changed, so the cells re-read. */
  readonly version = input(0);
  /** Row the parent has picked (its name cell is highlighted). */
  readonly pickedRow = input<string | null>(null);

  readonly commit = output<GridChange[]>();
  readonly notify = output<GridNotice>();
  /** The active cell moved to another row with the keyboard. */
  readonly selectRow = output<GridRow>();
  /** A row was clicked (not Shift+click, not the second click of a double click). */
  readonly clickRow = output<{ row: GridRow; column: GridColumn }>();
  /** The arrow or the name of a row that opens was clicked. */
  readonly toggleRow = output<GridRow>();

  /** `<ng-template #slot let-row>`: draws the `slot` rows. */
  protected readonly slot = contentChild<TemplateRef<{ $implicit: GridRow }>>('slot');
  private readonly scroller = viewChild<ElementRef<HTMLElement>>('scroller');
  private readonly editor = viewChild<ElementRef<HTMLInputElement>>('editor');

  private readonly active = signal<Cursor>({ id: '', rows: [], r: 0, c: 0 });
  private readonly anchor = signal<Cursor>({ id: '', rows: [], r: 0, c: 0 });
  protected readonly act = computed(() => this.place(this.active()));
  protected readonly anc = computed(() => this.place(this.anchor()));
  protected readonly editing = signal<{ rowId: string; colKey: string; text: string } | null>(null);
  private readonly destroyRef = inject(DestroyRef);
  private dragging = false;
  private readonly undoStack: GridChange[][] = [];

  /** There is room for the charts. */
  readonly wide = signal(window.innerWidth >= WIDE_SCREEN);
  protected readonly shown = computed(() =>
    this.columns().map((c) =>
      this.wide()
        ? { ...c, width: c.chart?.width ?? c.width, group: c.chart?.group ?? c.group }
        : c.deltas
          ? { ...c, deltas: false, width: c.width - DELTA_WIDTH }
          : c,
    ),
  );
  /** Headings of the first line when some columns are grouped: one per group, one over each other column. */
  protected readonly groups = computed(() => {
    const out: { key: string; label: string; span: number; plan: boolean; column: GridColumn }[] =
      [];
    for (const column of this.shown()) {
      const last = out.at(-1);
      if (column.group && last?.label === column.group) {
        last.span++;
        last.plan ||= !!column.editable;
      } else {
        out.push({
          key: column.key,
          label: column.group ?? '',
          span: 1,
          plan: !!column.editable,
          column,
        });
      }
    }
    return out.some((g) => g.label) ? out : [];
  });
  /** The columns as named grid tracks, so a slot row can line its parts up with them. */
  protected readonly tracks = computed(() => {
    const cols = this.shown();
    return cols
      .map((c, i) =>
        i
          ? `[${cols[i - 1].key}-end ${c.key}] ${c.width}px`
          : `[${c.key}] minmax(${c.width}px, 1fr)`,
      )
      .concat(`[${cols.at(-1)?.key}-end]`)
      .join(' ');
  });
  protected readonly minWidth = computed(() => this.shown().reduce((w, c) => w + c.width, 0));

  /** Data rows only (band and slot rows cannot be selected). */
  protected readonly dataRows = computed(() =>
    this.rows().filter((r) => r.band === undefined && r.slot === undefined),
  );
  private readonly rowIndex = computed(() => new Map(this.dataRows().map((row, r) => [row.id, r])));
  protected readonly view = computed(() => {
    let r = 0;
    return this.rows().map((row) =>
      row.band === undefined && row.slot === undefined ? { row, r: r++ } : { row, r: -1 },
    );
  });
  protected readonly frozenLeft = computed(() => {
    let left = 0;
    return this.shown().map((col) => {
      const l = left;
      if (col.frozen) {
        left += col.width;
      }
      return l;
    });
  });
  protected readonly range = computed(() => {
    const a = this.act();
    const b = this.anc();
    return {
      r0: Math.min(a.r, b.r),
      r1: Math.max(a.r, b.r),
      c0: Math.min(a.c, b.c),
      c1: Math.max(a.c, b.c),
    };
  });
  protected readonly total = computed(() => {
    this.version();
    const g = this.range();
    if (g.r0 === g.r1 && g.c0 === g.c1) {
      return '';
    }
    const values: number[] = [];
    const units = new Set<string>();
    for (let r = g.r0; r <= g.r1; r++) {
      for (let c = g.c0; c <= g.c1; c++) {
        const x = this.cellAt(r, c);
        if (typeof x?.value === 'number') {
          values.push(x.value);
          units.add(x.unit ?? '');
        }
      }
    }
    const text = this.localization.targetPlan.grid;
    if (!values.length) {
      return '';
    }
    if (units.size !== 1) {
      return text.countMixed.replace('{n}', `${values.length}`);
    }
    const unit = [...units][0];
    const sum = values.reduce((s, v) => s + v, 0);
    return text.selectionTotal
      .replace('{sum}', this.formatTotal()(sum, unit))
      .replace('{avg}', this.formatTotal()(sum / values.length, unit))
      .replace('{n}', `${values.length}`);
  });

  constructor() {
    super();
    // also after the rows changed: a row that moves takes the focus from its input
    afterRenderEffect(() => {
      this.rows();
      const box = this.editor()?.nativeElement;
      if (box && this.editing() && document.activeElement !== box) {
        box.focus();
      }
    });
  }

  protected onResize(): void {
    this.wide.set(window.innerWidth >= WIDE_SCREEN);
  }

  /** Place of a percentage on a `compare` bar, in percent of its track. */
  protected onTrack(percent: number): number {
    return (100 * Math.min(percent, COMPARE_MAX)) / COMPARE_MAX;
  }

  protected inRange(r: number, c: number): boolean {
    const g = this.range();
    return r >= g.r0 && r <= g.r1 && c >= g.c0 && c <= g.c1;
  }

  protected isActive(r: number, c: number): boolean {
    return this.act().r === r && this.act().c === c;
  }

  protected cellOf(row: GridRow, col: GridColumn): GridCell {
    this.version();
    return this.cell()(row, col);
  }

  private cellAt(r: number, c: number): GridCell | null {
    const row = this.dataRows()[r];
    const col = this.shown()[c];
    return row && col ? this.cell()(row, col) : null;
  }

  // ---------------------------------------------------------------- selection

  /** The nearest cell to a position, held by its row. */
  private at(r: number, c: number): Cursor {
    const rows = this.dataRows();
    const row = Math.max(0, Math.min(rows.length - 1, r));
    return {
      id: rows[row]?.id ?? '',
      rows,
      r: row,
      c: Math.max(0, Math.min(this.shown().length - 1, c)),
    };
  }

  /** Where the cell is now; a row that is gone leaves its place to the next one. */
  private place({ id, rows, r, c }: Cursor): Pos {
    const now = this.rowIndex();
    const next = now.has(id) ? id : rows.slice(r).find((row) => now.has(row.id))?.id;
    const last = Math.max(0, this.dataRows().length - 1);
    return { r: now.get(next ?? '') ?? Math.min(r, last), c };
  }

  private select(r: number, c: number, extend = false): void {
    this.moveTo(this.at(r, c), extend);
  }

  private moveTo(to: Cursor, extend = false, byMouse = false): void {
    this.active.set(to);
    if (!extend) {
      this.anchor.set(to);
    }
    const row = this.dataRows()[this.act().r];
    if (row && !byMouse) {
      this.selectRow.emit(row);
    }
    queueMicrotask(() => this.scrollIntoView());
  }

  /** Selects a row (and column) from outside, e.g. after adding a KPI. */
  focusRow(rowId: string, colKey?: string): void {
    const r = this.dataRows().findIndex((row) => row.id === rowId);
    if (r < 0) {
      return;
    }
    const c = colKey
      ? Math.max(
          0,
          this.shown().findIndex((col) => col.key === colKey),
        )
      : this.act().c;
    this.select(r, c);
    this.scroller()?.nativeElement.focus({ preventScroll: true });
  }

  private scrollIntoView(): void {
    const host = this.scroller()?.nativeElement;
    const el = host?.querySelector<HTMLElement>(
      `[data-r="${this.act().r}"][data-c="${this.act().c}"]`,
    );
    el?.scrollIntoView({ block: 'nearest', inline: 'nearest' });
  }

  protected onMouseDown(event: MouseEvent, r: number, c: number): void {
    if (r < 0 || (event.target as HTMLElement).closest('input,button')) {
      return;
    }
    event.preventDefault();
    this.scroller()?.nativeElement.focus({ preventScroll: true });
    // saving can add or remove rows: the clicked row is read before
    const row = this.dataRows()[r];
    const to = this.at(r, c);
    if (this.editing()) {
      this.finishEdit(this.editing()!.text);
    }
    this.moveTo(to, event.shiftKey, true);
    // the second click of a double click (edit) must not undo the first one's pick
    if (row && !event.shiftKey && event.detail < 2) {
      if (c === 0 && row.open !== undefined) {
        this.toggleRow.emit(row);
        return;
      }
      this.clickRow.emit({ row, column: this.shown()[c] });
    }
    this.dragging = true;
  }

  protected onMouseEnter(r: number, c: number): void {
    if (this.dragging && r >= 0) {
      this.active.set(this.at(r, c));
    }
  }

  protected onMouseUp(): void {
    this.dragging = false;
  }

  // ---------------------------------------------------------------- editing

  protected startEdit(initial?: string): void {
    // a double click inside the input selects a word of what is typed
    if (this.rowIndex().has(this.editing()?.rowId ?? '')) {
      return;
    }
    const { r, c } = this.act();
    const x = this.cellAt(r, c);
    if (!x?.edit) {
      this.refuse(this.localization.targetPlan.grid.readOnly);
      return;
    }
    this.editing.set({
      rowId: this.dataRows()[r].id,
      colKey: this.shown()[c].key,
      text: initial ?? x.raw ?? x.text,
    });
    if (initial === undefined) {
      queueMicrotask(() => this.editor()?.nativeElement.select());
    }
  }

  protected onEditorInput(text: string): void {
    const current = this.editing();
    if (current) {
      this.editing.set({ ...current, text });
    }
  }

  protected onEditorKey(event: KeyboardEvent): void {
    event.stopPropagation();
    const current = this.editing();
    if (!current) {
      return;
    }
    if (event.key === 'Enter' || event.key === 'Tab') {
      event.preventDefault();
      const { r, c } = this.act();
      const step = event.shiftKey ? -1 : 1;
      const next = event.key === 'Tab' ? this.at(r, c + step) : this.at(r + step, c);
      this.finishEdit(current.text);
      this.moveTo(next);
      this.scroller()?.nativeElement.focus({ preventScroll: true });
    } else if (event.key === 'Escape') {
      event.preventDefault();
      this.editing.set(null);
      this.scroller()?.nativeElement.focus({ preventScroll: true });
    }
  }

  protected onEditorBlur(): void {
    // later: a row that moves loses the focus for a moment and must not save half a number
    queueMicrotask(() => {
      const current = this.editing();
      if (
        current &&
        !this.destroyRef.destroyed &&
        document.activeElement !== this.editor()?.nativeElement
      ) {
        this.finishEdit(current.text);
      }
    });
  }

  private finishEdit(text: string): void {
    const current = this.editing();
    this.editing.set(null);
    if (!current) {
      return;
    }
    const row = this.dataRows().find((x) => x.id === current.rowId);
    const col = this.shown().find((x) => x.key === current.colKey);
    if (row && col) {
      this.apply([{ row, col, text }]);
    }
  }

  /** The refused input the page still shows. */
  private refused = '';

  private refuse(text: string): void {
    this.refused = text;
    this.notify.emit({ kind: 'error', text, refused: true });
  }

  /**
   * Parses texts and emits the changes that differ from the current values (recorded for Ctrl+Z). `done` ("{n} cells
   * pasted") is told first: what went wrong must stay on screen.
   */
  private apply(edits: { row: GridRow; col: GridColumn; text: string }[], done?: string): void {
    const changes: GridChange[] = [];
    const undo: GridChange[] = [];
    let bad = 0;
    let firstError = '';
    for (const { row, col, text } of edits) {
      const x = this.cell()(row, col);
      if (!x.edit) {
        continue;
      }
      const parsed = this.parse()(row, col, text);
      if ('error' in parsed) {
        bad++;
        firstError ||= parsed.error;
        continue;
      }
      if (parsed.value === (x.value ?? null)) {
        continue;
      }
      changes.push({ rowId: row.id, colKey: col.key, value: parsed.value });
      undo.push({ rowId: row.id, colKey: col.key, value: x.value ?? null });
    }
    if (done && changes.length) {
      this.notify.emit({ kind: 'ok', text: done.replace('{n}', `${changes.length}`) });
    }
    if (bad) {
      this.refuse(firstError);
    } else if (this.refused) {
      this.notify.emit({ kind: 'clear', text: this.refused });
      this.refused = '';
    }
    if (changes.length) {
      this.undoStack.push(undo);
      this.commit.emit(changes);
    }
  }

  private rangeEdits(
    textOf: (r: number, c: number) => string | null,
  ): { row: GridRow; col: GridColumn; text: string }[] {
    const g = this.range();
    const edits: { row: GridRow; col: GridColumn; text: string }[] = [];
    for (let r = g.r0; r <= g.r1; r++) {
      for (let c = g.c0; c <= g.c1; c++) {
        const text = textOf(r, c);
        const row = this.dataRows()[r];
        const col = this.shown()[c];
        if (text !== null && row && col) {
          edits.push({ row, col, text });
        }
      }
    }
    return edits;
  }

  private clearRange(): void {
    this.apply(this.rangeEdits(() => ''));
  }

  private fillDown(): void {
    const g = this.range();
    if (g.r1 === g.r0) {
      return;
    }
    this.apply(
      this.rangeEdits((r, c) =>
        r === g.r0 ? null : (this.cellAt(g.r0, c)?.raw ?? this.cellAt(g.r0, c)?.text ?? ''),
      ),
      this.localization.targetPlan.grid.filledDown,
    );
  }

  private undo(): void {
    const last = this.undoStack.pop();
    if (!last) {
      this.notify.emit({ kind: 'ok', text: this.localization.targetPlan.grid.nothingToUndo });
      return;
    }
    this.notify.emit({
      kind: 'ok',
      text: this.localization.targetPlan.grid.undone.replace('{n}', `${last.length}`),
    });
    this.commit.emit(last);
  }

  /** The event belongs to a button, a search box… of the page inside the table, not to the cells. */
  private fromControl(event: Event): boolean {
    return !!(event.target as HTMLElement).closest('.slot, button');
  }

  protected onCopy(event: ClipboardEvent): void {
    if (this.editing() || this.fromControl(event)) {
      return;
    }
    event.preventDefault();
    const g = this.range();
    const lines: string[] = [];
    for (let r = g.r0; r <= g.r1; r++) {
      const cells: string[] = [];
      for (let c = g.c0; c <= g.c1; c++) {
        const x = this.cellAt(r, c);
        cells.push(x?.raw ?? x?.text ?? '');
      }
      lines.push(cells.join('\t'));
    }
    event.clipboardData?.setData('text/plain', lines.join('\n'));
  }

  /** Pastes a block (tab / new line separated, as Excel copies it); one value fills the whole selection. */
  protected onPaste(event: ClipboardEvent): void {
    if (this.editing() || this.fromControl(event)) {
      return;
    }
    event.preventDefault();
    const text = event.clipboardData?.getData('text/plain') ?? '';
    const grid = text
      .replace(/\r/g, '')
      .replace(/\n$/, '')
      .split('\n')
      .map((line) => line.split('\t'));
    const g = this.range();
    const single = grid.length === 1 && grid[0].length === 1;
    const height = single ? g.r1 - g.r0 + 1 : grid.length;
    const width = single ? g.c1 - g.c0 + 1 : grid[0].length;
    const edits: { row: GridRow; col: GridColumn; text: string }[] = [];
    for (let i = 0; i < height; i++) {
      for (let j = 0; j < width; j++) {
        const row = this.dataRows()[g.r0 + i];
        const col = this.shown()[g.c0 + j];
        const value = single ? grid[0][0] : grid[i]?.[j];
        if (row && col && value !== undefined) {
          edits.push({ row, col, text: value });
        }
      }
    }
    this.apply(edits, this.localization.targetPlan.grid.pasted);
  }

  protected onKey(event: KeyboardEvent): void {
    if (this.fromControl(event)) {
      return;
    }
    const current = this.editing();
    if (current && this.rowIndex().has(current.rowId)) {
      // keys typed before the editor got focus still belong to the cell (fast typing, paste-like input)
      if (!event.ctrlKey && !event.metaKey && !event.altKey && event.key.length === 1) {
        event.preventDefault();
        this.editing.set({ ...current, text: current.text + event.key });
      } else {
        this.onEditorKey(event);
      }
      return;
    }
    if (!this.dataRows().length) {
      return;
    }
    const ctrl = event.ctrlKey || event.metaKey;
    const moves: Record<string, [number, number]> = {
      ArrowUp: [-1, 0],
      ArrowDown: [1, 0],
      ArrowLeft: [0, -1],
      ArrowRight: [0, 1],
    };
    const move = moves[event.key];
    const { r, c } = this.act();
    if (move) {
      event.preventDefault();
      if (ctrl) {
        this.select(
          move[0] ? (move[0] < 0 ? 0 : this.dataRows().length - 1) : r,
          move[1] ? (move[1] < 0 ? 0 : this.shown().length - 1) : c,
          event.shiftKey,
        );
      } else {
        this.select(r + move[0], c + move[1], event.shiftKey);
      }
    } else if (event.key === 'Tab') {
      const next = c + (event.shiftKey ? -1 : 1);
      // past the last column the focus goes on to the buttons
      if (this.shown()[next]) {
        event.preventDefault();
        this.select(r, next);
      }
    } else if (event.key === 'Enter') {
      event.preventDefault();
      this.select(r + (event.shiftKey ? -1 : 1), c);
    } else if (event.key === ' ') {
      event.preventDefault();
      const row = this.dataRows()[r];
      if (row?.open !== undefined) {
        this.toggleRow.emit(row);
      }
    } else if (event.key === 'F2') {
      event.preventDefault();
      this.startEdit();
    } else if (event.key === 'Delete' || event.key === 'Backspace') {
      event.preventDefault();
      this.clearRange();
    } else if (ctrl && event.key.toLowerCase() === 'z') {
      event.preventDefault();
      this.undo();
    } else if (ctrl && event.key.toLowerCase() === 'd') {
      event.preventDefault();
      this.fillDown();
    } else if (ctrl && event.key.toLowerCase() === 'a') {
      event.preventDefault();
      this.anchor.set(this.at(0, 0));
      this.active.set(this.at(this.dataRows().length - 1, this.shown().length - 1));
    } else if (!ctrl && !event.altKey && event.key.length === 1 && /[\d.,+\-=]/.test(event.key)) {
      event.preventDefault();
      this.startEdit(event.key);
    }
  }
}
