import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, fakeAsync, TestBed, tick } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { DepartmentMember } from '../../core/department.models';
import { I18nService } from '../../core/i18n/i18n.service';
import { WorkTypeDetail } from '../../core/work-type.models';
import { WorkListItem } from '../../core/work.models';
import { WorkService } from '../../core/work.service';
import { work } from '../my-work/my-work.testing';
import { CreateWorkDialogComponent, WorkCreated } from './create-work-dialog.component';
import { cleanPhone, groupCustomers, matches } from './customer-choice.utils';
import { detail } from './work-panel.testing';

const type = (id: string, name: string, position = 'p1'): WorkTypeDetail => ({
  id,
  code: id,
  name,
  description: null,
  productCode: null,
  status: 'ACTIVE',
  createdAt: '',
  kpis: [],
  positions: [{ id: position, code: position, title: position }],
});
const TYPES = [type('t1', 'Mở thẻ'), type('t2', 'Mở sổ tiết kiệm'), type('t3', 'Thu nợ', 'p2')];
const member = (id: string, fullName: string, jobPositionId = 'p1'): DepartmentMember =>
  ({
    id,
    fullName,
    employeeCode: id.toUpperCase(),
    jobPositionId,
    jobPositionTitle: 'Chuyên viên',
    status: 'ACTIVE',
  }) as DepartmentMember;
const HOA = { customerName: 'Nguyễn Thị Hoa', customerCif: '0011', customerPhone: '0912345678' };

