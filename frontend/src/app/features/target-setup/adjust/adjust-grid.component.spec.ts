import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AdjustColumn, AdjustEdit, AdjustGridComponent, AdjustRow } from './adjust-grid.component';
import { PersonAvatarComponent } from './person-avatar.component';

@Component({
  imports: [AdjustGridComponent],
  template: `<app-adjust-grid
  caption="Chỉ tiêu"
  [columns]="columns"
  [rows]="rows"
  (toggleRow)="log.push('open ' + $event)"
  (checkRow)="log.push('pick ' + $event)"
  (act)="log.push('act ' + $event)"
  (edit)="edited = $event"
  ><ng-template #actions let-row
    ><button class="own">{{row.id}}</button></ng-template
  ></app-adjust-grid
>`,
})
class Host {
  readonly log: string[] = [];
  edited: AdjustEdit | null = null;
  readonly columns: AdjustColumn[] = [
    { id: 'name', label: 'KPI', width: 300, start: true },
    { id: 'm', label: 'Chuyển', width: 90, group: 'Tháng 12', tint: 'edit' },
    { id: 't', label: 'Chỉ tiêu', width: 90, group: 'Tháng 12', tint: 'near' },
    { id: 'r', label: 'Tỷ lệ đạt', width: 90 },
    { id: 'bars', label: '', width: 90 },
    { id: 'g', label: 'Đã chia', width: 90, split: true },
    { id: 's', label: 'Trưởng phòng', width: 90 },
  ];
  readonly rows: AdjustRow[] = [
    { id: 'band/a', kind: 'band', code: '', name: 'Kinh doanh', cells: {} },
    {
      id: 'k',
      kind: 'kpi',
      code: 'KPI_A',
      name: 'Khách hàng mới',
      open: true,
      checked: false,
      tags: [{ text: 'chưa có người nhận', tone: 'amber' }],
      cells: {
        m: { kind: 'text', text: '4', tone: 'strong' },
        g: { kind: 'split', text: '4', state: { done: true, note: '' } },
      },
    },
    {
      id: 'k|a',
      kind: 'person',
      code: 'NV1',
      name: 'Vũ Thị Thảo',
      out: true,
      cells: {
        m: { kind: 'input', value: '−4', label: 'Thảo chuyển đi', tone: 'out' },
        t: { kind: 'change', from: '8', to: '4' },
        r: { kind: 'rate', from: '75%', to: '100%', level: 'met' },
        bars: { kind: 'bars', actual: 50, forecast: 80, target: 60, before: 70 },
        g: { kind: 'split', text: '3', state: { done: false, note: 'thiếu 1' } },
      },
    },
    {
      id: 'k|b',
      kind: 'person',
      code: 'NV2',
      name: 'Phạm Thu Hương',
      cells: { m: { kind: 'input', value: '1', label: 'Hương nhận', tone: 'typed' } },
    },
    {
      id: 'k|d',
      kind: 'person',
      icon: 'department',
      code: '12 nhân sự',
      name: 'Phòng Một',
      cells: { s: { kind: 'state', text: 'Chờ xác nhận', tone: 'wait', action: 'Nhắc' } },
    },
    { id: 'k|actions', kind: 'actions', code: '', name: '', cells: {} },
  ];
}

