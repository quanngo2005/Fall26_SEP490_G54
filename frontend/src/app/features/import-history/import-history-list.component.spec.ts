import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component, signal } from '@angular/core';
import { provideRouter } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { RouteStateService } from '../../core/route-state.service';
import { FakeRouteState } from '../../core/route-state.testing';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { environment } from '../../../environments/environment';
import { I18nService } from '../../core/i18n/i18n.service';
import { ImportBatchSummary } from '../../core/import-history.models';
import { ImportHistoryListComponent } from './import-history-list.component';

const batch = (id: string, fileName: string, errorRows: number): ImportBatchSummary => ({
  id,
  fileName,
  status: 'COMPLETED',
  totalRows: 100,
  importedRows: 100 - errorRows,
  duplicateRows: 0,
  errorRows,
  errors: null,
  importedAt: '2026-11-04T10:00:00Z',
  importedBy: 'u1',
  dataCompleteThrough: null,
  coveredDepartmentId: null,
});

describe('ImportHistoryListComponent', () => {
  let http: HttpTestingController;
  const base = environment.apiUrl;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [ImportHistoryListComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(I18nService).setLanguage('vi');
  });

  afterEach(() => http.verify());

  function flush(data: unknown): void {
    http
      .expectOne((r) => r.url === `${base}/transaction-imports`)
      .flush({
        success: true,
        status: 200,
        data,
      });
  }

  it('loads page 1 on init and renders rows', () => {
    const fixture = TestBed.createComponent(ImportHistoryListComponent);
    fixture.detectChanges();
    flush({
      items: [batch('11111111-aaaa-bbbb-cccc-000000000001', 'tx-oct.xlsx', 0)],
      totalCount: 1,
      page: 1,
      pageSize: 20,
    });
    fixture.detectChanges();

    const el: HTMLElement = fixture.nativeElement;
    const rows = el.querySelectorAll('tbody tr');
    expect(rows.length).toBe(1);
    expect(rows[0].textContent).toContain('tx-oct.xlsx');
    expect(rows[0].textContent).toContain('100');
  });

  it('shows the error count in red when errorRows > 0 and not when it is 0', () => {
    const fixture = TestBed.createComponent(ImportHistoryListComponent);
    fixture.detectChanges();
    flush({
      items: [
        batch('11111111-aaaa-bbbb-cccc-000000000001', 'with-errors.xlsx', 3),
        batch('22222222-aaaa-bbbb-cccc-000000000002', 'clean.xlsx', 0),
      ],
      totalCount: 2,
      page: 1,
      pageSize: 20,
    });
    fixture.detectChanges();

    const el: HTMLElement = fixture.nativeElement;
    const rows = el.querySelectorAll('tbody tr');
    expect(rows[0].querySelector('.error-count')).toBeTruthy();
    expect(rows[1].querySelector('.error-count')).toBeFalsy();
  });

  it('opens the batch drawer from a row, keeps the row highlighted and closes it', () => {
    const fixture = TestBed.createComponent(ImportHistoryListComponent);
    fixture.detectChanges();
    flush({ items: [batch('b1', 'tx-oct.xlsx', 2)], totalCount: 1, page: 1, pageSize: 20 });
    fixture.detectChanges();

    const el: HTMLElement = fixture.nativeElement;
    (el.querySelector('tbody tr') as HTMLElement).click();
    fixture.detectChanges();
    http.expectOne(`${base}/transaction-imports/b1`).flush({
      success: true,
      status: 200,
      data: batch('b1', 'tx-oct.xlsx', 2),
    });
    http
      .expectOne((r) => r.url === `${base}/transaction-imports/b1/errors`)
      .flush({
        success: true,
        status: 200,
        data: { items: [], totalCount: 0, page: 1, pageSize: 20 },
      });
    fixture.detectChanges();

    expect(el.querySelector('tbody tr')?.classList).toContain('is-selected');
    expect(el.querySelector('app-import-batch-drawer')).toBeTruthy();

    (el.querySelector('.drawer-close') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(el.querySelector('app-import-batch-drawer')).toBeFalsy();
  });

  it('clicking page 2 requests page 2 and updates the range text', () => {
    const fixture = TestBed.createComponent(ImportHistoryListComponent);
    fixture.detectChanges();
    flush({
      items: Array.from({ length: 20 }, (_, i) => batch(`id-${i}`, `file-${i}.xlsx`, 0)),
      totalCount: 48,
      page: 1,
      pageSize: 20,
    });
    fixture.detectChanges();

    const el: HTMLElement = fixture.nativeElement;
    const pageButtons = Array.from(el.querySelectorAll<HTMLButtonElement>('.ui-page-btn'));
    const pageTwo = pageButtons.find((b) => b.textContent?.trim() === '2')!;
    pageTwo.click();

    const req = http.expectOne((r) => r.url === `${base}/transaction-imports`);
    expect(req.request.params.get('page')).toBe('2');
    expect(req.request.params.get('pageSize')).toBe('20');
    req.flush({
      success: true,
      status: 200,
      data: {
        items: Array.from({ length: 20 }, (_, i) => batch(`id2-${i}`, `file2-${i}.xlsx`, 0)),
        totalCount: 48,
        page: 2,
        pageSize: 20,
      },
    });
    fixture.detectChanges();

    expect(el.querySelector('.ui-pagination-range')?.textContent).toContain('21');
    expect(el.querySelector('.ui-pagination-range')?.textContent).toContain('40');
  });

  it('shows the empty state when the result has no items', () => {
    const fixture = TestBed.createComponent(ImportHistoryListComponent);
    fixture.detectChanges();
    flush({ items: [], totalCount: 0, page: 1, pageSize: 20 });
    fixture.detectChanges();

    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelector('.empty')).toBeTruthy();
  });

  it('shows the failed state on API error and retries on click', () => {
    const fixture = TestBed.createComponent(ImportHistoryListComponent);
    fixture.detectChanges();
    http
      .expectOne((r) => r.url === `${base}/transaction-imports`)
      .flush({ success: false, status: 500, data: null }, { status: 500, statusText: 'Error' });
    fixture.detectChanges();

    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelector('.state-error')).toBeTruthy();

    (el.querySelector('.state-error button') as HTMLButtonElement).click();
    flush({ items: [], totalCount: 0, page: 1, pageSize: 20 });
    fixture.detectChanges();

    expect(el.querySelector('.state-error')).toBeFalsy();
    expect(el.querySelector('.empty')).toBeTruthy();
  });
});

