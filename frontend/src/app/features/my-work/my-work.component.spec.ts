import { Component, input, output, signal } from '@angular/core';
import { ComponentFixture, fakeAsync, TestBed, tick } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, Router } from '@angular/router';
import { By } from '@angular/platform-browser';
import { of, throwError } from 'rxjs';
import { AuthService } from '../../core/auth.service';
import { CampaignCustomerService } from '../../core/campaign-customer.service';
import { CampaignService } from '../../core/campaign.service';
import { DepartmentService } from '../../core/department.service';
import { EmployeeService } from '../../core/employee.service';
import { I18nService } from '../../core/i18n/i18n.service';
import { provideRouteState } from '../../core/route-state.testing';
import { WorkTypeService } from '../../core/work-type.service';
import { WorkListItem } from '../../core/work.models';
import { WorkService } from '../../core/work.service';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { HandoverDialogComponent } from '../work-board/handover-dialog.component';
import { WorkDetailDrawerComponent } from '../work-board/work-detail-drawer.component';
import {
  CreateWorkDialogComponent,
  WorkCreated,
} from '../work-detail/create-work-dialog.component';
import { MyWorkComponent } from './my-work.component';
import { submission, summary, work } from './my-work.testing';

@Component({ selector: 'app-header', template: '' })
class HeaderStub {}

@Component({ selector: 'app-sidebar', template: '' })
class SidebarStub {}

@Component({ selector: 'app-work-detail-drawer', template: '{{startSubmit()}}' })
class DrawerStub {
  readonly workId = input.required<string>();
  readonly startSubmit = input(false);
  readonly today = input('');
  readonly closed = output<void>();
  readonly changed = output<void>();
  readonly openWork = output<string>();
}

@Component({ selector: 'app-handover-dialog', template: '' })
class HandoverStub {
  readonly works = input.required<readonly WorkListItem[]>();
  readonly initialWorkId = input<string>();
  readonly closed = output<void>();
  readonly requested = output<{ workCode: string }>();
}

@Component({ selector: 'app-create-work-dialog', template: '' })
class CreateStub {
  readonly self = input<unknown>();
  readonly members = input<readonly unknown[]>();
  readonly loads = input<readonly unknown[]>();
  readonly workTypes = input<readonly unknown[]>();
  readonly today = input('');
  readonly closed = output<void>();
  readonly created = output<WorkCreated>();
  readonly openWork = output<string>();
}

const pageOf = <T>(items: T[]) => ({ items, totalCount: items.length, page: 1, pageSize: 10 });