describe('AdjustGridComponent', () => {
  let screen: jasmine.Spy;
  beforeEach(() => (screen = spyOnProperty(window, 'innerWidth').and.returnValue(1700)));

  it('draws every kind of cell and reports what is opened, picked and typed', () => {
    const fixture = TestBed.createComponent(Host);
    fixture.detectChanges();
    const page = fixture.nativeElement as HTMLElement;
    const host = fixture.componentInstance;

    expect(page.querySelector('.groups .named')?.getAttribute('colspan')).toBe('2');
    const [band, kpi, person, , department, actions] = Array.from(
      page.querySelectorAll('tbody tr'),
    );
    expect(band.textContent).toBe('Kinh doanh');
    expect(kpi.textContent).toContain('chưa có người nhận');
    expect(kpi.querySelector('[aria-label="Đã chia đủ"]')).not.toBeNull();
    expect(person.textContent?.replace(/\s+/g, ' ')).toContain('8 → 4');
    expect(person.querySelector('.pill')?.getAttribute('data-level')).toBe('met');
    expect((person.querySelector('.bars .plan') as HTMLElement).style.width).toBe('60%');
    expect(person.querySelector('app-split-state em')?.textContent).toBe('thiếu 1');
    // the name and the code are enough: nobody has a photo
    expect(page.querySelector('app-person-avatar')).toBeNull();
    expect(actions.querySelector('.own')?.textContent).toBe('k|actions');

    expect(department.querySelector('.state')?.getAttribute('data-tone')).toBe('wait');
    (department.querySelector('[aria-label="Nhắc Phòng Một"]') as HTMLElement).click();
    expect(host.log.splice(0)).toEqual(['act k|d']);

    (kpi.querySelector('.toggle') as HTMLElement).click();
    (kpi.querySelector('input') as HTMLElement).click();
    (kpi.querySelector('th small') as HTMLElement).click();
    (person.querySelector('th small') as HTMLElement).click();
    expect(host.log).toEqual(['open k', 'pick k', 'open k']);
    const input = person.querySelector('input.number') as HTMLInputElement;
    input.value = '5';
    input.dispatchEvent(new Event('change'));
    expect(host.edited).toEqual({ row: 'k|a', column: 'm', input, before: '−4' });
  });

  it('leaves the chart out when the screen has no room for it', () => {
    const fixture = TestBed.createComponent(Host);
    const page = fixture.nativeElement as HTMLElement;
    const headings = () => page.querySelectorAll('thead tr:last-child th').length;
    fixture.detectChanges();
    expect([headings(), page.querySelectorAll('.bars').length]).toEqual([7, 1]);

    screen.and.returnValue(1600);
    window.dispatchEvent(new Event('resize'));
    fixture.detectChanges();
    expect([headings(), page.querySelectorAll('.bars').length]).toEqual([6, 0]);
  });

  it('goes up and down the column with Enter and the arrows, and Escape puts the number back', () => {
    const fixture = TestBed.createComponent(Host);
    document.body.append(fixture.nativeElement);
    fixture.detectChanges();
    const [first, second] = Array.from(
      (fixture.nativeElement as HTMLElement).querySelectorAll<HTMLInputElement>('input.number'),
    );
    const key = (box: HTMLInputElement, name: string) =>
      box.dispatchEvent(new KeyboardEvent('keydown', { key: name, bubbles: true }));
    first.focus();
    key(first, 'Enter');
    expect(document.activeElement).toBe(second);
    key(second, 'ArrowUp');
    expect(document.activeElement).toBe(first);
    first.value = '9';
    key(first, 'Escape');
    expect(first.value).toBe('−4');
    // the last box is left, so that its number is taken
    second.focus();
    key(second, 'ArrowDown');
    expect(document.activeElement).not.toBe(second);
  });
});

describe('PersonAvatarComponent', () => {
  it('shows the last two initials and keeps one colour per person', () => {
    const draw = (name: string, seed: string): HTMLElement => {
      const fixture = TestBed.createComponent(PersonAvatarComponent);
      fixture.componentRef.setInput('name', name);
      fixture.componentRef.setInput('seed', seed);
      fixture.detectChanges();
      return (fixture.nativeElement as HTMLElement).querySelector('span') as HTMLElement;
    };
    const first = draw('Vũ Thị Thảo', 'NV034');
    expect(first.textContent).toBe('TT');
    const tone = (e: HTMLElement) => e.style.getPropertyValue('--tone');
    expect(tone(draw('Tên khác', 'NV034'))).toBe(tone(first));
    expect(tone(draw('Vũ Thị Thảo', 'NV035'))).not.toBe(tone(first));
  });
});

describe('AdjustGridComponent columns', () => {
  it('puts the boxes of a column under each other', () => {
    const fixture = TestBed.createComponent(AdjustGridComponent);
    const row = (id: string, cells: AdjustRow['cells']): AdjustRow => ({
      id,
      kind: 'person',
      code: id,
      name: id,
      cells,
    });
    fixture.componentRef.setInput('caption', 'Chỉ tiêu');
    fixture.componentRef.setInput('columns', [
      { id: 'name', label: 'KPI', width: 200, start: true },
      { id: 'r', label: 'Tỷ lệ đạt', width: 100 },
      { id: 'g', label: 'Đã chia', width: 168, split: true },
      { id: 's', label: 'Trưởng phòng', width: 164, start: true },
    ] satisfies AdjustColumn[]);
    fixture.componentRef.setInput('rows', [
      row('a', {
        r: { kind: 'rate', from: '163,1%', to: '158,8%', level: 'high' },
        g: { kind: 'split', text: '4', state: { done: false, note: 'thiếu 103' } },
        s: { kind: 'state', text: 'Chờ xác nhận', tone: 'wait', action: 'Nhắc' },
      }),
      row('b', {
        r: { kind: 'rate', from: '9%', to: '9%', level: 'far' },
        g: { kind: 'split', text: '20.110', state: { done: false, note: 'vượt 1', over: true } },
        s: { kind: 'state', text: 'Đã xác nhận', tone: 'done' },
      }),
    ]);
    fixture.detectChanges();
    const box = (selector: string) =>
      Array.from((fixture.nativeElement as HTMLElement).querySelectorAll(selector)).map((e) => {
        const { left, right } = e.getBoundingClientRect();
        return [Math.round(left), Math.round(right)];
      });
    for (const column of ['.pill', 'td .given', 'td em', 'td > .state']) {
      const [first, second] = box(column);
      expect(first).withContext(column).toEqual(second);
    }
  });
});
