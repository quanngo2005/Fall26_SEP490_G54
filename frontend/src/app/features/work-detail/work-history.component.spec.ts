import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { of, throwError } from 'rxjs';
import { I18nService } from '../../core/i18n/i18n.service';
import { ServiceHistoryItem } from '../../core/work.models';
import { WorkService } from '../../core/work.service';
import { CustomerServicesComponent } from './customer-services.component';
import { detail } from './work-panel.testing';
import { WorkHistoryComponent } from './work-history.component';

const item = (
  workId: string | null,
  extra: Partial<ServiceHistoryItem> = {},
): ServiceHistoryItem => ({
  workTypeName: `Dịch vụ ${workId}`,
  campaignName: null,
  handledBy: 'Lê C',
  status: 'DONE',
  outcome: 'SUCCESS',
  completedAt: '2027-01-05T09:00:00+07:00',
  updatedAt: '2027-01-05T09:00:00+07:00',
  workId,
  ...extra,
});

describe('WorkHistoryComponent', () => {
  let fixture: ComponentFixture<WorkHistoryComponent>;
  const works = jasmine.createSpyObj<WorkService>('WorkService', ['activities', 'serviceHistory']);
  const root = (): HTMLElement => fixture.nativeElement as HTMLElement;

  function show(): string {
    fixture = TestBed.createComponent(WorkHistoryComponent);
    fixture.componentRef.setInput('work', detail());
    fixture.detectChanges();
    fixture.detectChanges();
    return root().textContent!.replace(/\s+/g, ' ');
  }

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [{ provide: WorkService, useValue: works }] });
    TestBed.inject(I18nService).setLanguage('vi');
    works.activities.and.returnValue(of([]));
  });

  it('shows three services in use, then the rest; only readable ones open', () => {
    works.serviceHistory.and.returnValue(
      of({
        customerCif: '0001',
        unavailableReason: null,
        items: [
          item('w1'),
          item('a'),
          item(null, { workTypeName: 'Của người khác' }),
          item('lost', { outcome: 'REFUSED' }),
          item('b', { outcome: null, status: 'VERIFIED' }),
          item('c'),
        ],
      }),
    );
    show();
    expect(fixture.debugElement.query(By.directive(CustomerServicesComponent))).not.toBeNull();
    expect(root().querySelectorAll('.services li').length).toBe(3);
    expect(root().textContent).not.toContain('Dịch vụ w1');
    expect(root().textContent).not.toContain('Dịch vụ lost');
    const opened = jasmine.createSpy();
    fixture.componentInstance.openWork.subscribe(opened);
    root().querySelector<HTMLButtonElement>('.services .link')!.click();
    expect(opened).toHaveBeenCalledWith('a');
    root().querySelector<HTMLButtonElement>('.more')!.click();
    fixture.detectChanges();
    expect(root().querySelectorAll('.services li').length).toBe(4);
  });

  it('tells a missing CIF, no history and a failure apart', () => {
    works.serviceHistory.and.returnValue(
      of({ customerCif: null, unavailableReason: 'NO_CIF', items: [] }),
    );
    expect(show()).toContain('Chưa có CIF');
    works.serviceHistory.and.returnValue(throwError(() => new Error()));
    works.activities.and.returnValue(throwError(() => new Error()));
    const content = show();
    expect(content).toContain('Chưa tải được lịch sử dịch vụ.');
    expect(content).toContain('Chưa tải được lịch sử.');
  });

  it('lists the log', () => {
    works.serviceHistory.and.returnValue(
      of({ customerCif: '0001', unavailableReason: null, items: [] }),
    );
    works.activities.and.returnValue(
      of([
        {
          id: 'a1',
          action: 'CREATED',
          message: 'Giao công việc',
          actorEmployeeId: null,
          actorName: null,
          createdAt: '2027-01-05T09:00:00+07:00',
        },
      ]),
    );
    const content = show();
    expect(content).toContain('Chưa có dịch vụ nào khác');
    expect(content).toContain('Giao công việc Hệ thống');
  });
});
