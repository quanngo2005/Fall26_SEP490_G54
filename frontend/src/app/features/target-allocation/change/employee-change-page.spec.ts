import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { By } from '@angular/platform-browser';
import { ActivatedRoute, convertToParamMap, Router } from '@angular/router';
import { of, throwError } from 'rxjs';
import { EmployeeDetail } from '../../../core/employee.models';
import { EmployeeService } from '../../../core/employee.service';
import { I18nService } from '../../../core/i18n/i18n.service';
import { TargetAdjustment } from '../../../core/target-change.models';
import { TargetChangeService } from '../../../core/target-change.service';
import {
  adjustment,
  changeRequest,
  customers,
  documents,
  shownText,
} from '../../../core/target-change.testing';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import { AdjustSheetComponent } from '../../target-setup/adjust/adjust-sheet.component';
import { ReasonBarComponent } from '../../target-setup/adjust/reason-bar.component';
import { ChangePeriodsComponent } from './change-periods.component';
import { EmployeeChangePageComponent } from './employee-change-page.component';
import { SecondaryTabsComponent } from './secondary-tabs.component';

@Component({ selector: 'app-header', template: '' })
class HeaderStub {}
@Component({ selector: 'app-sidebar', template: '' })
class SidebarStub {}

describe('EmployeeChangePageComponent', () => {
  let api: jasmine.SpyObj<TargetChangeService>;
  let navigate: jasmine.Spy;
  let fixture: ComponentFixture<EmployeeChangePageComponent>;
  let page: HTMLElement;

  const find = (selector: string, text: string): HTMLButtonElement =>
    [...page.querySelectorAll<HTMLButtonElement>(selector)].find((b) =>
      b.textContent?.includes(text),
    )!;
  const click = (text: string): void => {
    find('button', text).click();
    fixture.detectChanges();
  };
  const box = (label: string): HTMLInputElement =>
    page.querySelector<HTMLInputElement>(`input[aria-label^="${label}"]`)!;
  const type = (label: string, value: string): void => {
    const input = box(label);
    input.value = value;
    input.dispatchEvent(new Event('change'));
    fixture.detectChanges();
  };
  const note = (value: string): void => {
    const input = page.querySelector<HTMLInputElement>('app-reason-bar input')!;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
  };
  const row = (name: string): string =>
    shownText([...page.querySelectorAll('tbody tr')].find((r) => r.textContent?.includes(name)));
  const primary = (): HTMLButtonElement => page.querySelector('.heading-row .button-primary')!;

  function create(data: TargetAdjustment, kind?: 'SECONDARY', month?: string): void {
    api.adjustment.and.returnValue(of(data));
    TestBed.configureTestingModule({
      providers: [
        { provide: TargetChangeService, useValue: api },
        {
          provide: EmployeeService,
          useValue: {
            me: () => of({ departmentId: 'd1', departmentName: 'PGD Hàng Đậu' } as EmployeeDetail),
          },
        },
        {
          provide: ActivatedRoute,
          useValue: {
            snapshot: {
              paramMap: convertToParamMap({ year: '2026' }),
              queryParamMap: convertToParamMap(month ? { month } : {}),
              data: kind ? { kind } : {},
            },
          },
        },
      ],
    }).overrideComponent(EmployeeChangePageComponent, {
      remove: { imports: [HeaderComponent, SidebarComponent] },
      add: { imports: [HeaderStub, SidebarStub] },
    });
    TestBed.inject(I18nService).setLanguage('vi');
    navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);
    fixture = TestBed.createComponent(EmployeeChangePageComponent);
    fixture.detectChanges();
    page = fixture.nativeElement as HTMLElement;
  }

  beforeEach(() => {
    jasmine.clock().install();
    jasmine.clock().mockDate(new Date(2026, 10, 20, 10));
    api = jasmine.createSpyObj<TargetChangeService>('TargetChangeService', [
      'adjustment',
      'save',
      'sent',
    ]);
    api.sent.and.returnValue(of([changeRequest()]));
  });

  afterEach(() => jasmine.clock().uninstall());

  it('opens the running month and says who decides each period', () => {
    create(adjustment());
    const cards = [...page.querySelectorAll('app-change-periods button')].map(shownText);
    expect(cards).toEqual([
      'Tháng 10 Đã kết thúc Không sửa được',
      'Tháng 11 Đang chạy, ngày 20/30 BM duyệt',
      'Tháng 12 Sắp tới Có hiệu lực ngay',
      'KPI tỷ lệ Từ quý 4 Thấp hơn phòng: BM duyệt',
    ]);
    expect(page.querySelector('app-change-periods .on')?.textContent).toContain('Tháng 11');
    // KPIs that add up only, with everyone who has the KPI and who joined in time
    expect(page.querySelectorAll('tr.kpi').length).toBe(1);
    expect(row('An')).toContain('62,5%');
    expect(row('Yến')).toContain('mới vào');
    expect(primary().textContent).toContain('Gửi BM duyệt');
    expect(primary().disabled).toBeTrue();
    for (const part of [ChangePeriodsComponent, ReasonBarComponent, AdjustSheetComponent]) {
      expect(fixture.debugElement.query(By.directive(part))).not.toBeNull();
    }
    expect(fixture.debugElement.query(By.directive(SecondaryTabsComponent))).toBeNull();
  });

  it('sends a change of the running month once it adds up and has a reason', () => {
    create(adjustment());
    type('An, Khách hàng mới', '6');
    expect(row('KPI_NEW_CUST')).toContain('thiếu 2');
    expect(row('An')).toContain('83,3%');
    note('An nhận thêm việc');
    expect(primary().disabled).toBeTrue();

    type('Bình, Khách hàng mới', '10');
    expect(page.querySelector('app-adjust-sheet header')?.textContent).toContain(
      '1 KPI đổi, chỉ tiêu phòng giữ nguyên',
    );
    api.save.and.returnValue(of({ applied: [], requested: ['KPI_NEW_CUST'] }));
    click('Sửa sai sót');
    primary().click();
    expect(api.save).toHaveBeenCalledWith({
      departmentId: 'd1',
      year: 2026,
      kind: 'MONTH',
      period: 'M11',
      reasonType: 'CORRECTION',
      reason: 'An nhận thêm việc',
      cells: [
        { kpiId: 'k1', employeeId: 'a', from: 8, to: 6 },
        { kpiId: 'k1', employeeId: 'b', from: 8, to: 10 },
      ],
    });
    expect(navigate).toHaveBeenCalledWith(['/target-allocation', 2026, 'requests'], {
      state: { notice: 'Đã gửi 1 yêu cầu chờ giám đốc chi nhánh duyệt.' },
    });
  });

  it('saves a month ahead at once, after asking, and keeps what is typed per month', () => {
    create(adjustment(), undefined, '12');
    const ask = spyOn(window, 'confirm').and.returnValues(false, true);
    api.save.and.returnValue(of({ applied: ['KPI_NEW_CUST'], requested: [] }));
    type('An, Khách hàng mới', '7');
    type('Yến, Khách hàng mới', '1');
    note('Đổi khách');
    click('Tháng 11');
    expect(box('An, Khách hàng mới').value).toBe('8');
    click('Tháng 12');
    expect(box('An, Khách hàng mới').value).toBe('7');

    expect(primary().textContent).toContain('Lưu điều chỉnh');
    primary().click();
    expect(ask).toHaveBeenCalled();
    expect(api.save).not.toHaveBeenCalled();
    primary().click();
    fixture.detectChanges();
    expect(api.save.calls.mostRecent().args[0].period).toBe('M12');
    expect(page.querySelector('.message')?.textContent).toContain('Đã điều chỉnh 1 KPI.');
    expect(box('An, Khách hàng mới').value).toBe('8');
  });

  it('refuses what is not a number, and more for someone who leaves', () => {
    create(adjustment());
    type('An, Khách hàng mới', 'abc');
    expect(page.querySelector('.message')?.textContent).toContain('Số không hợp lệ.');
    expect(box('An, Khách hàng mới').value).toBe('8');
    type('Chi, Khách hàng mới', '9');
    expect(page.querySelector('.message')?.textContent).toContain('Chi đã nghỉ');
    expect(box('Chi, Khách hàng mới').value).toBe('8');
    type('Chi, Khách hàng mới', '7');
    expect(row('Chi')).toContain('96 → 95');

    click('Trả về số hiện tại');
    expect(box('Chi, Khách hàng mới').value).toBe('8');
    page.querySelector<HTMLButtonElement>('button[aria-label="Hoàn tác"]')!.click();
    fixture.detectChanges();
    expect(box('Chi, Khách hàng mới').value).toBe('7');
  });

  it('locks a KPI whose request is waiting', () => {
    create(adjustment({ kpis: [customers({ waiting: ['M11'] })] }));
    expect(row('KPI_NEW_CUST')).toContain('Chờ BM duyệt');
    expect(box('An, Khách hàng mới')).toBeNull();
    click('Tháng 12');
    expect(box('An, Khách hàng mới')).not.toBeNull();
  });

  it('sets a ratio at once unless it gets easier than the department', () => {
    create(adjustment());
    click('KPI tỷ lệ');
    expect(page.querySelectorAll('tr.kpi').length).toBe(1);
    type('An, Hồ sơ', '99');
    expect(row('An')).toContain('Cao hơn 1 điểm');
    expect(primary().textContent).toContain('Lưu điều chỉnh');
    type('An, Hồ sơ', '95');
    expect(row('An')).toContain('Thấp hơn 3 điểm');
    expect(row('An')).toContain('98,9%');
    expect(primary().textContent).toContain('Gửi BM duyệt');
    expect(find('app-reason-bar button', 'Nhận bàn giao').getAttribute('aria-checked')).toBe(
      'true',
    );
  });

  it('titles the KPI groups once there are several, and finds the KPIs of a group or a person', () => {
    const bands = () => [...page.querySelectorAll('tr.band')].map(shownText);
    create(adjustment());
    expect(bands()).toEqual([]);
    expect(page.querySelector('[aria-label="Nhóm"]')).toBeNull();

    fixture.destroy();
    TestBed.resetTestingModule();
    const other = documents({ kpiId: 'k3', code: 'KPI_CSAT', groupName: 'Chất lượng dịch vụ' });
    create(adjustment({ kpis: [documents(), { ...other, people: other.people.slice(1) }] }));
    click('KPI tỷ lệ');
    expect(bands()).toEqual(['Tuân thủ', 'Chất lượng dịch vụ']);
    const choose = (list: string, option: string) => {
      page.querySelector<HTMLButtonElement>(`button[aria-label="${list}"]`)!.click();
      fixture.detectChanges();
      find('li[role=option]', option).click();
      fixture.detectChanges();
    };
    choose('Nhóm', 'Chất lượng dịch vụ');
    expect(row('KPI_DOC')).toBe('');
    choose('Nhóm', 'Tất cả');
    choose('Nhân viên', 'An');
    expect(row('KPI_CSAT')).toBe('');
    expect(row('KPI_DOC')).not.toBe('');
  });

  it('gives someone new a level of an average or ratio KPI, an easier one through the branch manager', () => {
    const people = documents().people;
    const nobody = [null, null, null, null];
    create(
      adjustment({
        kpis: [
          documents({
            people: [...people, { ...people[0], employeeId: 'n', year: null, quarters: nobody }],
          }),
        ],
      }),
    );
    click('KPI tỷ lệ');
    // nothing is said about a level that is not there yet
    expect(box('Yến, Hồ sơ').value).toBe('');
    expect(row('Yến')).toContain('mới vào');
    expect(row('Yến')).not.toContain('Thấp hơn');
    type('Yến, Hồ sơ', '95');
    expect(row('Yến')).toContain('Thấp hơn 3 điểm');
    expect(primary().textContent).toContain('Gửi BM duyệt');
    type('Yến, Hồ sơ', '98');
    expect(row('Yến')).toContain('Bằng phòng');
    expect(primary().textContent).toContain('Lưu điều chỉnh');
    type('Yến, Hồ sơ', '');
    expect(box('Yến, Hồ sơ').value).toBe('');
    expect(primary().disabled).toBeTrue();
  });

  it('is easier the other way round where less is better', () => {
    create(adjustment({ kpis: [documents({ direction: 'LOWER_BETTER' })] }));
    click('KPI tỷ lệ');
    type('An, Hồ sơ', '95');
    expect(primary().textContent).toContain('Lưu điều chỉnh');
    type('An, Hồ sơ', '99');
    expect(primary().textContent).toContain('Gửi BM duyệt');
  });

  it('adds secondary targets out of what the forecast has left', () => {
    create(adjustment(), 'SECONDARY');
    expect(page.querySelector('h1')?.textContent).toContain('Giao thêm chỉ tiêu phụ');
    expect(find('app-secondary-tabs button', 'Yêu cầu đã gửi').textContent).toContain('1');
    // who leaves gets nothing on top
    expect(box('Chi, Khách hàng mới')).toBeNull();
    click('Gợi ý chia');
    // Bình is on the way to 30 and has 24 + 2 to reach; An is short of the primary target
    expect(box('Bình, Khách hàng mới').value).toBe('4');
    expect(box('An, Khách hàng mới').value).toBe('0');
    expect(row('Bình')).toContain('26 → 30');

    type('Bình, Khách hàng mới', '5');
    click('Chia đều');
    expect([box('An, Khách hàng mới').value, box('Yến, Khách hàng mới').value]).toEqual(['2', '1']);
    note('Ký trả lương với 2 doanh nghiệp');
    api.save.and.returnValue(of({ applied: [], requested: ['KPI_NEW_CUST'] }));
    primary().click();
    const sent = api.save.calls.mostRecent().args[0];
    expect([sent.kind, sent.period, sent.reasonType]).toEqual(['SECONDARY', 'Q4', 'NEW_CUSTOMERS']);
    expect(sent.cells).toContain({ kpiId: 'k1', employeeId: 'b', from: 2, to: 4 });
  });

  it('finds, filters, and shows why saving failed', () => {
    create(adjustment());
    const search = page.querySelector<HTMLInputElement>('input[type=search]')!;
    search.value = 'không có';
    search.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(page.textContent).toContain('Không có KPI nào khớp bộ lọc.');
    search.value = 'bình';
    search.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(page.querySelectorAll('tr.kpi').length).toBe(1);

    type('An, Khách hàng mới', '6');
    type('Bình, Khách hàng mới', '10');
    note('Đổi khách');
    api.save.and.returnValue(
      throwError(
        () => new HttpErrorResponse({ status: 409, error: { message: 'Tháng đã khoá.' } }),
      ),
    );
    primary().click();
    fixture.detectChanges();
    expect(page.querySelector('.message')?.textContent).toContain('Tháng đã khoá.');
    expect(box('An, Khách hàng mới').value).toBe('6');
  });

  it('picks the quarter when more than one is open', () => {
    const data = adjustment();
    create({
      ...data,
      months: data.months.map((m) => ({ ...m, open: true })),
      quarters: data.quarters.map((q) => ({ ...q, open: true })),
    });
    expect(page.querySelector('app-change-periods')?.textContent).toContain('Tháng 1');
    page.querySelector<HTMLButtonElement>('.toolbar > app-ui-select button')!.click();
    fixture.detectChanges();
    find('li[role=option]', 'Quý 3').click();
    fixture.detectChanges();
    expect(page.querySelector('app-change-periods .on')?.textContent).toContain('Tháng 7');
  });

  it('moves a balance between employees like a total, and says that it stays moved', () => {
    const loans = customers({
      kpiId: 'k3',
      code: 'KPI_LOAN_OUTSTANDING',
      aggregationType: 'BALANCE',
    });
    create(adjustment({ kpis: [loans, documents()] }), undefined, '12');
    expect(row('KPI_LOAN_OUTSTANDING')).toContain('áp dụng đến cuối năm');
    type('An', '6');
    type('Bình', '10');
    // the year takes the same difference: it is its last month
    expect(row('An')).toContain('96 → 94');
    expect(row('Bình')).toContain('96 → 98');
    // and it is not one of the ratios
    click('KPI tỷ lệ');
    expect(page.textContent).toContain('KPI_DOC');
    expect(page.textContent).not.toContain('KPI_LOAN_OUTSTANDING');
  });

  it('says so when the year cannot be loaded or has nothing left', () => {
    create(adjustment({ quarters: [], months: [] }));
    expect(page.textContent).toContain('Năm 2026 không còn kỳ nào để điều chỉnh.');
    api.adjustment.and.returnValue(
      throwError(
        () => new HttpErrorResponse({ status: 409, error: { message: 'Năm chưa gửi nhân viên.' } }),
      ),
    );
    fixture = TestBed.createComponent(EmployeeChangePageComponent);
    fixture.detectChanges();
    page = fixture.nativeElement as HTMLElement;
    expect(page.querySelector('[role=alert]')?.textContent).toContain('Năm chưa gửi nhân viên.');
    api.adjustment.and.returnValue(of(adjustment()));
    click('Thử lại');
    expect(page.querySelectorAll('tr.kpi').length).toBe(1);
  });
});