@Component({ selector: 'app-header', template: '' })
class HeaderStub {}
@Component({ selector: 'app-sidebar', template: '' })
class SidebarStub {}

describe('ImportHistoryListComponent with service ratings', () => {
  let http: HttpTestingController;
  const base = environment.apiUrl;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [ImportHistoryListComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        {
          provide: AuthService,
          useValue: {
            currentUser: signal({ id: 'u1', permissions: ['service_rating_import:manage'] }),
          },
        },
        {
          provide: RouteStateService,
          useValue: new FakeRouteState({ importFileType: 'SERVICE_RATING', importBatchId: 'r1' }),
        },
      ],
    }).overrideComponent(ImportHistoryListComponent, {
      remove: { imports: [HeaderComponent, SidebarComponent] },
      add: { imports: [HeaderStub, SidebarStub] },
    });
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(I18nService).setLanguage('vi');
  });

  afterEach(() => http.verify());

  it('opens the service rating history and the batch given in the navigation state', () => {
    const fixture = TestBed.createComponent(ImportHistoryListComponent);
    fixture.detectChanges();
    const page = {
      items: [batch('r1', '07_Danh_gia.xlsx', 1)],
      totalCount: 1,
      page: 1,
      pageSize: 20,
    };
    http
      .expectOne((r) => r.url === `${base}/service-rating-imports`)
      .flush({ success: true, status: 200, data: page });
    http
      .expectOne(`${base}/service-rating-imports/r1`)
      .flush({ success: true, status: 200, data: batch('r1', '07_Danh_gia.xlsx', 1) });
    http
      .expectOne((r) => r.url === `${base}/service-rating-imports/r1/errors`)
      .flush({ success: true, status: 200, data: { ...page, items: [], totalCount: 0 } });
    fixture.detectChanges();

    const row = (fixture.nativeElement as HTMLElement).querySelector('tbody tr')!;
    expect(row.textContent).toContain('Đánh giá dịch vụ');
    expect(row.classList).toContain('is-selected');
  });
});
