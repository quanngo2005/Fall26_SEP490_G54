import { ComponentFixture, fakeAsync, TestBed, tick } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { environment } from '../../../environments/environment';
import { I18nService } from '../../core/i18n/i18n.service';
import { UserAccountDetail } from '../../core/user-account.models';
import { UserAccountFormModalComponent } from './user-account-form-modal.component';

const roles = [
  { id: 'r1', code: 'QA', name: 'QA', isSystem: true },
  { id: 'r2', code: 'SALES', name: 'Sales Officer', isSystem: true },
];
const departments = [{ id: 'd1', code: 'PGD-01', name: 'Phòng Giao dịch 1' }];
const url = `${environment.apiUrl}/user-accounts`;

describe('UserAccountFormModalComponent', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [UserAccountFormModalComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(I18nService).setLanguage('vi');
  });

  afterEach(() => http.verify());

  function create(account: UserAccountDetail | null) {
    const fixture = TestBed.createComponent(UserAccountFormModalComponent);
    fixture.componentRef.setInput('account', account);
    fixture.componentRef.setInput('roles', roles);
    fixture.componentRef.setInput('departments', departments);
    fixture.detectChanges();
    return fixture;
  }

  async function chooseOption(
    fixture: ComponentFixture<unknown>,
    hostSelector: string,
    optionLabelFragment: string,
  ) {
    const root = fixture.nativeElement as HTMLElement;
    const host = root.querySelector(hostSelector) as HTMLElement;
    (host.querySelector('.ui-select-trigger') as HTMLButtonElement).click();
    fixture.detectChanges();
    const options = Array.from(host.querySelectorAll('.ui-select-option')) as HTMLElement[];
    const match = options.find((li) => li.textContent?.includes(optionLabelFragment));
    match?.click();
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  }

  it('prefills username and role from the chosen employee and shows the temporary password once created', async () => {
    const fixture = create(null);
    http.expectOne(`${url}/eligible-employees`).flush({
      success: true,
      status: 200,
      data: [
        {
          id: 'e1',
          employeeCode: 'NV0031',
          fullName: 'Vũ Thị G',
          departmentCode: 'PGD-02',
          departmentName: 'PGD-02',
          jobPositionTitle: 'Chuyên viên bán hàng',
          email: 'vtg@bank.vn',
          source: 'Import batch #123',
          suggestedRoleId: 'r2',
          suggestedUsername: 'vtg.so',
        },
      ],
    });
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    await chooseOption(fixture, '#account-employee', 'NV0031');
    const el: HTMLElement = fixture.nativeElement;
    expect((el.querySelector('#account-username') as HTMLInputElement).value).toBe('vtg.so');
    (el.querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    const req = http.expectOne(url);
    expect(req.request.body).toEqual({
      employeeId: 'e1',
      username: 'vtg.so',
      roleId: 'r2',
      mustChangePassword: true,
      initialPassword: null,
    });
    req.flush({
      success: true,
      status: 201,
      data: { account: { username: 'vtg.so' }, temporaryPassword: 'Tmp#1' },
    });
    fixture.detectChanges();
    expect((el.querySelector('#created-username') as HTMLInputElement).value).toBe('vtg.so');
    expect((el.querySelector('#temp-password') as HTMLInputElement).value).toBe('Tmp#1');

    let closed = false;
    fixture.componentInstance.closed.subscribe(() => (closed = true));
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    (el.querySelector('.modal-backdrop') as HTMLElement).click();
    expect(closed).toBe(false);
  });

  it('shows the username-exists error returned by the API', async () => {
    const fixture = create(null);
    http.expectOne(`${url}/eligible-employees`).flush({
      success: true,
      status: 200,
      data: [
        {
          id: 'e1',
          employeeCode: 'NV0031',
          fullName: 'Vũ Thị G',
          departmentCode: 'PGD-02',
          departmentName: 'PGD-02',
          jobPositionTitle: null,
          email: 'vtg@bank.vn',
          source: 'x',
          suggestedRoleId: 'r1',
          suggestedUsername: 'vtg.so',
        },
      ],
    });
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    await chooseOption(fixture, '#account-employee', 'NV0031');
    (fixture.nativeElement.querySelector('form') as HTMLFormElement).dispatchEvent(
      new Event('submit'),
    );
    http
      .expectOne(url)
      .flush(
        { success: false, status: 409, errorCode: 'USERNAME_EXISTS', data: null },
        { status: 409, statusText: 'Conflict' },
      );
    fixture.detectChanges();
    expect(
      (fixture.nativeElement as HTMLElement).querySelector('.field-error')?.textContent,
    ).toContain('Username đã tồn tại');
  });

  it('updates the edited role directly via PUT without position mismatch warning', async () => {
    const account = {
      id: 'a1',
      username: 'nva.qa',
      employeeCode: 'NV0012',
      fullName: 'Nguyễn Văn A',
      jobPositionTitle: 'Kiểm soát chất lượng',
      roleId: 'r1',
      suggestedRoleId: 'r1',
    } as UserAccountDetail;
    const fixture = create(account);
    await fixture.whenStable();
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    await chooseOption(fixture, '#account-role', 'Sales Officer');
    expect(el.querySelector('.callout.is-warning')).toBeNull();
    (el.querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    const req = http.expectOne(`${url}/a1`);
    expect(req.request.method).toBe('PUT');
    expect(req.request.body).toEqual({ roleId: 'r2' });
    req.flush({ success: true, status: 200, data: { ...account, roleId: 'r2' } });
  });

  it('auto-switches to manual mode when no eligible employees exist and submits manual account with custom password and role', async () => {
    const fixture = create(null);
    http.expectOne(`${url}/eligible-employees`).flush({
      success: true,
      status: 200,
      data: [],
    });
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelector('#account-mode-manual')?.classList.contains('is-active')).toBe(true);
    expect(el.querySelector('.modal-subtitle')?.textContent).not.toContain('SCR-ADM');

    const setInput = (selector: string, value: string) => {
      const input = el.querySelector(selector) as HTMLInputElement;
      input.value = value;
      input.dispatchEvent(new Event('input'));
      fixture.detectChanges();
    };
    expect(el.querySelector('#manual-emp-code')).toBeNull();
    expect(el.querySelector('#account-username')).toBeNull();
    setInput('#manual-full-name', 'Lê Thủ Công');
    setInput('#manual-email', 'thucong');
    expect(el.querySelector('.input-suffix')?.textContent?.trim()).toBe('@bpms.com');
    await chooseOption(fixture, '#manual-department', 'Phòng Giao dịch 1');
    http
      .match((r) => r.url === `${url}/check-availability`)
      .forEach((r) =>
        r.flush({
          success: true,
          status: 200,
          data: { available: true, suggestedEmail: 'thucong@bpms.com' },
        }),
      );
    expect(el.querySelector('#manual-position')).toBeNull();
    await chooseOption(fixture, '#account-role', 'Sales Officer');
    setInput('#account-initial-password', 'SecretPass#2026');

    const checkbox = el.querySelector('input[type="checkbox"]') as HTMLInputElement;
    expect(checkbox.disabled).toBe(false);
    checkbox.click();
    fixture.detectChanges();

    (el.querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    const req = http.expectOne(url);
    expect(req.request.body).toEqual({
      employeeId: null,
      username: 'thucong@bpms.com',
      roleId: 'r2',
      mustChangePassword: false,
      initialPassword: 'SecretPass#2026',
      fullName: 'Lê Thủ Công',
      email: 'thucong@bpms.com',
      departmentId: 'd1',
    });
    req.flush({
      success: true,
      status: 201,
      data: { account: { username: 'thucong@bpms.com' }, temporaryPassword: 'SecretPass#2026' },
    });
    fixture.detectChanges();
    expect((el.querySelector('#created-username') as HTMLInputElement).value).toBe(
      'thucong@bpms.com',
    );
    expect((el.querySelector('#temp-password') as HTMLInputElement).value).toBe('SecretPass#2026');
  });

  it('displays email conflict error in manual mode', async () => {
    const fixture = create(null);
    http.expectOne(`${url}/eligible-employees`).flush({
      success: true,
      status: 200,
      data: [],
    });
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    const setInput = (selector: string, value: string) => {
      const input = el.querySelector(selector) as HTMLInputElement;
      input.value = value;
      input.dispatchEvent(new Event('input'));
      fixture.detectChanges();
    };
    setInput('#manual-full-name', 'Test User');
    setInput('#manual-email', 'dup');
    await chooseOption(fixture, '#manual-department', 'Phòng Giao dịch 1');
    http
      .match((r) => r.url === `${url}/check-availability`)
      .forEach((r) =>
        r.flush({
          success: true,
          status: 200,
          data: { available: true, suggestedEmail: 'dup@bpms.com' },
        }),
      );
    await chooseOption(fixture, '#account-role', 'QA');

    (el.querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    http
      .expectOne(url)
      .flush(
        { success: false, status: 409, errorCode: 'EMAIL_EXISTS', data: null },
        { status: 409, statusText: 'Conflict' },
      );
    fixture.detectChanges();
    await fixture.whenStable();
    http
      .match((r) => r.url === `${url}/check-availability`)
      .forEach((r) =>
        r.flush({
          success: true,
          status: 200,
          data: { available: false, suggestedEmail: 'dup1@bpms.com' },
        }),
      );
    fixture.detectChanges();
    expect(el.querySelector('.field-error')?.textContent).toContain('Email');
  });

  it('auto-generates email from Vietnamese full name via debounced API check and blocks taken email with 1-click suggestion', fakeAsync(() => {
    const fixture = create(null);
    http.expectOne(`${url}/eligible-employees`).flush({
      success: true,
      status: 200,
      data: [],
    });
    fixture.detectChanges();
    tick();
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    const setInput = (selector: string, value: string) => {
      const input = el.querySelector(selector) as HTMLInputElement;
      input.value = value;
      input.dispatchEvent(new Event('input'));
      fixture.detectChanges();
    };
    const emailInput = () => el.querySelector('#manual-email') as HTMLInputElement;
    const submitBtn = () => el.querySelector('button[type="submit"]') as HTMLButtonElement;

    // 1. Typing Vietnamese name triggers immediate preview + debounced server check
    setInput('#manual-full-name', 'Trương Duy Mạnh');
    tick();
    fixture.detectChanges();
    expect(emailInput().value).toBe('manh.truong');

    tick(300);
    const nameReq = http.expectOne((r) => r.url === `${url}/check-availability`);
    expect(nameReq.request.params.get('fullName')).toBe('Trương Duy Mạnh');
    nameReq.flush({
      success: true,
      status: 200,
      data: { available: true, suggestedEmail: 'manh.truong1@bpms.com' },
    });
    fixture.detectChanges();
    tick();
    fixture.detectChanges();
    expect(emailInput().value).toBe('manh.truong1');
    expect(el.querySelector('.field-success')?.textContent).toContain('Có thể sử dụng');

    // 2. Typing a taken email manually disables submit and shows 1-click suggestion
    setInput('#manual-email', 'manh.truong');
    tick(300);
    const emailReq = http.expectOne((r) => r.url === `${url}/check-availability`);
    expect(emailReq.request.params.get('email')).toBe('manh.truong@bpms.com');
    emailReq.flush({
      success: true,
      status: 200,
      data: { available: false, suggestedEmail: 'manh.truong2@bpms.com' },
    });
    fixture.detectChanges();
    tick();
    fixture.detectChanges();
    expect(submitBtn().disabled).toBe(true);
    expect(el.querySelector('.availability-row')?.textContent).toContain('manh.truong2@bpms.com');

    // 3. Clicking "Dùng gợi ý" applies suggestion and re-enables submit
    (el.querySelector('.availability-row .link-button') as HTMLButtonElement).click();
    fixture.detectChanges();
    tick();
    fixture.detectChanges();
    expect(emailInput().value).toBe('manh.truong2');
    expect(submitBtn().disabled).toBe(false);
    expect(el.querySelector('.field-success')?.textContent).toContain('Có thể sử dụng');
  }));

  it('cascades branch selection to child departments and sends branchId in manual mode', async () => {
    const fixture = TestBed.createComponent(UserAccountFormModalComponent);
    fixture.componentRef.setInput('account', null);
    fixture.componentRef.setInput('roles', [
      ...roles,
      { id: 'r3', code: 'BRANCH_MANAGER', name: 'Giám đốc chi nhánh', isSystem: true },
    ]);
    fixture.componentRef.setInput('departments', [
      {
        id: 'b-pc',
        code: 'CN-HN',
        name: 'Chi nhánh Phố Cổ',
        levelType: 'BRANCH',
        parentDepartmentId: null,
      },
      {
        id: 'd-pc',
        code: 'CN-HN-TS',
        name: 'Phòng KD Phố Cổ',
        levelType: 'DEPARTMENT',
        parentDepartmentId: 'b-pc',
      },
      {
        id: 'b-hl',
        code: 'CN-HL',
        name: 'Chi nhánh Hoà Lạc',
        levelType: 'BRANCH',
        parentDepartmentId: null,
      },
      {
        id: 'd-hl',
        code: 'CN-HL-TS',
        name: 'Phòng KD Hoà Lạc',
        levelType: 'DEPARTMENT',
        parentDepartmentId: 'b-hl',
      },
    ]);
    fixture.detectChanges();
    http.expectOne(`${url}/eligible-employees`).flush({ success: true, status: 200, data: [] });
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();

    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelector('#manual-branch')).not.toBeNull();
    await chooseOption(fixture, '#manual-branch', 'Chi nhánh Hoà Lạc');

    // Department dropdown now lists only Hoà Lạc units (excludes Phố Cổ)
    const deptHost = el.querySelector('#manual-department') as HTMLElement;
    (deptHost.querySelector('.ui-select-trigger') as HTMLButtonElement).click();
    fixture.detectChanges();
    const deptOptionsText = Array.from(deptHost.querySelectorAll('.ui-select-option')).map((li) =>
      li.textContent?.trim(),
    );
    expect(deptOptionsText.some((text) => text?.includes('Phòng KD Hoà Lạc'))).toBe(true);
    expect(deptOptionsText.some((text) => text?.includes('Phòng KD Phố Cổ'))).toBe(false);
    (
      Array.from(deptHost.querySelectorAll('.ui-select-option')).find((li) =>
        li.textContent?.includes('Phòng KD Hoà Lạc'),
      ) as HTMLElement
    ).click();
    fixture.detectChanges();

    const setInput = (selector: string, value: string) => {
      const input = el.querySelector(selector) as HTMLInputElement;
      input.value = value;
      input.dispatchEvent(new Event('input'));
      fixture.detectChanges();
    };
    setInput('#manual-full-name', 'Nguyễn Hoà Lạc');
    setInput('#manual-email', 'nguyen.hl');
    await chooseOption(fixture, '#account-role', 'Sales Officer');
    http
      .match((r) => r.url === `${url}/check-availability`)
      .forEach((r) =>
        r.flush({
          success: true,
          status: 200,
          data: { available: true, suggestedEmail: 'nguyen.hl@bpms.com' },
        }),
      );

    (el.querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    const req = http.expectOne(url);
    expect(req.request.body.branchId).toBe('b-hl');
    expect(req.request.body.departmentId).toBe('d-hl');
    req.flush({
      success: true,
      status: 201,
      data: { account: { username: 'nguyen.hl@bpms.com' }, temporaryPassword: 'Tmp#2' },
    });
    http
      .match((r) => r.url === `${url}/check-availability`)
      .forEach((r) =>
        r.flush({
          success: true,
          status: 200,
          data: { available: true, suggestedEmail: 'nguyen.hl@bpms.com' },
        }),
      );
  });
});
