import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { CampaignDetail } from '../../core/campaign.models';
import { CampaignService } from '../../core/campaign.service';
import { EmployeeService } from '../../core/employee.service';
import { I18nService } from '../../core/i18n/i18n.service';
import { WorkTypeService } from '../../core/work-type.service';
import { CampaignCreateModalComponent } from './campaign-create-modal.component';

const person = (id: string, fullName: string) => ({
  id,
  employeeCode: `NV-${id}`,
  fullName,
  departmentName: 'KHCN',
});

const kpi = (kpiName: string, unit: string, aggregationType = 'SUM') => ({
  kpiName,
  unit,
  aggregationType,
  isRequired: true,
  effectiveFrom: '2026-01-01',
  effectiveTo: null,
});

const employee = {
  id: 'e1',
  employeeCode: 'NV-1',
  fullName: 'Phạm Thu Hà',
  departmentName: 'KHCN',
};

const pageOf = (items: unknown[], totalCount = items.length, page = 1) => ({
  items,
  totalCount,
  page,
  pageSize: 100,
});

const plan = {
  id: 'c 1',
  code: 'CMP-1',
  name: 'Tiền gửi quý 1',
  description: null,
  startDate: '2027-01-05',
  endDate: '2027-03-31',
  businessObjective: { id: 'o1', code: 'OBJ-1', name: 'Tăng trưởng', description: null },
  workTypes: [{ workTypeId: 'w3' }],
  participants: [{ employeeId: 'e7', fullName: 'Trần Văn Nam' }],
  targetUnit: 'VND',
  targetValue: 4_512_345_678,
} as unknown as CampaignDetail;

