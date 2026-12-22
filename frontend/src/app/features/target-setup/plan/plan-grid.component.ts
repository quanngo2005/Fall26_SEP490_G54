import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  ElementRef,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { LocalizedComponent } from '../../../core/i18n/localized.component';

/** A column of the grid. `frozen` columns stay visible while scrolling sideways. */
export interface GridColumn {
  key: string;
  label: string;
  width: number;
  frozen?: boolean;
  numeric?: boolean;
  /** Header shown with an edit mark (the input column). */
  editable?: boolean;
  /** Clickable header button (e.g. Q1 › ↔ ‹ Q1 to expand/collapse months). */
  toggleable?: boolean;
  /** Expanded sub-column (e.g. T1, T2, T3 under Q1). */
  subCol?: boolean;
  /** Locked period column (read-only with lock indicator). */
  locked?: boolean;
}

/** A row: `band` rows are group titles, everything else is a data row identified by `id`. */
export interface GridRow {
  id: string;
  band?: string;
  /** Total rows are bold; `first` draws the rule above them; `bad` colours a gap row red. */
  kind?: 'first' | 'total' | 'bad';
}

export type CellTone = 'user' | 'sug' | 'imp' | 'empty' | 'na' | 'ro' | 'ok' | 'warn';

export interface GridCell {
  /** Text shown in the cell. */
  text: string;
  /** Raw text put in the editor and the formula bar (defaults to `text`). */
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
  /** Red "not entered" dot before the text. */
  missing?: boolean;
  /** Pinned lock icon on the left edge of the cell (never shifts with number width). */
  locked?: boolean;
  /** Tooltip of the cell. */
  title?: string;
  /** Status badge instead of a text. */
  badge?: { text: string; tone: 'ok' | 'warn' | 'err' | 'info' } | null;
}

/** Parsed input: a raw value (null clears) or an error message for the user. */
export type GridParse = { value: number | null } | { error: string };

/** A message for the page banner: `ok` for done actions, `error` for refused input. */
export interface GridNotice {
  kind: 'ok' | 'error';
  text: string;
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

/**
 * Excel-like grid used inside the year-plan cards. Click / drag / Shift+click selects a range; arrows, Tab and Enter
 * move; typing or F2 / double click edits; Delete clears; Ctrl+C / Ctrl+V copy and paste blocks (also from Excel);
 * Ctrl+D fills down; Ctrl+Z undoes the grid's own edits. The parent owns the data: the grid reads cells through
 * `cell` and reports edits through `commit`.
 */
@Component({
  selector: 'app-plan-grid',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './plan-grid.component.html',
  styleUrl: './plan-grid.component.scss',
})
export class PlanGridComponent extends LocalizedComponent {
  readonly columns = input.required<GridColumn[]>();
  readonly rows = input.required<GridRow[]>();
  readonly canRemoveRow = input(false);
  readonly removeRow = output<GridRow>();
  readonly cell = input.required<(row: GridRow, col: GridColumn) => GridCell>();
  readonly parse = input.required<(row: GridRow, col: GridColumn, text: string) => GridParse>();
  readonly address = input<(row: GridRow, col: GridColumn) => string>(
    (row, col) => `${row.id} › ${col.label}`,
  );
  readonly formatTotal = input<(value: number, unit: string) => string>((value) => `${value}`);
  readonly fxHint = input('');
  readonly fxHelp = input('');
  /** Bumped by the parent after the data changed, so the cells re-read. */
  readonly version = input(0);
  /** Row the parent has picked (its name cell is highlighted). */
  readonly pickedRow = input<string | null>(null);

  readonly commit = output<GridChange[]>();
  readonly notify = output<GridNotice>();
  /** The active cell moved to another row with the keyboard. */
  readonly selectRow = output<GridRow>();
  /** A row was clicked (not Shift+click, not the second click of a double click). */
  readonly clickRow = output<GridRow>();
  /** A toggleable column header was clicked (e.g. expand/collapse quarter months). */
  readonly headerClick = output<GridColumn>();

  private readonly scroller = viewChild<ElementRef<HTMLElement>>('scroller');
  private readonly editor = viewChild<ElementRef<HTMLInputElement>>('editor');

  protected readonly act = signal<Pos>({ r: 0, c: 0 });
  protected readonly anc = signal<Pos>({ r: 0, c: 0 });
  protected readonly editing = signal<{ pos: Pos; text: string } | null>(null);
  protected readonly formulaText = signal('');
  private dragging = false;
  private readonly undoStack: GridChange[][] = [];

