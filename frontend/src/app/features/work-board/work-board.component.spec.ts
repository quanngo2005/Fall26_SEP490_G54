import { Component, input, output, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { ActivatedRoute, provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { AuthService } from '../../core/auth.service';
import { DepartmentMembers } from '../../core/department.models';
import { DepartmentService } from '../../core/department.service';
import { EmployeeDetail } from '../../core/employee.models';
import { EmployeeService } from '../../core/employee.service';
import { I18nService } from '../../core/i18n/i18n.service';
import { PagedResult } from '../../core/paged-result.model';
import { WorkListItem } from '../../core/work.models';
import { WorkService } from '../../core/work.service';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { HandoverDialogComponent } from './handover-dialog.component';
import { HandoverListComponent } from './handover-list.component';
import { WorkBoardComponent } from './work-board.component';
import { WorkDetailDrawerComponent } from './work-detail-drawer.component';
import { WorkWorkloadMonitorComponent } from './work-workload-monitor.component';

@Component({ selector: 'app-header', template: '' })
class HeaderStub {}
@Component({ selector: 'app-sidebar', template: '' })
class SidebarStub {}
@Component({ selector: 'app-work-detail-drawer', template: '' })
class DrawerStub {
  readonly workId = input.required<string>();
  readonly openWork = output<string>();
  readonly closed = output<void>();
}
@Component({ selector: 'app-work-workload-monitor', template: '' })
class MonitorStub {
  readonly defaultDepartmentId = input.required<string>();
  readonly now = input.required<Date>();
  readonly openWork = output<string>();
}
@Component({ selector: 'app-handover-list', template: '' })
class HandoversStub {
  readonly members = input.required<unknown[]>();
  readonly initialDirection = input.required<string>();
  readonly openWork = output<string>();
  readonly changed = output<{ kind: 'success' | 'error'; text: string }>();
}
@Component({ selector: 'app-handover-dialog', template: '' })
class HandoverStub {
  readonly works = input.required<unknown[]>();
  readonly closed = output<void>();
  readonly requested = output<unknown>();
}

describe('WorkBoardComponent', () => {
  let fixture: ComponentFixture<WorkBoardComponent>;
  const works = jasmine.createSpyObj<WorkService>('WorkService', ['list']);
  const employees = jasmine.createSpyObj<EmployeeService>('EmployeeService', ['me']);
  const departments = jasmine.createSpyObj<DepartmentService>('DepartmentService', ['members']);
  const root = (): HTMLElement => fixture.nativeElement as HTMLElement;
  const title = (): string => root().querySelector('h1')!.textContent!.trim();
  const child = <T>(type: new () => T): T | undefined =>
    fixture.debugElement.query(By.directive(type))?.componentInstance as T | undefined;

  function click(label: string): void {
    Array.from(root().querySelectorAll('button'))
      .find((item) => item.textContent?.trim() === label)!
      .click();
    fixture.detectChanges();
  }

  function show(role: string, view: string): void {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: WorkService, useValue: works },
        { provide: EmployeeService, useValue: employees },
        { provide: DepartmentService, useValue: departments },
        { provide: ActivatedRoute, useValue: { snapshot: { data: { view } } } },
        { provide: AuthService, useValue: { currentUser: signal({ roles: [role] }) } },
      ],
    });
    TestBed.overrideComponent(WorkBoardComponent, {
      remove: {
        imports: [
          HandoverDialogComponent,
          HandoverListComponent,
          HeaderComponent,
          SidebarComponent,
          WorkDetailDrawerComponent,
          WorkWorkloadMonitorComponent,
        ],
      },
      add: {
        imports: [HandoverStub, HandoversStub, HeaderStub, SidebarStub, DrawerStub, MonitorStub],
      },
    });
    TestBed.inject(I18nService).setLanguage('vi');
    fixture = TestBed.createComponent(WorkBoardComponent);
    fixture.detectChanges();
  }

  beforeEach(() => {
    employees.me.and.returnValue(of({ id: 'e1', departmentId: 'd1' } as EmployeeDetail));
    departments.members.and.returnValue(of({ items: [{ id: 'e2' }] } as DepartmentMembers));
    works.list.and.returnValue(of({ items: [{ id: 'w1' }] } as PagedResult<WorkListItem>));
  });

  it('opens the monitor for a manager, its works, and the handovers of the department', () => {
    show('DEPT_MANAGER', 'monitor');
    expect(title()).toBe('Giám sát tải việc');
    expect(child(MonitorStub)!.defaultDepartmentId()).toBe('d1');
    child(MonitorStub)!.openWork.emit('w9');
    fixture.detectChanges();
    expect(child(DrawerStub)!.workId()).toBe('w9');
    child(DrawerStub)!.closed.emit();
    fixture.detectChanges();
    expect(child(DrawerStub)).toBeUndefined();

    click(TestBed.inject(I18nService).translate('work.handoverList.tab'));
    expect(child(HandoversStub)!.initialDirection()).toBe('ALL');
    expect(child(HandoversStub)!.members().length).toBe(1);
    expect(root().querySelector('a')!.getAttribute('href')).toBe('/my-work');
  });

  it('keeps an employee on handovers, where a work can be handed over', () => {
    show('EMPLOYEE', 'monitor');
    expect(child(MonitorStub)).toBeUndefined();
    expect(child(HandoversStub)!.initialDirection()).toBe('INCOMING');
    // The tab and the button may read the same, so the button is found by its style.
    const transfer = root().querySelector<HTMLButtonElement>('.button-secondary')!;
    transfer.click();
    fixture.detectChanges();
    expect(works.list).toHaveBeenCalledWith({
      assigneeEmployeeId: 'e1',
      status: ['NEW', 'IN_PROGRESS'],
      pageSize: 100,
    });
    child(HandoverStub)!.requested.emit({ workCode: 'WRK-1', toEmployeeName: 'Lê C' });
    fixture.detectChanges();
    expect(child(HandoverStub)).toBeUndefined();
    expect(root().querySelector('.toast')!.textContent).toContain('WRK-1');

    works.list.and.returnValue(throwError(() => new Error()));
    transfer.click();
    fixture.detectChanges();
    expect(root().querySelector('.toast-error')).not.toBeNull();
  });

  it('offers another try when the profile fails', () => {
    employees.me.and.returnValue(throwError(() => new Error()));
    show('EMPLOYEE', 'handovers');
    expect(child(HandoversStub)).toBeUndefined();
    employees.me.and.returnValue(of({ id: 'e1', departmentId: 'd1' } as EmployeeDetail));
    click(TestBed.inject(I18nService).translate('work.state.retry'));
    expect(child(HandoversStub)).toBeDefined();
  });
});