describe('CampaignCreateModalComponent', () => {
  const campaigns = {
    objectives: jasmine.createSpy('objectives'),
    create: jasmine.createSpy('create'),
    update: jasmine.createSpy('update'),
  };
  const employees = {
    list: jasmine.createSpy('list'),
    departments: jasmine.createSpy('departments'),
  };
  const workTypes = { list: jasmine.createSpy('list') };

  const open = async (plan: CampaignDetail | null = null) => {
    const fixture = TestBed.createComponent(CampaignCreateModalComponent);
    fixture.componentRef.setInput('campaign', plan);
    fixture.detectChanges();
    await fixture.whenStable();
    await new Promise((resolve) => setTimeout(resolve, 260));
    fixture.detectChanges();
    return fixture;
  };

  const type = async (
    fixture: Awaited<ReturnType<typeof open>>,
    selector: string,
    value: string,
  ) => {
    const input = (fixture.nativeElement as HTMLElement).querySelector<
      HTMLInputElement | HTMLSelectElement
    >(selector)!;
    input.value = value;
    input.dispatchEvent(new Event(input instanceof HTMLSelectElement ? 'change' : 'input'));
    fixture.detectChanges();
    await fixture.whenStable();
  };

  const fillValidForm = async (fixture: Awaited<ReturnType<typeof open>>) => {
    const root: HTMLElement = fixture.nativeElement;
    await type(fixture, '#campaign-name', 'Kế hoạch mới');
    await type(fixture, '#campaign-objective', 'o1');
    await type(fixture, '#campaign-start', '2026-11-01');
    await type(fixture, '#campaign-end', '2026-12-31');
    root.querySelector<HTMLInputElement>('.check-row input')!.click();
    fixture.detectChanges();
    departments(root)[0].click();
    fixture.detectChanges();
  };

  const departments = (root: HTMLElement) =>
    Array.from(root.querySelectorAll<HTMLButtonElement>('.departments button'));

  const chips = (root: HTMLElement) =>
    Array.from(root.querySelectorAll('.chip-text')).map((chip) => chip.textContent);

  const submit = (fixture: Awaited<ReturnType<typeof open>>) => {
    (fixture.nativeElement as HTMLElement)
      .querySelector<HTMLFormElement>('form')!
      .dispatchEvent(new Event('submit'));
    fixture.detectChanges();
  };

  beforeEach(async () => {
    [
      campaigns.objectives,
      campaigns.create,
      campaigns.update,
      employees.list,
      employees.departments,
      workTypes.list,
    ].forEach((spy) => spy.calls.reset());
    campaigns.objectives.and.returnValue(
      of([{ id: 'o1', code: 'OBJ-1', name: 'Tăng trưởng', description: null }]),
    );
    workTypes.list.and.returnValue(
      of({
        items: [
          {
            id: 'w1',
            code: 'WT-S01',
            name: 'Mở tài khoản',
            status: 'ACTIVE',
            kpis: [kpi('Tài khoản mới', 'TK')],
          },
          {
            id: 'w3',
            code: 'WT-S03',
            name: 'Tiền gửi',
            status: 'ACTIVE',
            kpis: [kpi('Tiền gửi mới', 'VND')],
          },
          {
            id: 'w4',
            code: 'WT-S04',
            name: 'Chăm sóc',
            status: 'ACTIVE',
            kpis: [kpi('Tỷ lệ', '%', 'AVG')],
          },
          { id: 'w2', code: 'WT-OLD', name: 'Đã ngừng', status: 'INACTIVE', kpis: [] },
        ],
        totalCount: 2,
        page: 1,
        pageSize: 100,
      }),
    );
    employees.list.and.returnValue(of(pageOf([employee])));
    employees.departments.and.returnValue(
      of([
        { id: 'd1', code: 'KHCN', name: 'Phòng Khách hàng cá nhân', levelType: 1 },
        { id: 'd2', code: 'CB', name: 'PGD Cửa Bắc', levelType: 1 },
        { id: 'b1', code: 'CN-HN', name: 'Chi nhánh Hà Nội', levelType: 0 },
        { id: 't1', code: 'TO-1', name: 'Tổ 1', levelType: 2 },
      ]),
    );
    await TestBed.configureTestingModule({
      imports: [CampaignCreateModalComponent],
      providers: [
        { provide: CampaignService, useValue: campaigns },
        { provide: EmployeeService, useValue: employees },
        { provide: WorkTypeService, useValue: workTypes },
      ],
    }).compileComponents();
    TestBed.inject(I18nService).setLanguage('vi');
  });

  it('lists objectives and only active work types', async () => {
    const fixture = await open();
    const root: HTMLElement = fixture.nativeElement;

    expect(root.querySelectorAll('#campaign-objective option').length).toBe(2);
    expect(root.querySelector('#campaign-objective')?.textContent).not.toContain('OBJ-1');
    expect(root.querySelectorAll('input[type="radio"]').length).toBe(3);
    expect(root.textContent).toContain('Tính theo tài khoản');
    expect(root.textContent).toContain('Chưa có KPI cộng dồn');
    expect(root.textContent).not.toContain('Đã ngừng');
  });

  it('does not call the API for an incomplete form and says why', async () => {
    const fixture = await open();

    submit(fixture);

    expect(campaigns.create).not.toHaveBeenCalled();
    const errors = [...fixture.nativeElement.querySelectorAll('.field-error')];
    expect(errors.map((error) => error.textContent)).toEqual([
      'Chọn mục tiêu kinh doanh.',
      'Nhập tên chiến dịch.',
      'Chọn ngày.',
      'Chọn ngày.',
      'Chọn một sản phẩm.',
      'Thêm ít nhất một người tham gia.',
    ]);
  });

  it('finds a product with or without accents and keeps the chosen one', async () => {
    const fixture = await open();
    const root: HTMLElement = fixture.nativeElement;
    const products = () =>
      Array.from(root.querySelectorAll('.products .wt-name')).map((name) => name.textContent);

    await type(fixture, '#campaign-product-search', 'mo tai');
    expect(products()).toEqual(['Mở tài khoản']);
    root.querySelector<HTMLInputElement>('.products input')!.click();
    fixture.detectChanges();

    await type(fixture, '#campaign-product-search', 'Tiền gửi');
    expect(products()).toEqual(['Mở tài khoản', 'Tiền gửi']);
    expect(root.querySelector<HTMLInputElement>('.products input')!.checked).toBeTrue();

    await type(fixture, '#campaign-product-search', 'zzz');
    expect(products()).toEqual(['Mở tài khoản']);
    expect(root.textContent).toContain('Không tìm thấy sản phẩm.');
  });

  it('rejects an end date before the start date', async () => {
    const fixture = await open();
    await fillValidForm(fixture);
    await type(fixture, '#campaign-end', '2026-10-01');

    submit(fixture);

    expect(campaigns.create).not.toHaveBeenCalled();
    expect(fixture.nativeElement.textContent).toContain('Đến ngày phải sau Từ ngày.');
  });

  it('creates the plan with the chosen work types and participants and emits it', async () => {
    campaigns.create.and.returnValue(of({ id: 'c9' } as CampaignDetail));
    const fixture = await open();
    const created = jasmine.createSpy('created');
    fixture.componentInstance.created.subscribe(created);
    await fillValidForm(fixture);
    await type(fixture, '#campaign-target', '60');

    submit(fixture);

    expect(campaigns.create).toHaveBeenCalledWith({
      businessObjectiveId: 'o1',
      name: 'Kế hoạch mới',
      description: null,
      startDate: '2026-11-01',
      endDate: '2026-12-31',
      workTypeIds: ['w1'],
      participantEmployeeIds: ['e1'],
      targetValue: 60,
    });
    expect(created).toHaveBeenCalledWith(jasmine.objectContaining({ id: 'c9' }));
  });

  it('takes a money target in tỷ, shows it in VND and sends VND', async () => {
    campaigns.create.and.returnValue(of({ id: 'c9' } as CampaignDetail));
    const fixture = await open();
    const root: HTMLElement = fixture.nativeElement;
    await fillValidForm(fixture);
    root.querySelectorAll<HTMLInputElement>('input[type="radio"]')[1].click();
    fixture.detectChanges();
    await type(fixture, '#campaign-target', '4,5');
    fixture.detectChanges();

    expect(root.querySelector('.money')?.textContent).toContain('4.500.000.000 VND');
    expect(root.querySelector('.unit-input')?.textContent).toContain('tỷ đồng');
    submit(fixture);
    expect(campaigns.create).toHaveBeenCalledWith(
      jasmine.objectContaining({ workTypeIds: ['w3'], targetValue: 4_500_000_000 }),
    );
  });

  it('refuses a target of 0 or text and allows none', async () => {
    campaigns.create.and.returnValue(of({ id: 'c9' } as CampaignDetail));
    const fixture = await open();
    await fillValidForm(fixture);

    for (const bad of ['0', 'abc', '-5']) {
      await type(fixture, '#campaign-target', bad);
      submit(fixture);
      expect(fixture.nativeElement.textContent).toContain('Chỉ tiêu phải lớn hơn 0');
    }
    expect(campaigns.create).not.toHaveBeenCalled();

    await type(fixture, '#campaign-target', '');
    submit(fixture);
    expect(campaigns.create).toHaveBeenCalledWith(jasmine.objectContaining({ targetValue: null }));
  });

  it('disables the target of a work type without a cumulative KPI', async () => {
    const fixture = await open();
    const root: HTMLElement = fixture.nativeElement;

    root.querySelectorAll<HTMLInputElement>('input[type="radio"]')[2].click();
    fixture.detectChanges();
    await fixture.whenStable();

    expect(root.querySelector<HTMLInputElement>('#campaign-target')?.disabled).toBeTrue();
    expect(root.textContent).toContain('Giám đốc không duyệt được');
  });

  it('adds and removes a whole department, every page of it, and keeps the others', async () => {
    employees.list.and.callFake(({ departmentId, page }: { departmentId: string; page: number }) =>
      of(
        departmentId === 'd1'
          ? pageOf([employee])
          : pageOf([page === 1 ? person('e2', 'An') : person('e3', 'Bình')], 101, page),
      ),
    );
    const fixture = await open();
    const root: HTMLElement = fixture.nativeElement;
    const [first, second] = departments(root);

    expect(departments(root).length).toBe(2);
    expect(second.textContent).toContain('PGD Cửa Bắc (2)');
    first.click();
    second.click();
    fixture.detectChanges();
    expect(chips(root)).toEqual(['Phạm Thu Hà', 'An', 'Bình']);
    expect(second.getAttribute('aria-pressed')).toBe('true');

    second.click();
    fixture.detectChanges();
    expect(chips(root)).toEqual(['Phạm Thu Hà']);

    root.querySelector<HTMLButtonElement>('.chip button')!.click();
    fixture.detectChanges();
    expect(chips(root)).toEqual([]);
  });

  it('searches employees on the server and adds the one picked', async () => {
    const fixture = await open();
    const root: HTMLElement = fixture.nativeElement;
    expect(root.querySelector('.matches')).toBeNull();

    await type(fixture, 'input[name="keyword"]', 'hà');
    await new Promise((resolve) => setTimeout(resolve, 300));
    fixture.detectChanges();
    expect(employees.list.calls.mostRecent().args[0]).toEqual({
      keyword: 'hà',
      status: 'ACTIVE',
      pageSize: 8,
    });
    root.querySelector<HTMLButtonElement>('.matches button')!.click();
    fixture.detectChanges();

    expect(chips(root)).toEqual(['Phạm Thu Hà']);
    expect(root.querySelector('.matches')).toBeNull();
  });

  it('edits a plan from its stored values, with the code and objective locked', async () => {
    campaigns.update.and.returnValue(of(plan));
    const fixture = await open(plan);
    await fixture.whenStable();
    const root: HTMLElement = fixture.nativeElement;
    const created = jasmine.createSpy('created');
    fixture.componentInstance.created.subscribe(created);

    expect(root.querySelector('h2')?.textContent).toMatch(/Sửa kế hoạch\s+CMP-1/);
    expect(root.querySelector<HTMLSelectElement>('#campaign-objective')!.disabled).toBeTrue();
    expect(chips(root)).toEqual(['Trần Văn Nam']);
    departments(root)[0].click();
    fixture.detectChanges();
    submit(fixture);

    expect(campaigns.create).not.toHaveBeenCalled();
    expect(campaigns.update).toHaveBeenCalledOnceWith('c 1', {
      name: 'Tiền gửi quý 1',
      description: null,
      startDate: '2027-01-05',
      endDate: '2027-03-31',
      workTypeIds: ['w3'],
      participantEmployeeIds: ['e7', 'e1'],
      targetValue: 4_512_345_678,
    });
    expect(created).toHaveBeenCalledWith(plan);
  });

  it('does not save a plan whose stored target was cleared', async () => {
    const fixture = await open({ ...plan, targetValue: 4.5e9 });
    await fixture.whenStable();
    const target = fixture.nativeElement.querySelector('#campaign-target') as HTMLInputElement;
    expect(target.value).toBe('4,5');
    await type(fixture, '#campaign-target', '');

    submit(fixture);

    expect(campaigns.update).not.toHaveBeenCalled();
    expect(fixture.nativeElement.textContent).toContain('Chỉ tiêu phải lớn hơn 0');
  });

  it('says so when the work types cannot be loaded', async () => {
    workTypes.list.and.returnValue(throwError(() => new Error('500')));
    const fixture = await open();

    expect(fixture.nativeElement.textContent).toContain('Không tải được dữ liệu chiến dịch');
  });

  it('says so when the employees cannot be loaded', async () => {
    employees.list.and.returnValue(throwError(() => new Error('500')));
    const fixture = await open();
    await new Promise((resolve) => setTimeout(resolve, 300));
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Không tải được danh sách nhân viên');
  });

  it('shows the server message and stays open when creating fails', async () => {
    campaigns.create.and.returnValue(
      throwError(
        () =>
          new HttpErrorResponse({ status: 409, error: { message: 'Mã chiến dịch đã tồn tại' } }),
      ),
    );
    const fixture = await open();
    await fillValidForm(fixture);

    submit(fixture);

    expect(fixture.nativeElement.querySelector('[role="alert"]')?.textContent).toContain(
      'Mã chiến dịch đã tồn tại',
    );
    expect(fixture.nativeElement.querySelector('button[type="submit"]').disabled).toBeFalse();
  });

  it('closes from the cancel button unless a save is running', async () => {
    const fixture = await open();
    const closed = jasmine.createSpy('closed');
    fixture.componentInstance.closed.subscribe(closed);

    fixture.nativeElement.querySelector('.modal-footer .button-secondary').click();

    expect(closed).toHaveBeenCalledTimes(1);
  });
});
