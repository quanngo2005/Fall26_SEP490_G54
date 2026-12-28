import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { I18nService } from '../../core/i18n/i18n.service';
import { OPEN_WORK_STATUSES, WorkListItem } from '../../core/work.models';
import { WorkTypeOpenWorksSectionComponent } from './work-type-open-works-section.component';

const makeWork = (id: string, over: Partial<WorkListItem> = {}): WorkListItem => ({
  id,
  code: `CV-${id}`,
  title: `Công việc ${id}`,
  workTypeId: 'w1',
  workTypeName: 'Giải ngân',
  businessCampaignId: null,
  assigneeEmployeeId: 'e1',
  assigneeEmployeeCode: 'NV001',
  assigneeEmployeeName: 'Nguyễn Văn A',
  departmentId: 'd1',
  departmentCode: 'KD',
  departmentName: 'Kinh doanh',
  priority: 'Medium',
  status: 'IN_PROGRESS',
  plannedStartDate: '2026-12-01',
  plannedEndDate: '2026-12-30',
  updatedAt: '2026-12-20T09:00:00+07:00',
  ...over,
});

describe('WorkTypeOpenWorksSectionComponent', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<WorkTypeOpenWorksSectionComponent>;
  const worksUrl = `${environment.apiUrl}/works`;
  const root = () => fixture.nativeElement as HTMLElement;

  function setup(workTypeId = 'w1', openCount: number | null = 0) {
    TestBed.configureTestingModule({
      imports: [WorkTypeOpenWorksSectionComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    TestBed.inject(I18nService).setLanguage('vi');
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(WorkTypeOpenWorksSectionComponent);
    fixture.componentRef.setInput('workTypeId', workTypeId);
    fixture.componentRef.setInput('openCount', openCount);
    fixture.detectChanges();
  }

  it('skips HTTP and renders empty state when openCount is 0 or null', () => {
    setup('w1', 0);
    http.expectNone((r) => r.url === worksUrl);
    expect(root().textContent).toContain('Không có việc đang mở nào thuộc loại việc này.');

    fixture.componentRef.setInput('openCount', null);
    fixture.detectChanges();
    http.expectNone((r) => r.url === worksUrl);
    expect(root().textContent).toContain('Không có việc đang mở nào thuộc loại việc này.');
  });

  it('loads the first 5 open works and appends page 2 on load more', () => {
    setup('w1', 6);
    const req1 = http.expectOne((r) => r.url === worksUrl);
    expect(req1.request.params.get('workTypeId')).toBe('w1');
    expect(req1.request.params.get('status')).toBe(OPEN_WORK_STATUSES.join(','));
    expect(req1.request.params.get('page')).toBe('1');
    expect(req1.request.params.get('pageSize')).toBe('5');
    req1.flush({
      success: true,
      data: {
        items: [
          makeWork('1', { status: 'OVERDUE' }),
          makeWork('2', { assigneeEmployeeName: null, plannedEndDate: null }),
          makeWork('3'),
          makeWork('4'),
          makeWork('5'),
        ],
        totalCount: 6,
        page: 1,
        pageSize: 5,
      },
    });
    fixture.detectChanges();

    expect(root().querySelectorAll('.open-work-card').length).toBe(5);
    expect(root().textContent).toContain('CV-1');
    expect(root().textContent).toContain('Nguyễn Văn A');
    expect(root().textContent).toContain('Chưa phân công');
    expect(root().querySelector('.ow-due.is-overdue')).not.toBeNull();
    const moreBtn = root().querySelector<HTMLButtonElement>('.ow-more-btn')!;
    expect(moreBtn.textContent?.trim()).toBe('Xem thêm (còn 1)');

    moreBtn.click();
    const req2 = http.expectOne((r) => r.url === worksUrl);
    expect(req2.request.params.get('page')).toBe('2');
    req2.flush({
      success: true,
      data: {
        items: [makeWork('6')],
        totalCount: 6,
        page: 2,
        pageSize: 5,
      },
    });
    fixture.detectChanges();

    expect(root().querySelectorAll('.open-work-card').length).toBe(6);
    expect(root().querySelector('.ow-more-btn')).toBeNull();
    http.verify();
  });

  it('shows error state and retries loading page 1', () => {
    setup('w1', 2);
    http
      .expectOne((r) => r.url === worksUrl)
      .flush({}, { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();
    expect(root().querySelector('.ow-error')).not.toBeNull();

    root().querySelector<HTMLButtonElement>('.ow-retry')?.click();
    const retryReq = http.expectOne((r) => r.url === worksUrl);
    retryReq.flush({
      success: true,
      data: {
        items: [makeWork('1')],
        totalCount: 1,
        page: 1,
        pageSize: 5,
      },
    });
    fixture.detectChanges();
    expect(root().querySelectorAll('.open-work-card').length).toBe(1);
    http.verify();
  });

  it('switches labels live between Vietnamese and English', () => {
    setup('w1', 0);
    expect(root().textContent).toContain('Việc đang mở (0)');
    expect(root().textContent).toContain('Không có việc đang mở nào thuộc loại việc này.');

    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();
    expect(root().textContent).toContain('Open work (0)');
    expect(root().textContent).toContain('No open works under this work type.');
  });
});
