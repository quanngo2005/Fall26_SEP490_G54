import { TestBed } from '@angular/core/testing';
import { UiSelectComponent } from './ui-select.component';

describe('UiSelectComponent search', () => {
  function open(count: number) {
    const fixture = TestBed.createComponent(UiSelectComponent);
    const names = ['Đặng An', 'Lê Bình', 'Trần Chi', 'Vũ Dung', 'Hồ Em', 'Ngô Phú', 'Bùi Giang'];
    fixture.componentRef.setInput(
      'options',
      [...names, 'Mai Hà', 'Cao Ích'].slice(0, count).map((label) => ({ value: label, label })),
    );
    fixture.componentRef.setInput('searchPlaceholder', 'Tìm');
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    root.querySelector<HTMLButtonElement>('.ui-select-trigger')!.click();
    fixture.detectChanges();
    return { fixture, root };
  }

  it('offers a search box only for a long list', () => {
    expect(open(8).root.querySelector('.ui-select-search')).toBeNull();
    expect(open(9).root.querySelector('.ui-select-search')).not.toBeNull();
  });

  it('narrows the options without accents and picks the one left', () => {
    const { fixture, root } = open(9);
    const picked = jasmine.createSpy();
    fixture.componentInstance.valueChange.subscribe(picked);
    const box = root.querySelector<HTMLInputElement>('.ui-select-search input')!;
    box.value = 'binh';
    box.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    const options = root.querySelectorAll<HTMLElement>('[role=option]');
    expect(options.length).toBe(1);
    options[0].click();
    expect(picked).toHaveBeenCalledOnceWith('Lê Bình');
  });
});
