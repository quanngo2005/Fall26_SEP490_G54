import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { environment } from '../../../environments/environment';
import { AppealListItem } from '../../core/appeal.models';
import { I18nService } from '../../core/i18n/i18n.service';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { MyAppealsComponent } from './my-appeals.component';

@Component({ selector: 'app-header', template: '' })
class HeaderStub {}
@Component({ selector: 'app-sidebar', template: '' })
class SidebarStub {}

const base = `${environment.apiUrl}/appeals`;
const envelope = <T>(data: T) => ({ success: true, status: 200, data });

const listItem = (over: Partial<AppealListItem> = {}): AppealListItem => ({
  id: 'a1b2c3d4-0000-0000-0000-000000000001',
  performanceEvaluationId: 'ev1',
  evaluationPeriodId: 'p1',
  evaluationPeriodName: 'Tháng 10/2026',
  appealType: 'WORK',
  workId: 'w1',
  workCode: 'WK-1018',
  workTitle: 'Mở thẻ tín dụng',
  riskEventId: null,
  riskEventCode: null,
  riskEventType: null,
  riskEventSeverity: null,
  employeeId: 'e1',
  employeeCode: 'NV01',
  employeeName: 'Nguyễn Văn A',
  status: 'OPEN',
  filedAt: '2026-10-20T09:00:00+07:00',
  forwardedAt: null,
  decidedAt: null,
  submittedToHoAt: null,
  updatedAt: '2026-10-20T09:00:00+07:00',
  jobPositionTitle: 'CVKD',
  forwardedByEmployeeName: null,
  dmNote: null,
  resolvedByEmployeeName: null,
  note: null,
  ...over,
});

describe('MyAppealsComponent', () => {
  let http: HttpTestingController;

  const flushLoad = (items: AppealListItem[] = [listItem()]) => {
    http.expectOne(`${environment.apiUrl}/evaluations/periods`).flush(envelope([]));
    const calls = http.match((r) => r.url === base);
    expect(calls.length).toBe(5);
    calls[0].flush(envelope({ items, totalCount: items.length, page: 1, pageSize: 20 }));
    for (let i = 1; i < calls.length; i++) {
      calls[i].flush(envelope({ items: [], totalCount: items.length, page: 1, pageSize: 1 }));
    }
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [MyAppealsComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    })
      .overrideComponent(MyAppealsComponent, {
        remove: { imports: [HeaderComponent, SidebarComponent] },
        add: { imports: [HeaderStub, SidebarStub] },
      })
      .compileComponents();
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(I18nService).setLanguage('vi');
  });

  afterEach(() => http.verify());

  it('renders appeal type badge, status badge, and switches VI/EN', () => {
    const fixture = TestBed.createComponent(MyAppealsComponent);
    fixture.detectChanges();
    flushLoad([
      listItem(),
      listItem({
        id: 'b2b2c3d4-0000-0000-0000-000000000002',
        appealType: 'RISK_EVENT',
        workId: null,
        workCode: null,
        workTitle: null,
        riskEventId: 'r1',
        riskEventCode: 'RE-01',
        riskEventType: 'COMPLIANCE',
        status: 'FORWARDED_TO_QA',
      }),
    ]);
    fixture.detectChanges();

    const text: string = fixture.nativeElement.textContent;
    expect(text).toContain('Khiếu nại của tôi');
    expect(text).toContain('WK-1018 · Mở thẻ tín dụng');
    expect(text).toContain('RE-01 · COMPLIANCE');
    expect(text).toContain('Đã chuyển Kiểm soát CL');

    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('My appeals');
    expect(fixture.nativeElement.textContent).toContain('Forwarded to QA');
  });

  it('navigates to /appeals/detail on row click', () => {
    const router = TestBed.inject(Router);
    const navSpy = spyOn(router, 'navigate').and.resolveTo(true);
    const fixture = TestBed.createComponent(MyAppealsComponent);
    fixture.detectChanges();
    const row = listItem();
    flushLoad([row]);
    fixture.detectChanges();

    fixture.nativeElement.querySelector('tbody tr').click();
    expect(navSpy).toHaveBeenCalledWith(['/appeals/detail'], { state: { appealId: row.id } });
  });

  it('labels an appeal decided after the period locked, and only that one', () => {
    const fixture = TestBed.createComponent(MyAppealsComponent);
    fixture.detectChanges();
    flushLoad([listItem({ isPostLockException: true })]);
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Ngoại lệ sau khóa kỳ');
  });

  it('shows no post-lock label on an ordinary appeal', () => {
    const fixture = TestBed.createComponent(MyAppealsComponent);
    fixture.detectChanges();
    flushLoad([listItem()]);
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).not.toContain('Ngoại lệ sau khóa kỳ');
  });
});
