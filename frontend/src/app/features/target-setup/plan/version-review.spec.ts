import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, fakeAsync, flush, TestBed } from '@angular/core/testing';
import { of, Subject, throwError } from 'rxjs';
import { I18nService } from '../../../core/i18n/i18n.service';
import {
  PlanHistory,
  PlanKpi,
  PlanValue,
  PlanVersionDetail,
  VersionKpi,
  VersionRow,
  YearPlan,
} from '../../../core/target-plan.models';
import { TargetOverviewService } from '../../../core/target-overview.service';
import { TargetPlanService } from '../../../core/target-plan.service';
import { PlanVersionReviewComponent } from './plan-version-review.component';
import { TargetPlanStore } from './target-plan.store';
import { openDocument, VersionDocumentComponent } from './version-document.component';
import { reasonText } from './version-reason';
import { changedPeriods, periodCode } from './version-sheet';

const pv = (value: number): PlanValue => ({ value, source: 'USER' });
const sum = (values: readonly number[]) => values.reduce((a, b) => a + b, 0);

/** `year` targets split evenly, with `done` reached in each of the first 10 months and half of it in November. */
const owner = (year: number, done: number) => {
  const actualMonths = Array.from({ length: 12 }, (_, i) =>
    i < 10 ? done : i === 10 ? done / 2 : null,
  );
  const quarter = (q: number) => sum(actualMonths.slice(q * 3, q * 3 + 3).map((v) => v ?? 0));
  const progress: PlanHistory = {
    year: 2026,
    target: year,
    actual: sum(actualMonths.map((v) => v ?? 0)),
    actualQuarters: [0, 1, 2, 3].map(quarter),
    targetQuarters: [0, 1, 2, 3].map(() => year / 4),
    actualMonths,
  };
  return {
    year: pv(year),
    quarters: [0, 1, 2, 3].map(() => pv(year / 4)),
    months: Array.from({ length: 12 }, () => pv(year / 12)),
    history: [],
    progress,
  };
};

const kpi = (kpiId: string, name: string): PlanKpi => ({
  kpiId,
  code: `KPI_${kpiId}`,
  name,
  unit: 'tài khoản',
  aggregationType: 'SUM',
  direction: 'HIGHER_BETTER',
  groupCode: 'G',
  groupName: 'Kinh doanh',
  branchYearId: 'by',
  status: 'ACTIVE',
  ...owner(1200, 96),
  departments: [
    { departmentId: 'd1', eligible: true, headcount: 12, deptYearId: 'y1', ...owner(720, 60) },
    { departmentId: 'd2', eligible: true, headcount: 5, deptYearId: 'y2', ...owner(480, 36) },
  ],
});

const plan: YearPlan = {
  branchId: 'b',
  branchCode: 'CN',
  year: 2026,
  hasYearPeriod: true,
  status: 'ACTIVE',
  historyYears: [],
  departments: [
    { id: 'd1', code: 'P1', name: 'Phòng Một' },
    { id: 'd2', code: 'P2', name: 'Phòng Hai' },
  ],
  kpis: [kpi('A', 'Tài khoản mở mới'), kpi('B', 'Thẻ ghi nợ')],
  catalog: [],
};

/** The numbers in effect with `moves` added to months (0-11). */
function versionRow(
  departmentId: string | null,
  year: number,
  moves: Record<number, number> = {},
): VersionRow {
  const months = Array.from({ length: 12 }, (_, i) => year / 12 + (moves[i] ?? 0));
  const value = (v: number, applied: number) => ({ value: v, applied, editable: true });
  return {
    departmentId,
    year: value(sum(months), year),
    quarters: [0, 1, 2, 3].map((q) => value(sum(months.slice(q * 3, q * 3 + 3)), year / 4)),
    months: months.map((m) => value(m, year / 12)),
  };
}

const versionKpi = (id: string, first = {}, second = {}): VersionKpi => {
  const both = Object.fromEntries(
    Array.from({ length: 12 }, (_, i) => [
      i,
      ((first as Record<number, number>)[i] ?? 0) + ((second as Record<number, number>)[i] ?? 0),
    ]),
  );
  return {
    kpiId: id,
    code: `KPI_${id}`,
    name: id === 'A' ? 'Tài khoản mở mới' : 'Thẻ ghi nợ',
    unit: 'tài khoản',
    aggregationType: 'SUM',
    branch: versionRow(null, 1200, both),
    departments: [versionRow('d1', 720, first), versionRow('d2', 480, second)],
  };
};