describe('CreateWorkDialogComponent', () => {
  let fixture: ComponentFixture<CreateWorkDialogComponent>;
  let api: jasmine.SpyObj<WorkService>;
  let created: jasmine.Spy<(result: WorkCreated) => void>;
  const root = (): HTMLElement => fixture.nativeElement as HTMLElement;
  const text = (): string => root().textContent!.replace(/\s+/g, ' ');

  function works(...items: WorkListItem[]): void {
    api.list.and.returnValue(of({ items, totalCount: items.length, page: 1, pageSize: 100 }));
  }
  function settle(): void {
    tick(300);
    fixture.detectChanges();
    tick();
    fixture.detectChanges();
  }
  function show(
    inputs: Record<string, unknown> = { self: { id: 'e1', jobPositionId: 'p1' } },
  ): void {
    fixture = TestBed.createComponent(CreateWorkDialogComponent);
    for (const [name, value] of Object.entries({
      workTypes: TYPES,
      today: '2027-01-18',
      ...inputs,
    })) {
      fixture.componentRef.setInput(name, value);
    }
    created = jasmine.createSpy();
    fixture.componentInstance.created.subscribe(created);
    fixture.detectChanges();
    settle();
  }
  function click(label: string): void {
    const found = Array.from(root().querySelectorAll<HTMLElement>('button, label')).find(
      (element) => element.textContent!.replace(/\s+/g, ' ').includes(label),
    );
    expect(found).withContext(label).toBeDefined();
    found?.click();
    settle();
  }
  function write(selector: string, value: string): void {
    const box = root().querySelector<HTMLInputElement>(selector)!;
    box.value = value;
    box.dispatchEvent(new Event('input'));
    settle();
  }
  function submit(): void {
    root().querySelector('form')!.dispatchEvent(new Event('submit'));
    settle();
  }

  beforeEach(() => {
    api = jasmine.createSpyObj<WorkService>('WorkService', ['list', 'create']);
    works();
    api.create.and.returnValue(of(detail()));
    TestBed.configureTestingModule({ providers: [{ provide: WorkService, useValue: api }] });
    TestBed.inject(I18nService).setLanguage('vi');
  });

  it('groups works by customer and matches without accents or by digits', () => {
    const [hoa] = groupCustomers([
      work({ ...HOA, status: 'DONE' }),
      work({ ...HOA }),
      work({ customerName: null, customerCif: null, customerPhone: null }),
    ]);
    expect(hoa.openCount).toBe(1);
    expect(matches(hoa, 'thi hoa')).toBeTrue();
    expect(matches(hoa, '345 678')).toBeTrue();
    expect(matches(hoa, 'WRK')).toBeFalse();
    expect(cleanPhone('+84 912 345 678')).toBe('0912345678');
  });

  it('asks for what is missing', fakeAsync(() => {
    show();
    submit();
    expect(text()).toContain('Chọn khách, hoặc chọn “Không gắn khách”.');
    expect(text()).toContain('Chọn loại công việc.');
    expect(text()).toContain('Chọn hạn, hoặc bấm một mốc bên dưới.');
    write('#due-date', '12-1');
    expect(text()).toContain('Nhập ngày dạng DD/MM/YYYY');
    write('#due-date', '17/01/2027');
    expect(text()).toContain('Hạn đã qua. Chọn từ 18/01/2027 trở đi.');
    write('#work-title', 'abc');
    expect(text()).toContain('Tiêu đề cần ít nhất 5 ký tự');
    expect(api.create).not.toHaveBeenCalled();
  }));

  it('finds a customer and creates the work with an automatic title', fakeAsync(() => {
    works(work({ ...HOA, workTypeId: 't2' }));
    show();
    write('#customer-search', 'hoa');
    expect(text()).toContain('1 khách khớp');
    click('Nguyễn Thị Hoa');
    expect(text()).toContain('CIF 0011 · SĐT •••678');
    expect(text()).not.toContain('Thu nợ');
    click('Mở sổ tiết kiệm');
    expect(text()).toContain('Đã có công việc cùng loại');
    click('1 tuần');
    submit();
    expect(api.create).toHaveBeenCalledWith({
      title: 'Mở sổ tiết kiệm - Nguyễn Thị Hoa',
      workTypeId: 't2',
      assigneeEmployeeId: 'e1',
      priority: 'Medium',
      plannedEndDate: '2027-01-25',
      customerName: 'Nguyễn Thị Hoa',
      customerCif: '0011',
      customerPhone: '0912345678',
    });
    expect(created).toHaveBeenCalledWith({
      message: 'Đã tạo công việc: WRK-1 · Mở sổ tiết kiệm · Nguyễn Thị Hoa, hạn 25/01/2027.',
      again: false,
    });
  }));

  it('leads to the work the customer already has in a campaign', fakeAsync(() => {
    works(
      work({ id: 'w9', ...HOA, workTypeId: 't1', businessCampaignId: 'c', campaignCode: 'CD' }),
    );
    show();
    write('#customer-search', '0011');
    click('Nguyễn Thị Hoa');
    click('Mở thẻ');
    expect(text()).toContain('đang có công việc này trong chiến dịch CD');
    expect(root().querySelector('#due-date')).toBeNull();
    const open = jasmine.createSpy();
    fixture.componentInstance.openWork.subscribe(open);
    click('Mở công việc đang có');
    expect(open).toHaveBeenCalledWith('w9');
  }));

  it('adds a new customer, unless the phone is already known', fakeAsync(() => {
    show();
    write('#customer-search', 'Lê Mới');
    expect(text()).toContain('Không thấy trong khách của bạn.');
    click('Thêm khách tiềm năng');
    click('Mở thẻ');
    click('Hôm nay');
    submit();
    expect(text()).toContain('Nhập số điện thoại hoặc CIF.');
    write('#new-phone', '0912');
    expect(text()).toContain('Số điện thoại chưa đúng');
    works(work({ ...HOA }));
    write('#new-phone', '0912 345 678');
    expect(text()).toContain('Đã có khách này: Nguyễn Thị Hoa');
    submit();
    expect(api.create).not.toHaveBeenCalled();
    write('#new-phone', '0987 654 321');
    submit();
    expect(api.create.calls.mostRecent().args[0]).toEqual(
      jasmine.objectContaining({ customerName: 'Lê Mới', customerPhone: '0987654321' }),
    );
  }));

  it('reads a typed number as the phone or the CIF of the new customer', fakeAsync(() => {
    show();
    write('#customer-search', '0987654321');
    click('Thêm khách tiềm năng');
    expect(root().querySelector<HTMLInputElement>('#new-phone')!.value).toBe('0987654321');
    click('Tìm khách có sẵn');
    write('#customer-search', '12345');
    click('Thêm khách tiềm năng');
    expect(root().querySelector<HTMLInputElement>('#new-cif')!.value).toBe('12345');
  }));

  it('keeps the type and the due date for the next work', fakeAsync(() => {
    show();
    click('Không gắn khách');
    click('Mở thẻ');
    click('3 ngày');
    click('Lưu và tạo tiếp');
    expect(created).toHaveBeenCalledWith(jasmine.objectContaining({ again: true }));
    expect(api.create.calls.mostRecent().args[0].customerName).toBeUndefined();
    expect(text()).toContain('Đã tạo công việc: WRK-1 · Mở thẻ, hạn 21/01/2027.');
    expect(root().querySelector('#customer-search')).not.toBeNull();
    expect(root().querySelector<HTMLInputElement>('#due-date')!.value).toBe('21/01/2027');
  }));

  it('lets a manager pick the least busy employee and only types of their position', fakeAsync(() => {
    works(work({ ...HOA, assigneeEmployeeId: 'e2', assigneeEmployeeName: 'Bình' }));
    show({
      members: [member('e1', 'An'), member('e2', 'Bình', 'p2')],
      loads: [{ employeeId: 'e1', open: 5, overdue: 2 }],
    });
    expect(root().querySelector('.pick button')!.textContent).toContain('Bình');
    expect(text()).toContain('5 công việc mở 2 quá hạn');
    submit();
    expect(text()).toContain('Chọn người làm.');
    write('#customer-search', 'hoa');
    click('Nguyễn Thị Hoa');
    expect(text()).toContain('Giao cho Bình');
    expect(text()).not.toContain('Mở sổ tiết kiệm');
    click('Đổi người');
    write('#member-search', 'zzz');
    expect(text()).toContain('Không có ai khớp.');
  }));

  it('explains a failure and keeps the form', fakeAsync(() => {
    show();
    click('Không gắn khách');
    click('Mở thẻ');
    click('Hôm nay');
    for (const [status, message] of [
      [403, 'Bạn không có quyền'],
      [400, 'Thông tin chưa hợp lệ'],
      [500, 'Chưa lưu được'],
    ] as const) {
      api.create.and.returnValue(throwError(() => new HttpErrorResponse({ status })));
      submit();
      expect(text()).toContain(message);
    }
    api.list.and.returnValue(throwError(() => new Error()));
    click('Chọn khách');
    write('#customer-search', 'hoa');
    expect(text()).toContain('Chưa tìm được khách.');
    const closed = jasmine.createSpy();
    fixture.componentInstance.closed.subscribe(closed);
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    expect(closed).toHaveBeenCalled();
  }));
});
