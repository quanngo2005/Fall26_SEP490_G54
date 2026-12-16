import { ComponentFixture, TestBed } from '@angular/core/testing';
import { PlanRowPickerComponent, RowPickerOption } from './plan-row-picker.component';

describe('PlanRowPickerComponent', () => {
  let fixture: ComponentFixture<PlanRowPickerComponent>;
  let picked: string[];

  const options: RowPickerOption[] = [
    { id: 'd1', label: 'PGD Cửa Bắc', sub: 'PGD_CB', category: 'Phòng giao dịch' },
    { id: 'd2', label: 'PGD Cổ Linh', sub: 'PGD_CL', category: 'Phòng giao dịch' },
    { id: 'd3', label: 'Phòng Kinh doanh', sub: 'KD', category: 'Phòng nghiệp vụ' },
  ];

  beforeEach(async () => {
    picked = [];
    await TestBed.configureTestingModule({
      imports: [PlanRowPickerComponent],
    }).compileComponents();
    fixture = TestBed.createComponent(PlanRowPickerComponent);
    fixture.componentRef.setInput('buttonLabel', 'Thêm phòng');
    fixture.componentRef.setInput('searchPlaceholder', 'Tìm phòng...');
    fixture.componentRef.setInput('allCategoriesLabel', 'Tất cả danh mục');
    fixture.componentRef.setInput('emptyLabel', 'Không có kết quả');
    fixture.componentRef.setInput('options', options);
    fixture.componentInstance.pick.subscribe((id) => picked.push(id));
    fixture.detectChanges();
  });

  it('opens popover, filters by search/category, and emits checked items on apply', () => {
    const trigger = fixture.nativeElement.querySelector('.picker-trigger') as HTMLButtonElement;
    trigger.click();
    fixture.detectChanges();

    const checkboxes = fixture.nativeElement.querySelectorAll(
      '.picker-item input[type="checkbox"]',
    ) as NodeListOf<HTMLInputElement>;
    expect(checkboxes.length).toBe(3);

    checkboxes[0].click();
    checkboxes[2].click();
    fixture.detectChanges();

    const apply = fixture.nativeElement.querySelector('.picker-btn-apply') as HTMLButtonElement;
    expect(apply.disabled).toBeFalse();
    apply.click();
    fixture.detectChanges();

    expect(picked).toEqual(['d1', 'd3']);
    expect(fixture.nativeElement.querySelector('.picker-menu')).toBeNull();
  });

  it('adds all filtered options in one click via applyAll', () => {
    (fixture.nativeElement.querySelector('.picker-trigger') as HTMLButtonElement).click();
    fixture.detectChanges();

    const select = fixture.nativeElement.querySelector('.picker-select') as HTMLSelectElement;
    select.value = 'Phòng giao dịch';
    select.dispatchEvent(new Event('change'));
    fixture.detectChanges();

    const allBtn = fixture.nativeElement.querySelector('.picker-btn-all') as HTMLButtonElement;
    allBtn.click();
    fixture.detectChanges();

    expect(picked).toEqual(['d1', 'd2']);
  });
});