function version(overrides: Partial<PlanVersionDetail> = {}): PlanVersionDetail {
  return {
    id: 'v2',
    number: 2,
    name: 'Cân đối quý 4',
    status: 'DRAFT',
    kind: 'DEPARTMENTS',
    reasons: ['STAFFING', 'MARKET', 'CORRECTION', 'OTHER'],
    reasonType: null,
    reason: null,
    document: null,
    branchId: 'b',
    year: 2026,
    branchYearId: 'by',
    periods: [],
    kpis: [versionKpi('A', { 11: 8 }, { 11: -8 }), versionKpi('B')],
    departments: [
      {
        departmentId: 'd1',
        name: 'Phòng Một',
        changed: true,
        hasEmployeeTargets: true,
        status: 'WAITING_DM',
      },
      {
        departmentId: 'd2',
        name: 'Phòng Hai',
        changed: true,
        hasEmployeeTargets: true,
        status: 'WAITING_DM',
      },
    ],
    ...overrides,
  };
}

/** The texts of an element one after the other; the layout puts the gaps between them. */
function plain(e: Element | null | undefined): string | undefined {
  if (!e) {
    return undefined;
  }
  const walker = document.createTreeWalker(e, NodeFilter.SHOW_TEXT);
  const texts: string[] = [];
  while (walker.nextNode()) {
    texts.push(walker.currentNode.textContent!.replace(/\s+/g, ' ').trim());
  }
  return texts.filter(Boolean).join(' ');
}

