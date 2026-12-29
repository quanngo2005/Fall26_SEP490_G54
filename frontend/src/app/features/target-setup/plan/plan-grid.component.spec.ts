import { ComponentFixture, TestBed } from '@angular/core/testing';
import { I18nService } from '../../../core/i18n/i18n.service';
import {
  GridCell,
  GridChange,
  GridColumn,
  GridNotice,
  GridRow,
  PlanGridComponent,
} from './plan-grid.component';

describe('PlanGridComponent', () => {
  const columns: GridColumn[] = [
    { key: 'name', label: 'Tên', width: 120, frozen: true },
    { key: 'plan', label: 'KH', width: 100, numeric: true, editable: true },
  ];
  const rows: GridRow[] = [{ id: 'a' }, { id: 'b' }];
  let values: Record<string, number | null>;
  let fixture: ComponentFixture<PlanGridComponent>;
  let commits: GridChange[][];
  let notices: GridNotice[];

  beforeEach(() => {
    values = { a: 10, b: 20 };
    commits = [];
    notices = [];
    TestBed.inject(I18nService).setLanguage('vi');
    fixture = TestBed.createComponent(PlanGridComponent);
    fixture.componentRef.setInput('columns', columns);
    fixture.componentRef.setInput('rows', rows);
    fixture.componentRef.setInput('cell', (row: GridRow, col: GridColumn): GridCell =>
      col.key === 'name'
        ? { text: row.id }
        : { text: `${values[row.id] ?? ''}`, edit: true, value: values[row.id], unit: 'KH' },
    );
    fixture.componentRef.setInput('parse', (_r: GridRow, _c: GridColumn, text: string) =>
      text === ''
        ? { value: null }
        : Number.isFinite(Number(text))
          ? { value: Number(text) }
          : { error: 'bad' },
    );
    fixture.componentInstance.commit.subscribe((c) => commits.push(c));
    fixture.componentInstance.notify.subscribe((n) => notices.push(n));
    fixture.detectChanges();
  });

  const key = (k: string, extra: KeyboardEventInit = {}) => {
    const grid = fixture.nativeElement.querySelector('[role="grid"]') as HTMLElement;
    grid.dispatchEvent(
      new KeyboardEvent('keydown', { key: k, bubbles: true, cancelable: true, ...extra }),
    );
    fixture.detectChanges();
  };

  it('refuses to edit a read-only cell', () => {
    key('F2');
    expect(notices).toEqual([jasmine.objectContaining({ kind: 'error' })]);
  });

  it('clears a cell with Delete and undoes it with Ctrl+Z as an info message', () => {
    key('ArrowRight');
    key('Delete');
    expect(commits[0]).toEqual([{ rowId: 'a', colKey: 'plan', value: null }]);
    key('z', { ctrlKey: true });
    expect(commits[1]).toEqual([{ rowId: 'a', colKey: 'plan', value: 10 }]);
    expect(notices.at(-1)?.kind).toBe('ok');
  });

  it('leaves what went wrong with a paste on screen', () => {
    fixture.componentInstance.commit.subscribe(() =>
      fixture.componentInstance.notify.emit({ kind: 'error', text: 'x' }),
    );
    key('ArrowRight');
    const clipboardData = new DataTransfer();
    clipboardData.setData('text/plain', '5');
    fixture.nativeElement
      .querySelector('.grid-scroll')
      .dispatchEvent(new ClipboardEvent('paste', { clipboardData, bubbles: true }));

    expect(commits[0]).toEqual([{ rowId: 'a', colKey: 'plan', value: 5 }]);
    expect(notices.map((n) => n.kind)).toEqual(['ok', 'error']);
  });

  it('keeps every digit typed quickly before the editor has focus', () => {
    key('ArrowRight');
    key('1');
    key('2');
    key('3');
    const editor = fixture.nativeElement.querySelector('input.grid-editor') as HTMLInputElement;
    expect(editor.value).toBe('123');
    editor.dispatchEvent(
      new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true }),
    );
    fixture.detectChanges();
    expect(commits[0]).toEqual([{ rowId: 'a', colKey: 'plan', value: 123 }]);
  });

  it('takes Enter and Escape pressed before the editor has focus', () => {
    key('ArrowRight');
    key('7');
    key('Enter');
    expect(commits).toEqual([[{ rowId: 'a', colKey: 'plan', value: 7 }]]);

    key('8');
    key('Escape');
    expect(fixture.nativeElement.querySelector('input.grid-editor')).toBeNull();
    expect(commits.length).toBe(1);
  });

  it('takes the refused input off the page once a right number is typed', () => {
    key('ArrowRight');
    key('-');
    key('x');
    key('Enter');
    expect(commits).toEqual([]);
    expect(notices).toEqual([{ kind: 'error', text: 'bad', refused: true }]);

    key('5');
    key('Enter');
    expect(commits).toEqual([[{ rowId: 'b', colKey: 'plan', value: 5 }]]);
    expect(notices.at(-1)).toEqual({ kind: 'clear', text: 'bad' });
  });

  it('reports a clicked row (not the second click of a double click) and highlights the picked row', () => {
    const clicked: string[] = [];
    const moved: string[] = [];
    fixture.componentInstance.clickRow.subscribe((e) =>
      clicked.push(`${e.row.id}.${e.column.key}`),
    );
    fixture.componentInstance.selectRow.subscribe((r) => moved.push(r.id));
    const cell = () =>
      fixture.nativeElement.querySelector('td[data-r="1"][data-c="1"]') as HTMLElement;

    cell().dispatchEvent(new MouseEvent('mousedown', { bubbles: true, detail: 1 }));
    cell().dispatchEvent(new MouseEvent('mousedown', { bubbles: true, detail: 2 }));
    expect(clicked).toEqual(['b.plan']);
    expect(moved).toEqual([]);

    key('ArrowUp');
    expect(moved).toEqual(['a']);

    fixture.componentRef.setInput('pickedRow', 'b');
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('tr.picked td')?.textContent).toContain('b');
  });

  const setRows = (next: GridRow[]) => {
    fixture.componentRef.setInput('rows', next);
    fixture.detectChanges();
  };
  const editor = () =>
    fixture.nativeElement.querySelector('input.grid-editor') as HTMLInputElement | null;
  const enter = () => {
    editor()!.dispatchEvent(
      new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true }),
    );
    fixture.detectChanges();
  };

  it('leaves the keys, copy and paste of a control inside the table to that control', () => {
    setRows([...rows, { id: 's', slot: 'actions' }]);
    key('ArrowRight');
    const inside = fixture.nativeElement.querySelector('.slot-inner') as HTMLElement;
    const events = [
      ...['Backspace', ' ', 'Enter', '1', 'Tab', 'ArrowDown'].map(
        (k) => new KeyboardEvent('keydown', { key: k, bubbles: true, cancelable: true }),
      ),
      new ClipboardEvent('paste', { bubbles: true, cancelable: true }),
      new ClipboardEvent('copy', { bubbles: true, cancelable: true }),
    ];
    events.forEach((e) => inside.dispatchEvent(e));
    fixture.detectChanges();

    expect(events.some((e) => e.defaultPrevented)).toBeFalse();
    expect(commits).toEqual([]);
    expect(editor()).toBeNull();
  });

  it('saves a number on the row it was typed in when a row above it goes away', () => {
    key('ArrowRight');
    key('ArrowDown');
    key('7');
    setRows([{ id: 'b' }, { id: 'c' }]);
    expect(editor()?.value).toBe('7');

    enter();

    expect(commits).toEqual([[{ rowId: 'b', colKey: 'plan', value: 7 }]]);
    key('Delete');
    expect(commits.length).toBe(1); // moved on to c, which is empty
  });

  it('goes to the next row with Enter even when saving takes the row away', () => {
    values = { a: 10, b: 20, c: 30 };
    setRows([{ id: 'a' }, { id: 'b' }, { id: 'c' }]);
    fixture.componentInstance.commit.subscribe(() =>
      fixture.componentRef.setInput('rows', [{ id: 'b' }, { id: 'c' }]),
    );
    key('ArrowRight');
    key('7');
    enter();
    key('Delete');

    expect(commits.map((c) => c[0].rowId)).toEqual(['a', 'b']);
  });

  it('goes on with the next row left when several rows go away', () => {
    values = { a: 10, b: 20, c: 30, d: 40 };
    setRows([{ id: 'a' }, { id: 'b' }, { id: 'c' }, { id: 'd' }]);
    key('ArrowRight');
    key('ArrowDown');
    setRows([{ id: 'c' }, { id: 'd' }]);
    key('Delete');

    expect(commits.map((c) => c[0].rowId)).toEqual(['c']);
  });

  it('keeps what is typed on a double click in the input', () => {
    key('ArrowRight');
    key('7');
    editor()!.dispatchEvent(new MouseEvent('dblclick', { bubbles: true }));
    fixture.detectChanges();

    expect(editor()?.value).toBe('7');
  });

  it('does not save half a number when its row moves', async () => {
    key('ArrowRight');
    key('ArrowDown');
    key('7');
    setRows([{ id: 'b' }, { id: 'a' }]);
    await Promise.resolve();
    expect(commits).toEqual([]);
    expect(document.activeElement).toBe(editor());

    // sent by hand too: a test window in the background gets no focus events
    const box = editor()!;
    box.blur();
    box.dispatchEvent(new FocusEvent('blur'));
    await Promise.resolve();
    expect(commits).toEqual([[{ rowId: 'b', colKey: 'plan', value: 7 }]]);
  });

  it('drops the number typed in a row that is gone', () => {
    key('ArrowRight');
    key('7');
    setRows([{ id: 'b' }]);
    key('ArrowDown');

    expect(editor()).toBeNull();
    expect(commits).toEqual([]);
  });

  it('keeps working when a search leaves fewer rows, or none', () => {
    key('ArrowDown');
    setRows([{ id: 'a', open: false }]);
    const toggled: string[] = [];
    fixture.componentInstance.toggleRow.subscribe((r) => toggled.push(r.id));
    key(' ');
    expect(toggled).toEqual(['a']);
    setRows([]);
    key(' ');
    expect(toggled).toEqual(['a']);
  });

  it('lets Tab leave the table after the last column', () => {
    const grid = fixture.nativeElement.querySelector('[role="grid"]') as HTMLElement;
    const tab = () => {
      const event = new KeyboardEvent('keydown', { key: 'Tab', bubbles: true, cancelable: true });
      grid.dispatchEvent(event);
      return event.defaultPrevented;
    };
    expect([tab(), tab()]).toEqual([true, false]);
  });

  it('fills down the selection with Ctrl+D', () => {
    key('ArrowRight');
    key('ArrowDown', { shiftKey: true });
    key('d', { ctrlKey: true });
    expect(commits[0]).toEqual([{ rowId: 'b', colKey: 'plan', value: 10 }]);
  });

  const texts = (selector: string) =>
    [...fixture.nativeElement.querySelectorAll(selector)].map((e: Element) =>
      e.textContent?.trim(),
    );

  it('opens and closes a row from its name or with Space, without picking it', () => {
    const toggled: string[] = [];
    const clicked: string[] = [];
    fixture.componentInstance.toggleRow.subscribe((r) => toggled.push(r.id));
    fixture.componentInstance.clickRow.subscribe((e) => clicked.push(e.row.id));
    fixture.componentRef.setInput('rows', [{ id: 'a', open: false }, { id: 'b' }]);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelectorAll('.arrow').length).toBe(1);

    fixture.nativeElement
      .querySelector('td[data-r="0"][data-c="0"]')
      .dispatchEvent(new MouseEvent('mousedown', { bubbles: true, detail: 1 }));
    key(' ');
    key('ArrowDown');
    key(' ');

    expect(toggled).toEqual(['a', 'a']);
    expect(clicked).toEqual([]);
  });

  it('skips title and slot rows when moving', () => {
    const moved: string[] = [];
    fixture.componentInstance.selectRow.subscribe((r) => moved.push(r.id));
    fixture.componentRef.setInput('rows', [
      { id: 'band', band: 'Nhóm' },
      { id: 'a' },
      { id: 'slot', slot: 'chart' },
      { id: 'b' },
    ]);
    fixture.detectChanges();

    key('ArrowDown');

    expect(moved).toEqual(['b']);
    expect(texts('tr.band')).toEqual(['Nhóm']);
  });

  it('groups neighbouring columns under one heading', () => {
    fixture.componentRef.setInput('columns', [
      columns[0],
      { ...columns[1], key: 'q1', label: 'Quý 1', group: 'Chỉ tiêu 2027' },
      { ...columns[1], key: 'q2', label: 'Quý 2', group: 'Chỉ tiêu 2027' },
    ]);
    fixture.detectChanges();

    expect(texts('thead tr:first-child th')).toEqual(['', 'Chỉ tiêu 2027']);
    expect(fixture.nativeElement.querySelector('th.grouped').colSpan).toBe(2);
    expect(texts('thead tr:last-child th')).toEqual(['Tên', 'Quý 1', 'Quý 2']);
  });

  it('shows the bars and the changes on a wide screen only', () => {
    const width = spyOnProperty(window, 'innerWidth').and.returnValue(1659);
    window.dispatchEvent(new Event('resize'));
    fixture.componentRef.setInput('columns', [
      columns[0],
      { ...columns[1], deltas: true },
      {
        key: 'change',
        label: 'Chênh lệch',
        group: 'So với 2026',
        width: 84,
        chart: {
          width: 292,
          group: 'Chỉ tiêu 2027 so với thực đạt 2026',
          colors: { past: 'gray', plan: 'blue', mark: 'black' },
        },
      },
    ]);
    fixture.componentRef.setInput('cell', (_row: GridRow, col: GridColumn): GridCell =>
      col.key === 'change'
        ? { text: '+200%', compare: { plan: 300, target: 75 } }
        : { text: '10', delta: { text: '+12%', good: true } },
    );
    fixture.detectChanges();
    expect(texts('thead tr:first-child th')).toEqual(['', '', 'So với 2026']);
    expect(texts('thead tr:last-child th')).toEqual(['Tên', 'KH', 'Chênh lệch']);
    expect(texts('.delta, .compare')).toEqual([]);
    expect(fixture.nativeElement.textContent).toContain('+200%');

    width.and.returnValue(1660);
    window.dispatchEvent(new Event('resize'));
    fixture.detectChanges();

    expect(texts('th.grouped')).toEqual(['Chỉ tiêu 2027 so với thực đạt 2026']);
    expect(texts('.delta.up')).toEqual(['+12%', '+12%']);
    const place = (selector: string, side: 'width' | 'left') =>
      parseFloat(
        (fixture.nativeElement.querySelector(selector) as HTMLElement).style[side],
      ).toFixed(1);
    // last year's result is always 100 of 150; a longer bar is cut at the end
    expect(place('.compare i:first-child', 'width')).toBe('66.7');
    expect(place('.compare i:nth-child(2)', 'width')).toBe('100.0');
    expect(place('.compare b', 'left')).toBe('50.0');
  });

  it('draws a rate as a box, and what was given out with a tick or what is missing', () => {
    fixture.componentRef.setInput('columns', [
      columns[0],
      { key: 'rate', label: 'Tỷ lệ đạt', width: 80, numeric: true },
      { key: 'given', label: 'Đã chia', width: 168, numeric: true, split: true },
    ]);
    fixture.componentRef.setInput('cell', (row: GridRow, col: GridColumn): GridCell => {
      const done = row.id === 'a';
      return col.key === 'rate'
        ? { text: '68%', level: 'far' }
        : col.key === 'given'
          ? { text: done ? '412' : '309', split: { done, note: done ? '' : 'thiếu 103' } }
          : { text: row.id };
    });
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('.pill').dataset.level).toBe('far');
    expect(texts('td app-split-state')).toEqual(['412', '309thiếu 103']);
    expect(fixture.nativeElement.querySelectorAll('[aria-label="Đã chia đủ"]').length).toBe(1);
    // the heading stands over the numbers
    const right = (selector: string) =>
      Math.round(fixture.nativeElement.querySelector(selector).getBoundingClientRect().right);
    expect(right('th .given')).toBe(right('td .given'));
  });

  it('removes a row with its button', () => {
    const removed: string[] = [];
    fixture.componentInstance.removeRow.subscribe((r) => removed.push(r.id));
    fixture.componentRef.setInput('cell', (row: GridRow, col: GridColumn): GridCell =>
      col.key === 'plan' && row.id === 'b' ? { text: '', remove: 'Bỏ b' } : { text: row.id },
    );
    fixture.detectChanges();

    fixture.nativeElement.querySelector('[aria-label="Bỏ b"]').click();

    expect(removed).toEqual(['b']);
  });
});