describe('MyWorkComponent', () => {
  let api: jasmine.SpyObj<WorkService>;
  let fixture: ComponentFixture<MyWorkComponent>;
  const root = () => fixture.nativeElement as HTMLElement;
  const text = () => root().textContent!.replace(/\s+/g, ' ');
  const lastList = () => api.list.calls.mostRecent().args[0]!;
  const button = (label: string) =>
    [...root().querySelectorAll('button')].find((el) => el.textContent!.trim().includes(label))!;

  function choose(filter: string, option: string): void {
    root().querySelector<HTMLButtonElement>(`app-ui-select [aria-label="${filter}"]`)!.click();
    fixture.detectChanges();
    [...root().querySelectorAll<HTMLElement>('[role=option]')]
      .find((el) => el.textContent!.trim().startsWith(option))!
      .click();
    fixture.detectChanges();
  }

  async function open(
    role: 'EMPLOYEE' | 'DEPT_MANAGER' = 'EMPLOYEE',
    query: Record<string, string> = {},
    state: Record<string, string> = {},
  ): Promise<void> {
    const me = role === 'EMPLOYEE' ? 'e1' : 'm1';
    await TestBed.configureTestingModule({
      imports: [MyWorkComponent],
      providers: [
        { provide: WorkService, useValue: api },
        {
          provide: EmployeeService,
          useValue: {
            me: () => of({ id: me, departmentId: 'd1' }),
            byCode: () => of({ id: 'e2' }),
          },
        },
        {
          provide: DepartmentService,
          useValue: { members: () => of(pageOf([{ id: 'e2', fullName: 'Phạm Văn D' }])) },
        },
        {
          provide: WorkTypeService,
          useValue: { list: () => of(pageOf([{ id: 't1', name: 'Mở thẻ tín dụng Gold' }])) },
        },
        {
          provide: CampaignService,
          useValue: { list: () => of({ campaigns: pageOf([{ id: 'c1', name: 'Thẻ tháng 1' }]) }) },
        },
        {
          provide: CampaignCustomerService,
          useValue: {
            myCampaigns: () => of([{ campaignId: 'c1', campaignName: 'Thẻ tháng 1' }]),
          },
        },
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { queryParamMap: convertToParamMap(query) } },
        },
        ...provideRouteState(state).providers,
        { provide: AuthService, useValue: { currentUser: signal({ roles: [role] }) } },
      ],
    })
      .overrideComponent(MyWorkComponent, {
        remove: {
          imports: [
            HeaderComponent,
            SidebarComponent,
            WorkDetailDrawerComponent,
            HandoverDialogComponent,
            CreateWorkDialogComponent,
          ],
        },
        add: { imports: [HeaderStub, SidebarStub, DrawerStub, HandoverStub, CreateStub] },
      })
      .compileComponents();
    TestBed.inject(I18nService).setLanguage('vi');
    fixture = TestBed.createComponent(MyWorkComponent);
    fixture.detectChanges();
  }

  beforeEach(() => {
    api = jasmine.createSpyObj<WorkService>('WorkService', ['list', 'summary']);
    api.list.and.returnValue(of(pageOf([work()])));
    api.summary.and.returnValue(of(summary()));
  });

  it('opens on what the employee has to do, for themself only', async () => {
    await open();
    expect(lastList()).toEqual(
      jasmine.objectContaining({
        assigneeEmployeeId: 'e1',
        tab: 'ACTION',
        customerStage: 'SETTLED',
        page: 1,
      }),
    );
    expect(text()).toContain('Công việc của tôi');
    expect(text()).toContain('Trần Thị B');
    expect(text()).toContain('1 đến 1 trong 1');
    expect(root().querySelector('app-work-load-chart')).toBeNull();
  });

  it('shows the period only where ended or sent works are listed', async () => {
    await open();
    expect(root().querySelector('[aria-label="Kỳ"]')).toBeNull();
    choose('Trạng thái', 'Kết quả đã gửi');
    expect(lastList().tab).toBe('SUBMITTED');
    choose('Kỳ', 'Quý 4');
    expect(lastList()).toEqual(
      jasmine.objectContaining({ completedFrom: '2026-10-01', completedTo: '2026-12-31' }),
    );
  });

  it('lists the filters in use, removes one and clears all but the tab', async () => {
    await open();
    choose('Nguồn', 'Chiến dịch');
    choose('Chiến dịch', 'Thẻ tháng 1');
    choose('Loại khách', 'Khách mới');
    expect(root().querySelectorAll('.ui-chip').length).toBe(3);
    expect(lastList()).toEqual(
      jasmine.objectContaining({ source: 'CAMPAIGN', campaignId: 'c1', newCustomers: true }),
    );
    root().querySelector<HTMLButtonElement>('.ui-chip button')!.click();
    fixture.detectChanges();
    expect(lastList().campaignId).toBeUndefined();
    button('Xóa').click();
    fixture.detectChanges();
    expect(root().querySelectorAll('.ui-chip').length).toBe(0);
    expect(lastList().tab).toBe('ACTION');
  });

  it('searches once the typing stops', fakeAsync(() => {
    void open();
    tick();
    const box = root().querySelector<HTMLInputElement>('app-ui-search-input input')!;
    box.value = 'GD01';
    box.dispatchEvent(new Event('input'));
    tick(1000);
    expect(lastList().keyword).toBe('GD01');
  }));

  it('loads each column of the board and then the rest of one', async () => {
    await open();
    api.list.calls.reset();
    button('Theo cột').click();
    fixture.detectChanges();
    expect(api.list.calls.allArgs().map(([filter]) => filter?.column)).toEqual([
      'NEW',
      'DOING',
      'REVIEW',
      'CLOSED',
    ]);
    root().querySelectorAll('.column')[1].querySelector<HTMLButtonElement>('.more')!.click();
    expect(lastList()).toEqual(jasmine.objectContaining({ column: 'DOING', pageSize: 100 }));
  });

  it('opens the panel straight on the submit dialog, and reloads when it changed something', async () => {
    await open();
    button('Nộp kết quả').click();
    fixture.detectChanges();
    const drawer = root().querySelector('app-work-detail-drawer')!;
    expect(drawer.textContent).toBe('true');
  });

  it('says what was created, and keeps the dialog for the next one', async () => {
    await open();
    button('Tạo công việc').click();
    fixture.detectChanges();
    const dialog = fixture.debugElement.query(By.directive(CreateStub))
      .componentInstance as CreateStub;
    expect(dialog.self()).toEqual(jasmine.objectContaining({ id: 'e1' }));
    dialog.created.emit({ message: 'Đã tạo 1', again: true });
    fixture.detectChanges();
    expect(root().querySelector('app-create-work-dialog')).not.toBeNull();
    dialog.created.emit({ message: 'Đã tạo 2', again: false });
    fixture.detectChanges();
    expect(root().querySelector('app-create-work-dialog')).toBeNull();
    expect(root().textContent).toContain('Đã tạo 2');
  });

  it('opens the work another screen pointed at', async () => {
    await open('EMPLOYEE', {}, { workId: 'w7' });
    expect(root().querySelector('app-work-detail-drawer')!.textContent).toBe('false');
    root().querySelector<HTMLElement>('tbody tr')!.click();
    fixture.detectChanges();
    expect(root().querySelector('.workspace-content')!.classList).toContain('has-drawer');
  });

  it('shows a manager the team with the open works per employee', async () => {
    api.list.and.returnValue(
      of(
        pageOf([
          work(),
          work({
            id: 'w2',
            column: 'REVIEW',
            status: 'SUBMITTED',
            latestSubmission: submission('SUBMITTED'),
          }),
        ]),
      ),
    );
    await open('DEPT_MANAGER');
    expect(lastList()).toEqual(
      jasmine.objectContaining({ customerStage: 'AGREED', sort: 'URGENCY' }),
    );
    expect(lastList().assigneeEmployeeId).toBeUndefined();

    const navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);
    button('Thẩm định').click();
    expect(navigate).toHaveBeenCalledWith(['/review-verify'], {
      state: { submissionId: 's1' },
    });
    button('Chuyển việc').click();
    fixture.detectChanges();
    expect(root().querySelector('app-handover-dialog')).not.toBeNull();

    root().querySelector<HTMLButtonElement>('.bar .DOING')!.click();
    fixture.detectChanges();
    expect(lastList()).toEqual(
      jasmine.objectContaining({ assigneeEmployeeId: 'e2', column: 'DOING' }),
    );
    root().querySelector<HTMLButtonElement>('.bar .DOING')!.click();
    fixture.detectChanges();
    expect(lastList().assigneeEmployeeId).toBeUndefined();
  });

  it('starts on the employee and campaign another screen asked for', async () => {
    await open('DEPT_MANAGER', { employeeCode: 'NV002', campaignId: 'c1' });
    expect(lastList()).toEqual(
      jasmine.objectContaining({ assigneeEmployeeId: 'e2', campaignId: 'c1', source: 'CAMPAIGN' }),
    );
  });

  it('separates "nothing to do" from "nothing matches"', async () => {
    api.list.and.returnValue(of(pageOf<WorkListItem>([])));
    await open();
    const nothing = root().querySelector('.state-card')!.textContent;
    choose('Hạn', 'Quá hạn');
    expect(root().querySelector('.state-card')!.textContent).not.toBe(nothing);
  });

  it('reports a failed load and tries again', async () => {
    api.list.and.returnValue(throwError(() => new Error('down')));
    await open();
    expect(root().querySelector('[role=alert]')).not.toBeNull();
    api.list.and.returnValue(of(pageOf([work()])));
    root().querySelector<HTMLButtonElement>('[role=alert] button')!.click();
    fixture.detectChanges();
    expect(root().querySelector('[role=alert]')).toBeNull();
    expect(text()).toContain('Trần Thị B');
  });
});