describe('PlanVersionReviewComponent', () => {
  let api: jasmine.SpyObj<TargetPlanService>;
  let overview: jasmine.SpyObj<TargetOverviewService>;
  let store: TargetPlanStore;
  let fixture: ComponentFixture<PlanVersionReviewComponent>;
  let page: HTMLElement;

  function create(detail: PlanVersionDetail): void {
    // room for the charts
    spyOnProperty(window, 'innerWidth').and.returnValue(1700);
    jasmine
      .clock()
      .install()
      .mockDate(new Date(2026, 10, 16));
    api = jasmine.createSpyObj<TargetPlanService>('TargetPlanService', [
      'versionImpact',
      'applyVersion',
      'saveVersionDocument',
      'deleteVersionDocument',
      'versionDocument',
    ]);
    api.versionImpact.and.returnValue(
      of({
        departments: [],
        employees: ['e1', 'e2', 'e1'].map((employeeId) => ({ employeeId })),
      }) as never,
    );
    overview = jasmine.createSpyObj<TargetOverviewService>('TargetOverviewService', [
      'remindDepartmentManager',
    ]);
    TestBed.configureTestingModule({
      providers: [
        TargetPlanStore,
        { provide: TargetPlanService, useValue: api },
        { provide: TargetOverviewService, useValue: overview },
      ],
    });
    TestBed.inject(I18nService).setLanguage('vi');
    store = TestBed.inject(TargetPlanStore);
    store.branchId.set('b');
    store.setPlan(plan);
    store.openPlanVersion(detail);
    fixture = TestBed.createComponent(PlanVersionReviewComponent);
    fixture.detectChanges();
    page = fixture.nativeElement as HTMLElement;
  }

  afterEach(() => jasmine.clock().uninstall());

  const cards = () => [...page.querySelectorAll('.cards > div')].map(plain);
  const cells = (name: string) =>
    [...page.querySelectorAll('tbody tr')]
      .filter((r) => plain(r)?.includes(name))
      .map((r) => [...r.querySelectorAll('td')].map(plain))[0];
  const click = (selector: string, text = '') => {
    [...page.querySelectorAll<HTMLElement>(selector)]
      .find((e) => plain(e)?.includes(text))!
      .click();
    fixture.detectChanges();
  };

  it('shows what moves between the departments and what it does to their year', () => {
    create(version());

    expect(cards()).toEqual([
      'Chỉ tiêu chi nhánh quý 4 300 tài khoản Giữ nguyên',
      'Thực đạt quý 4 144 / 300',
      'Trưởng phòng phải xác nhận 2/2 phòng',
      'Nhân viên đổi chỉ tiêu 2 nhân viên',
    ]);
    expect(page.textContent).toContain('Cân đối giữa các phòng');
    expect(page.textContent).toContain('1 KPI đổi');
    // unit, actual, now, new, change | actual, forecast, target, bars, rate | manager
    const [, actual, now, next, diff, , forecast, target, , rate, manager] = cells('Phòng Một')!;
    expect([actual, now, next, diff]).toEqual(['90', '180', '188', '+8']);
    expect(target).toBe('720 → 728');
    // the forecast is what can be reached today: it does not grow with the target
    expect(forecast).toBe('718');
    expect(rate).toBe('99,7% → 98,6%');
    expect(manager).toBe('Phải xác nhận');
    expect(cells('Phòng Hai')![4]).toBe('−8');
    expect(cells('Thẻ ghi nợ')).toBeUndefined();
  });

  it('marks a new branch number and leaves out who keeps the same', () => {
    create(
      version({
        kind: 'BRANCH',
        reasons: ['DOCUMENT', 'CORRECTION'],
        kpis: [versionKpi('A', { 11: -20 })],
        departments: version().departments.map((d, i) =>
          i ? { ...d, changed: false, status: 'UNCHANGED' as const } : d,
        ),
      }),
    );
    expect(cards()[0]).toBe('Chỉ tiêu chi nhánh quý 4 300 → 280 tài khoản Thay đổi');
    expect(cards()[2]).toContain('1/2 phòng');
    expect(page.textContent).toContain('Chỉ tiêu chi nhánh thay đổi');
    expect(cells('Phòng Hai')!.at(-1)).toBe('—');
    expect([...page.querySelectorAll('[role="radio"]')].map(plain)).toEqual([
      'Theo văn bản ban hành',
      'Sửa sai sót',
    ]);
  });

  it('has a tab per changed period and tells the KPI the numbers are about', () => {
    const detail = version({
      kind: 'PERIODS',
      kpis: [versionKpi('A', { 8: -6, 11: 6 }), versionKpi('B', { 9: -3, 10: 3, 11: 5 })],
    });
    expect(changedPeriods(detail).map(periodCode)).toEqual(['Q3', 'Q4']);
    create(detail);
    expect(page.textContent).toContain('Phân bổ lại giữa các kỳ');
    expect(cells('KPI_B')).toBeUndefined();
    click('.segments button', 'Quý 4');
    expect(cells('KPI_B')![3]).toBe('305');
    expect(cards()[0]).toContain('Tài khoản mở mới');
    // the KPI touched last is the one at the top
    click('[aria-label="KPI_B"]');
    expect(page.querySelectorAll('tbody tr').length).toBe(4);
    expect(cards()[0]).toContain('Thẻ ghi nợ');
  });

  it('names the months where a quarter keeps its number, and the year where nothing below moves', () => {
    const months = version({ kpis: [versionKpi('A', { 6: 4, 7: -4 })] });
    expect(changedPeriods(months).map(periodCode)).toEqual(['M7', 'M8']);
    const year = versionKpi('A');
    const level = { ...year.branch, year: { value: 5, applied: 4, editable: true } };
    expect(changedPeriods(version({ kpis: [{ ...year, branch: level }] })).map(periodCode)).toEqual(
      ['YEAR'],
    );
  });

  it('sends the version with its reason and document', fakeAsync(() => {
    create(version());
    fixture.componentInstance.apply();
    fixture.detectChanges();
    expect(plain(page.querySelector('.message'))).toBe(
      'Chọn lý do và nhập nội dung trước khi áp dụng.',
    );
    expect(api.applyVersion).not.toHaveBeenCalled();

    click('[role="radio"]', 'Thay đổi nhân sự');
    const type = (selector: string, value: string, event = 'input') => {
      const field = page.querySelector<HTMLInputElement>(selector)!;
      field.value = value;
      field.dispatchEvent(new Event(event));
      fixture.detectChanges();
    };
    type('.note input', ' Phòng Hai giảm 1 nhân viên ');
    type('app-version-document input[type="text"]', ' 1287/QĐ ');
    type('app-version-document input[type="date"]', '2026-11-12', 'change');
    let sent: PlanVersionDetail | undefined;
    fixture.componentInstance.applied.subscribe((v) => (sent = v));
    const answer = new Subject<PlanVersionDetail>();
    api.applyVersion.and.returnValue(answer);
    fixture.componentInstance.apply();
    expect(fixture.componentInstance.busy()).toBeTrue();
    expect(api.applyVersion).toHaveBeenCalledOnceWith('v2', {
      reasonType: 'STAFFING',
      reason: 'Phòng Hai giảm 1 nhân viên',
      documentNumber: '1287/QĐ',
      documentDate: '2026-11-12',
    });
    answer.next(version({ status: 'PENDING_DM' }));
    expect(sent?.status).toBe('PENDING_DM');
    expect(store.message()?.text).toContain('Chờ trưởng phòng xác nhận');

    api.applyVersion.and.returnValue(
      throwError(() => new HttpErrorResponse({ status: 400, error: { message: 'Sai ngày' } })),
    );
    fixture.componentInstance.apply();
    fixture.detectChanges();
    expect(plain(page.querySelector('.message'))).toBe('Sai ngày');
    expect(fixture.componentInstance.busy()).toBeFalse();
    flush();
  }));

  it('keeps the file with the draft and takes it away again', () => {
    create(version());
    click('[aria-label="KPI_A"]');
    const file = new File(['x'], 'QD.pdf', { type: 'application/pdf' });
    const stored = { number: null, date: null, fileName: 'QD.pdf', fileSize: 1_258_291 };
    api.saveVersionDocument.and.returnValue(of(version({ document: stored })));
    const drop = new DragEvent('drop', { dataTransfer: new DataTransfer(), cancelable: true });
    drop.dataTransfer!.items.add(file);
    page.querySelector('.drop')!.dispatchEvent(drop);
    fixture.detectChanges();
    expect(api.saveVersionDocument).toHaveBeenCalledOnceWith('v2', file);
    expect(plain(page.querySelector('.stored'))).toBe('QD.pdf 1,2 MB');
    // the rows stay as they were left
    expect(page.querySelectorAll('tbody tr').length).toBe(1);

    api.versionDocument.and.returnValue(throwError(() => new Error('down')));
    click('[title="Xem file"]');
    expect(plain(page.querySelector('.message'))).toBe('Không mở được file.');
    api.deleteVersionDocument.and.returnValue(of(version()));
    click('[title="Xoá file"]');
    expect(api.deleteVersionDocument).toHaveBeenCalledOnceWith('v2');
    expect(page.querySelector('.drop')).not.toBeNull();
  });

  it('shows who has confirmed a version that was sent and reminds the others', fakeAsync(() => {
    const [first, second] = version().departments;
    create(
      version({
        status: 'PENDING_DM',
        reasonType: 'STAFFING',
        reason: 'Giảm 1 nhân viên',
        departments: [{ ...first, status: 'CONFIRMED' }, second],
      }),
    );
    expect(cards()[2]).toBe('Trưởng phòng đã xác nhận 1/2 phòng');
    expect(cells('Phòng Một')!.at(-1)).toBe('Đã xác nhận');
    expect(plain(page.querySelector('.box p'))).toBe('Thay đổi nhân sự Giảm 1 nhân viên');
    expect(page.querySelector('app-version-document')).toBeNull();

    overview.remindDepartmentManager.and.returnValue(of({ departmentId: 'd2', sentAt: '' }));
    click('[aria-label="Nhắc Phòng Hai"]');
    expect(overview.remindDepartmentManager).toHaveBeenCalledOnceWith('by', 'd2');
    expect(store.message()?.text).toContain('Đã gửi nhắc');
    flush();
  }));

  it('says when nothing changes yet', () => {
    create(version({ kind: null, reasons: [], kpis: [versionKpi('A')] }));
    expect(fixture.componentInstance.hasChanges()).toBeFalse();
    expect(plain(page)).toBe('Chưa có thay đổi nào so với kế hoạch đang áp dụng.');
    expect(api.versionImpact).not.toHaveBeenCalled();
  });
});