  /** Data rows only (band rows cannot be selected). */
  protected readonly dataRows = computed(() => this.rows().filter((r) => !r.band));
  protected readonly view = computed(() => {
    let r = 0;
    return this.rows().map((row) => (row.band ? { row, r: -1 } : { row, r: r++ }));
  });
  protected readonly frozenLeft = computed(() => {
    let left = 0;
    return this.columns().map((col) => {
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
  protected readonly activeCell = computed(() => {
    this.version();
    const row = this.dataRows()[this.act().r];
    const col = this.columns()[this.act().c];
    return row && col ? { row, col, cell: this.cell()(row, col) } : null;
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
    // keep the formula bar on the active cell (unless the user is typing in it)
    effect(() => {
      const active = this.activeCell();
      this.formulaText.set(active ? (active.cell.raw ?? active.cell.text) : '');
    });
    effect(() => {
      const box = this.editor();
      if (box && this.editing()) {
        box.nativeElement.focus();
      }
    });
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
    const col = this.columns()[c];
    return row && col ? this.cell()(row, col) : null;
  }

  // ---------------------------------------------------------------- selection

  private select(r: number, c: number, extend = false, byMouse = false): void {
    const pos = {
      r: Math.max(0, Math.min(this.dataRows().length - 1, r)),
      c: Math.max(0, Math.min(this.columns().length - 1, c)),
    };
    this.act.set(pos);
    if (!extend) {
      this.anc.set(pos);
    }
    const row = this.dataRows()[pos.r];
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
          this.columns().findIndex((col) => col.key === colKey),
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
    if (this.editing()) {
      this.finishEdit(this.editing()!.text);
    }
    this.select(r, c, event.shiftKey, true);
    const row = this.dataRows()[r];
    // the second click of a double click (edit) must not undo the first one's pick
    if (row && !event.shiftKey && event.detail < 2) {
      this.clickRow.emit(row);
    }
    this.dragging = true;
  }

  protected onMouseEnter(r: number, c: number): void {
    if (this.dragging && r >= 0) {
      this.act.set({ r, c });
    }
  }

  protected onMouseUp(): void {
    this.dragging = false;
  }

  // ---------------------------------------------------------------- editing

  protected startEdit(initial?: string): void {
    const x = this.cellAt(this.act().r, this.act().c);
    if (!x?.edit) {
      this.notify.emit({ kind: 'error', text: this.localization.targetPlan.grid.readOnly });
      return;
    }
    this.editing.set({ pos: this.act(), text: initial ?? x.raw ?? x.text });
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
      this.finishEdit(current.text);
      if (event.key === 'Tab') {
        this.select(this.act().r, this.act().c + (event.shiftKey ? -1 : 1));
      } else {
        this.select(this.act().r + (event.shiftKey ? -1 : 1), this.act().c);
      }
      this.scroller()?.nativeElement.focus({ preventScroll: true });
    } else if (event.key === 'Escape') {
      event.preventDefault();
      this.editing.set(null);
      this.scroller()?.nativeElement.focus({ preventScroll: true });
    }
  }

  protected onEditorBlur(): void {
    const current = this.editing();
    if (current) {
      this.finishEdit(current.text);
    }
  }

  private finishEdit(text: string): void {
    const current = this.editing();
    this.editing.set(null);
    if (!current) {
      return;
    }
    const row = this.dataRows()[current.pos.r];
    const col = this.columns()[current.pos.c];
    if (row && col) {
      this.apply([{ row, col, text }]);
    }
  }

  /** Parses texts and emits the changes that differ from the current values (recorded for Ctrl+Z). */
  private apply(edits: { row: GridRow; col: GridColumn; text: string }[]): number {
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
    if (bad) {
      this.notify.emit({ kind: 'error', text: firstError });
    }
    if (changes.length) {
      this.undoStack.push(undo);
      this.commit.emit(changes);
    }
    return changes.length;
  }

  protected commitFormula(): void {
    const active = this.activeCell();
    if (!active?.cell.edit) {
      return;
    }
    this.apply([{ row: active.row, col: active.col, text: this.formulaText() }]);
    this.select(this.act().r + 1, this.act().c);
    this.scroller()?.nativeElement.focus({ preventScroll: true });
  }

  protected onFormulaInput(text: string): void {
    this.formulaText.set(text);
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
        const col = this.columns()[c];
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
    const n = this.apply(
      this.rangeEdits((r, c) =>
        r === g.r0 ? null : (this.cellAt(g.r0, c)?.raw ?? this.cellAt(g.r0, c)?.text ?? ''),
      ),
    );
    if (n) {
      this.notify.emit({
        kind: 'ok',
        text: this.localization.targetPlan.grid.filledDown.replace('{n}', `${n}`),
      });
    }
  }

  private undo(): void {
    const last = this.undoStack.pop();
    if (!last) {
      this.notify.emit({ kind: 'ok', text: this.localization.targetPlan.grid.nothingToUndo });
      return;
    }
    this.commit.emit(last);
    this.notify.emit({
      kind: 'ok',
      text: this.localization.targetPlan.grid.undone.replace('{n}', `${last.length}`),
    });
  }

  protected onCopy(event: ClipboardEvent): void {
    if (this.editing()) {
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
    if (this.editing()) {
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
        const col = this.columns()[g.c0 + j];
        const value = single ? grid[0][0] : grid[i]?.[j];
        if (row && col && value !== undefined) {
          edits.push({ row, col, text: value });
        }
      }
    }
    const n = this.apply(edits);
    this.notify.emit({
      kind: 'ok',
      text: this.localization.targetPlan.grid.pasted.replace('{n}', `${n}`),
    });
  }

  protected onKey(event: KeyboardEvent): void {
    const current = this.editing();
    if (current) {
      // keys typed before the editor got focus still belong to the cell (fast typing, paste-like input)
      if (!event.ctrlKey && !event.metaKey && !event.altKey && event.key.length === 1) {
        event.preventDefault();
        this.editing.set({ ...current, text: current.text + event.key });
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
          move[1] ? (move[1] < 0 ? 0 : this.columns().length - 1) : c,
          event.shiftKey,
        );
      } else {
        this.select(r + move[0], c + move[1], event.shiftKey);
      }
    } else if (event.key === 'Tab') {
      event.preventDefault();
      this.select(r, c + (event.shiftKey ? -1 : 1));
    } else if (event.key === 'Enter') {
      event.preventDefault();
      this.select(r + (event.shiftKey ? -1 : 1), c);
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
      this.anc.set({ r: 0, c: 0 });
      this.act.set({ r: this.dataRows().length - 1, c: this.columns().length - 1 });
    } else if (!ctrl && !event.altKey && event.key.length === 1 && /[\d.,+\-=]/.test(event.key)) {
      event.preventDefault();
      this.startEdit(event.key);
    }
  }
}
