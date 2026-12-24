import { CUSTOM_ELEMENTS_SCHEMA, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap } from '@angular/router';
import { of, Subject, throwError } from 'rxjs';
import { DepartmentService } from '../../../core/department.service';
import { I18nService } from '../../../core/i18n/i18n.service';
import { NotificationService } from '../../../core/notification.service';
import { PlanVersionDetail, YearPlan } from '../../../core/target-plan.models';
import { TargetAssignmentService } from '../../../core/target-assignment.service';
import { TargetPlanService } from '../../../core/target-plan.service';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import { TargetPlanPageComponent } from './target-plan-page.component';

const plan = {
  branchId: 'br1',
  year: 2026,
  status: 'ACTIVE',
  departments: [],
  kpis: [],
  catalog: [],
  periods: [],
  versions: [{ id: 'v2', number: 2, name: 'Dời Q4', status: 'PENDING_DM', appliedAt: null }],
} as unknown as YearPlan;

const version = (status: string, waiting: string[]): PlanVersionDetail =>
  ({
    id: 'v2',
    number: 2,
    name: 'Dời Q4',
    status,
    reason: 'Dời',
    branchId: 'br1',
    year: 2026,
    periods: [],
    kpis: [],
    departments: ['PGD A', 'PGD B'].map((name) => ({
      departmentId: name,
      name,
      changed: true,
      hasEmployeeTargets: true,
      status: waiting.includes(name) ? 'WAITING_DM' : 'CONFIRMED',
    })),
    branchYearId: 'by1',
  }) as unknown as PlanVersionDetail;

describe('TargetPlanPageComponent, live answers of the departments', () => {
  let api: jasmine.SpyObj<TargetPlanService>;
  let targetChanges: Subject<void>;
  let page: HTMLElement;
  let detect: () => void;

  beforeEach(() => {
    targetChanges = new Subject<void>();
    api = jasmine.createSpyObj<TargetPlanService>('TargetPlanService', [
      'get',
      'employees',
      'getVersion',
      'listDrafts',
      'createVersion',
      'deleteVersion',
    ]);
    api.get.and.returnValue(of(plan));
    api.listDrafts.and.returnValue(of([]));
    api.employees.and.returnValue(of([]));
    const departments = jasmine.createSpyObj<DepartmentService>('DepartmentService', ['list']);
    departments.list.and.returnValue(
      of({
        items: [{ id: 'br1', name: 'Chi nhánh', levelType: 'BRANCH' }],
        totalCount: 1,
        page: 1,
        pageSize: 100,
      }) as unknown as ReturnType<DepartmentService['list']>,
    );
    TestBed.configureTestingModule({
      providers: [
        { provide: TargetPlanService, useValue: api },
        { provide: DepartmentService, useValue: departments },
        { provide: TargetAssignmentService, useValue: { setup: () => of(null) } },
        { provide: NotificationService, useValue: { targetChanges, unreadCount: signal(0) } },
        {
          provide: ActivatedRoute,
          useValue: {
            paramMap: of(convertToParamMap({ year: '2026' })),
            snapshot: { queryParamMap: convertToParamMap({}) },
          },
        },
      ],
    }).overrideComponent(TargetPlanPageComponent, {
      remove: { imports: [HeaderComponent, SidebarComponent] },
      add: { schemas: [CUSTOM_ELEMENTS_SCHEMA] },
    });
    TestBed.inject(I18nService).setLanguage('vi');
    const fixture = TestBed.createComponent(TargetPlanPageComponent);
    detect = () => fixture.detectChanges();
    detect();
    page = fixture.nativeElement as HTMLElement;
  });

  function openWaitingVersion(): void {
    api.getVersion.and.returnValue(of(version('PENDING_DM', ['PGD A', 'PGD B'])));
    page.querySelector<HTMLButtonElement>('.heading-row .button-primary')!.click();
    detect();
  }

  it('keeps only the departments that still have to answer', () => {
    openWaitingVersion();
    expect(page.textContent).toContain('PGD A');

    api.getVersion.and.returnValue(of(version('PENDING_DM', ['PGD B'])));
    targetChanges.next();
    detect();

    expect(page.textContent).not.toContain('PGD A');
    expect(page.textContent).toContain('PGD B');
  });

  it('goes back to the published plan once the version is in effect', () => {
    openWaitingVersion();
    api.getVersion.and.returnValue(of(version('APPLIED', [])));
    api.get.calls.reset();
    targetChanges.next();
    detect();

    expect(api.get).toHaveBeenCalledOnceWith('br1', 2026);
    expect(page.querySelector('app-plan-version-review')).toBeNull();
    expect(page.querySelector('app-plan-progress')).not.toBeNull();
  });

  const buttonNamed = (name: string) =>
    [...page.querySelectorAll<HTMLButtonElement>('button')].find((b) =>
      b.textContent?.includes(name),
    )!;
  const refused = (message?: string) => throwError(() => ({ error: message ? { message } : null }));

  it('cancels a waiting version only after a yes', () => {
    openWaitingVersion();
    api.deleteVersion.and.returnValue(of(undefined) as never);
    const confirm = spyOn(window, 'confirm').and.returnValue(false);

    buttonNamed('Huỷ phiên bản').click();
    expect(confirm.calls.mostRecent().args[0]).toContain('#2');
    expect(api.deleteVersion).not.toHaveBeenCalled();

    confirm.and.returnValue(true);
    buttonNamed('Huỷ phiên bản').click();
    detect();
    expect(api.deleteVersion).toHaveBeenCalledOnceWith('v2');
    expect(page.querySelector('app-plan-progress')).not.toBeNull();
  });

  it('keeps the version open and says why when the server refuses to cancel it', () => {
    openWaitingVersion();
    spyOn(window, 'confirm').and.returnValue(true);
    api.deleteVersion.and.returnValue(refused('Phiên bản đã có hiệu lực.'));

    buttonNamed('Huỷ phiên bản').click();
    detect();

    expect(page.querySelector('.message')?.textContent).toContain('Phiên bản đã có hiệu lực.');
    expect(page.querySelector('app-plan-version-review')).not.toBeNull();
  });

  it('goes back to the plan when the open version can no longer be read', () => {
    openWaitingVersion();
    api.getVersion.and.returnValue(refused());
    targetChanges.next();
    detect();
    expect(page.querySelector('app-plan-version-review')).toBeNull();
    expect(page.querySelector('app-plan-progress')).not.toBeNull();
  });

  it('reloads the published plan quietly', () => {
    api.get.calls.reset();
    targetChanges.next();
    detect();
    expect(api.get).toHaveBeenCalledTimes(1);
    expect(page.querySelector('.spinner')).toBeNull();
  });
});
