import { ComponentFixture, TestBed } from '@angular/core/testing';
import { I18nService } from '../../../core/i18n/i18n.service';
import { PlanRowPickerComponent, RowPickerOption } from './plan-row-picker.component';

describe('PlanRowPickerComponent', () => {
  let fixture: ComponentFixture<PlanRowPickerComponent>;
  let picked: string[][];

  const options: RowPickerOption[] = [
    { id: 'd1', label: 'PGD Cửa Bắc', sub: 'PGD_CB', category: 'Phòng giao dịch' },
    { id: 'd2', label: 'PGD Cổ Linh', sub: 'PGD_CL', category: 'Phòng giao dịch' },
    { id: 'd3', label: 'Phòng Kinh doanh', sub: 'KD', category: 'Phòng nghiệp vụ' },
  ];

  beforeEach(() => {
    picked = [];
    TestBed.inject(I18nService).setLanguage('vi');
    fixture = TestBed.createComponent(PlanRowPickerComponent);
    fixture.componentRef.setInput('buttonLabel', 'Thêm phòng');
    fixture.componentRef.setInput('searchPlaceholder', 'Tìm phòng...');
    fixture.componentRef.setInput('allCategoriesLabel', 'Tất cả danh mục');
    fixture.componentRef.setInput('emptyLabel', 'Không có kết quả');
    fixture.componentRef.setInput('options', options);
    fixture.componentInstance.pick.subscribe((ids) => picked.push(ids));
    fixture.detectChanges();
  });

  const find = <T extends HTMLElement>(selector: string) =>
    fixture.nativeElement.querySelector(selector) as T;
  const click = (selector: string) => {
    find(selector).click();
    fixture.detectChanges();
  };
  const items = () =>
    [...fixture.nativeElement.querySelectorAll('.picker-item input')] as HTMLInputElement[];
  const enter = (selector: string, value: string, event: string) => {
    find<HTMLInputElement | HTMLSelectElement>(selector).value = value;
    find(selector).dispatchEvent(new Event(event));
    fixture.detectChanges();
  };

  it('opens as a popover and adds the checked items', () => {
    click('.picker-trigger');
    expect(find('.picker-menu').matches(':popover-open')).toBeTrue();
    expect(items().length).toBe(3);
    expect(find<HTMLButtonElement>('.picker-btn-apply').disabled).toBeTrue();

    items()[0].click();
    items()[2].click();
    fixture.detectChanges();
    expect(find('.picker-btn-apply').textContent?.trim()).toBe('Thêm (2)');
    click('.picker-btn-apply');

    expect(picked).toEqual([['d1', 'd3']]);
    expect(find('.picker-menu')).toBeNull();
  });

  it('adds every item of the chosen category at once', () => {
    click('.picker-trigger');
    enter('.picker-select', 'Phòng giao dịch', 'change');
    expect(find('.picker-btn-all').textContent?.trim()).toBe('Thêm tất cả (2)');

    click('.picker-btn-all');

    expect(picked).toEqual([['d1', 'd2']]);
  });

  it('checks and unchecks every item found by the search', () => {
    click('.picker-trigger');
    enter('.picker-search', 'pgd_', 'input');
    expect(find('.picker-all').textContent?.trim()).toBe('Chọn tất cả (2)');

    click('.picker-all input');
    expect(items().map((i) => i.checked)).toEqual([true, true]);
    click('.picker-all input');
    expect(items().map((i) => i.checked)).toEqual([false, false]);

    enter('.picker-search', 'không có', 'input');
    expect(find('.picker-empty').textContent).toContain('Không có kết quả');
  });

  it('forgets the checked items when the browser closes the popover', () => {
    click('.picker-trigger');
    items()[0].click();

    find('.picker-menu').dispatchEvent(
      new ToggleEvent('toggle', { oldState: 'open', newState: 'closed' }),
    );
    fixture.detectChanges();
    expect(find('.picker-menu')).toBeNull();

    click('.picker-trigger');
    expect(items().some((i) => i.checked)).toBeFalse();
    expect(picked).toEqual([]);
  });

  it('follows the language', () => {
    TestBed.inject(I18nService).setLanguage('en');
    click('.picker-trigger');

    expect(find('.picker-all').textContent?.trim()).toBe('Select all (3)');
    expect(find('.picker-btn-cancel').textContent?.trim()).toBe('Cancel');
    TestBed.inject(I18nService).setLanguage('vi');
  });

  it('cannot be opened without options', () => {
    fixture.componentRef.setInput('options', []);
    fixture.detectChanges();

    expect(find<HTMLButtonElement>('.picker-trigger').disabled).toBeTrue();
  });
});
