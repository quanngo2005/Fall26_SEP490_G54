import { ComponentFixture, TestBed } from '@angular/core/testing';
import { EmployeeImportPreview, EmployeeImportRow } from '../../core/employee-import.service';
import { I18nService } from '../../core/i18n/i18n.service';
import { EmployeePreviewComponent, SHOWN_EMPLOYEES } from './employee-preview.component';

const row = (n: number, more: Partial<EmployeeImportRow> = {}): EmployeeImportRow => ({
  rowNumber: n,
  action: 'UPDATE',
  data: {
    'Mã NV*': `NV${n}`,
    'Họ tên*': `Nhân viên ${n}`,
    'Tên phòng ban*': 'PGD Hàng Đậu',
    'Vị trí*': 'SALES_OFFICER',
    'Trạng thái*': 'active',
  },
  errors: [],
  ...more,
});
const moving = (n: number, kpiCount: number, managerName: string | null = 'Trần Minh Đức') =>
  row(n, {
    transfer: {
      fromDepartment: 'PGD Hàng Đậu',
      toDepartment: 'PGD Cổ Linh',
      effectiveFrom: '2026-12-01',
      kpiCount,
      managerName,
    },
  });
const file = (rows: EmployeeImportRow[]): EmployeeImportPreview => {
  const of = (action: string) => rows.filter((r) => r.action === action).length;
  return {
    fileName: '02_Nhan_su_To_chuc.xlsx',
    summary: {
      totalRows: rows.length,
      valid: rows.length - of('INVALID'),
      invalid: of('INVALID'),
      create: of('CREATE'),
      update: of('UPDATE'),
    },
    rows,
  };
};

describe('EmployeePreviewComponent', () => {
  let fixture: ComponentFixture<EmployeePreviewComponent>;
  let page: HTMLElement;
  const text = (selector: string) =>
    Array.from(page.querySelectorAll(selector)).map((e) =>
      e.textContent!.replace(/\s+/g, ' ').trim(),
    );
  const button = (label: string) =>
    Array.from(page.querySelectorAll('button')).find((b) => b.textContent!.includes(label))!;

  function create(preview: EmployeeImportPreview): void {
    TestBed.inject(I18nService).setLanguage('vi');
    fixture = TestBed.createComponent(EmployeePreviewComponent);
    fixture.componentRef.setInput('preview', preview);
    fixture.detectChanges();
    page = fixture.nativeElement as HTMLElement;
  }

  // the language is kept in the browser, also for the next test
  afterEach(() => TestBed.inject(I18nService).setLanguage('vi'));

  it('shows who changes departments, and what their manager has to hand over', () => {
    create(file([moving(1, 12), moving(2, 0), moving(3, 2, null), row(4, { action: 'CREATE' })]));

    expect(text('.file li')).toEqual(['Tạo mới 1', 'Cập nhật 0', 'Chuyển phòng 3', 'Lỗi 0']);
    expect(text('[data-block=moving] h2')).toEqual(['Chuyển phòng 3 nhân viên, từ 01/12/2026']);
    const rows = Array.from(page.querySelectorAll('[data-block=moving] tbody tr')).map((r) =>
      Array.from(r.querySelectorAll('td')).map((c) => c.textContent!.replace(/\s+/g, ' ').trim()),
    );
    expect(rows[0].slice(1)).toEqual([
      'PGD Hàng Đậu',
      'PGD Cổ Linh',
      '01/12/2026',
      '12 KPI',
      'Trần Minh Đức',
    ]);
    expect(rows[1].slice(4)).toEqual(['Không có', '—']);
    expect(rows[2].slice(4)).toEqual(['2 KPI', '—']);
    expect(text('[data-block=others] h2')).toEqual(['Nhân viên khác 1 dòng']);
    expect(text('[data-block=others] tbody td').slice(1)).toEqual([
      'PGD Hàng Đậu',
      'Chuyên viên bán hàng',
      'Đang làm việc',
      'Tạo mới',
    ]);
  });

  it('gives the boxes of a column one width and one edge', () => {
    create(file([moving(1, 12), moving(2, 0), row(3), row(4, { action: 'CREATE' })]));
    for (const block of ['moving', 'others']) {
      const boxes = Array.from(page.querySelectorAll(`[data-block=${block}] td .box`)).map((b) => {
        const { left, right } = b.getBoundingClientRect();
        return [Math.round(left), Math.round(right)];
      });
      expect(boxes[0]).toEqual(boxes[1]);
    }
  });

  it('lists a few of the others first, and the rows that fail apart', () => {
    const errors = [{ column: 'Email*', code: 'DATA_IMPORT_DUPLICATE', message: 'Email đã dùng' }];
    create(
      file([
        ...Array.from({ length: SHOWN_EMPLOYEES + 2 }, (_, i) => row(i + 1)),
        row(90, { action: 'INVALID', errors }),
      ]),
    );

    expect(page.querySelectorAll('[data-block=others] tbody tr').length).toBe(SHOWN_EMPLOYEES);
    expect(page.querySelector('[data-block=moving]')).toBeNull();
    button('Xem 2 dòng khác').click();
    fixture.detectChanges();
    expect(page.querySelectorAll('[data-block=others] tbody tr').length).toBe(SHOWN_EMPLOYEES + 2);
    expect(text('[data-block=failed] .error')).toEqual(['Email*: Email đã dùng']);
    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();
    expect(text('[data-block=failed] .error')[0]).not.toContain('đã dùng');
  });

  it('writes the valid rows only, and says why it was refused', () => {
    create(file([row(1)]));
    const events: string[] = [];
    fixture.componentInstance.commit.subscribe(() => events.push('commit'));
    fixture.componentInstance.again.subscribe(() => events.push('again'));
    button('Nhập 1 nhân viên').click();
    button('Chọn file khác').click();
    expect(events).toEqual(['commit', 'again']);

    fixture.componentRef.setInput('failure', 'Nhân viên đã có lịch chuyển phòng.');
    fixture.componentRef.setInput('preview', file([row(1, { action: 'INVALID' })]));
    fixture.detectChanges();
    expect(text('[role=alert]')).toEqual(['Nhân viên đã có lịch chuyển phòng.']);
    expect(button('Nhập 0 nhân viên').disabled).toBeTrue();
  });
});
