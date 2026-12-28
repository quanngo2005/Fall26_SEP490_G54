import { TestBed } from '@angular/core/testing';
import { I18nService } from '../../../core/i18n/i18n.service';
import { SplitState, SplitStateComponent } from './split-state.component';

describe('SplitStateComponent', () => {
  function show(text: string, state: SplitState | null): HTMLElement {
    TestBed.inject(I18nService).setLanguage('vi');
    const fixture = TestBed.createComponent(SplitStateComponent);
    fixture.componentRef.setInput('text', text);
    fixture.componentRef.setInput('state', state);
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  it('ticks a number that adds up', () => {
    const cell = show('412', { done: true, note: '' });
    expect(cell.querySelector('.given.done')?.textContent).toBe('412');
    expect(cell.querySelector('[role=img]')?.getAttribute('aria-label')).toBe('Đã chia đủ');
    expect(cell.querySelector('em')).toBeNull();
  });

  it('says what is missing, and marks what is too much', () => {
    const short = show('230', { done: false, note: 'thiếu 182' });
    expect(short.querySelector('em:not(.over)')?.textContent).toBe('thiếu 182');
    expect(short.querySelector('[role=img]')).toBeNull();
    const over = show('430', { done: false, note: 'vượt 18', over: true });
    expect(over.querySelector('em.over')?.textContent).toBe('vượt 18');
  });

  it('is only the words of the heading without a state', () => {
    const heading = show('Đã chia', null);
    expect(heading.textContent?.trim()).toBe('Đã chia');
    expect(heading.querySelector('em, [role=img]')).toBeNull();
  });

  it('puts the boxes of every row at one place, whatever their words', () => {
    const edges = ['thiếu 1', 'vượt 104.960'].map((note) => {
      const cell = show('0/4 phòng', { done: false, note });
      cell.style.width = '160px';
      document.body.append(cell);
      const box = cell.querySelector('em')!.getBoundingClientRect();
      cell.remove();
      return [Math.round(box.width), Math.round(box.left)];
    });
    expect(edges[0]).toEqual(edges[1]);
  });
});