describe('VersionDocumentComponent', () => {
  it('takes one file at a time and none while it is busy', () => {
    const fixture = TestBed.createComponent(VersionDocumentComponent);
    fixture.componentRef.setInput('document', null);
    fixture.componentRef.setInput('editable', true);
    fixture.detectChanges();
    const picked: string[] = [];
    fixture.componentInstance.fileChosen.subscribe((f) => picked.push(f.name));
    const field = (fixture.nativeElement as HTMLElement).querySelector<HTMLInputElement>(
      'input[type="file"]',
    )!;
    const files = new DataTransfer();
    files.items.add(new File(['x'], 'a.docx'));
    field.files = files.files;
    field.dispatchEvent(new Event('change'));
    expect(field.value).toBe('');
    fixture.componentRef.setInput('busy', true);
    fixture.detectChanges();
    field.files = files.files;
    field.dispatchEvent(new Event('change'));
    expect(picked).toEqual(['a.docx']);

    const zone = (fixture.nativeElement as HTMLElement).querySelector('.drop')!;
    zone.dispatchEvent(new DragEvent('dragover'));
    fixture.detectChanges();
    expect(zone.classList).toContain('over');
    zone.dispatchEvent(new DragEvent('dragleave'));
    fixture.detectChanges();
    expect(zone.classList).not.toContain('over');
  });

  it('downloads an Office file under its own name instead of opening it', () => {
    const open = spyOn(window, 'open');
    let name = '';
    spyOn(HTMLAnchorElement.prototype, 'click').and.callFake(function (this: HTMLAnchorElement) {
      name = this.download;
    });
    openDocument(new Blob(['x'], { type: 'application/msword' }), 'QD.doc');
    expect(name).toBe('QD.doc');
    openDocument(new Blob(['x'], { type: 'image/png' }), 'QD.png');
    expect(open).toHaveBeenCalledTimes(1);
  });

  it('writes the reason of an older version without a type', () => {
    const names = { DOCUMENT: 'Văn bản', STAFFING: '', MARKET: '', CORRECTION: '', OTHER: '' };
    expect(reasonText({ reasonType: null, reason: 'Dời Q4' }, names)).toBe('Dời Q4');
    expect(reasonText({ reasonType: 'DOCUMENT', reason: 'Dời' }, names)).toBe('Văn bản · Dời');
  });
});
