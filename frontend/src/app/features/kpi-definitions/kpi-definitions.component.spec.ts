import { HttpErrorResponse } from '@angular/common/http';
import { Component, input, output, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { AuthService } from '../../core/auth.service';
import { EvaluationPeriodOption } from '../../core/evaluation.models';
import { EvaluationService } from '../../core/evaluation.service';
import { I18nService } from '../../core/i18n/i18n.service';
import { JobPositionService } from '../../core/job-position.service';
import {
  KpiDefinition,
  KpiGroupOption,
  KpiPeriodRef,
  KpiSummary,
} from '../../core/kpi-definition.models';
import { KpiDefinitionService } from '../../core/kpi-definition.service';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { BulkSubmitCandidate } from '../../core/batch-submit.models';
import { KpiDeactivateBatchModalComponent } from './kpi-deactivate-batch-modal.component';
import { KpiDecision, KpiDecisionModalComponent } from './kpi-decision-modal.component';
import { KpiDetailDrawerComponent, KpiViewerMode } from './kpi-detail-drawer.component';
import { KpiDefinitionsComponent } from './kpi-definitions.component';
import { KpiReactivateBatchModalComponent } from './kpi-reactivate-batch-modal.component';
import { KpiRejectBatchModalComponent } from './kpi-reject-batch-modal.component';
import {
  KpiFormMode,
  KpiFormModalComponent,
  KpiFormResult,
  KpiFormValues,
} from './kpi-form-modal.component';

@Component({ selector: 'app-header', standalone: true, template: '' })
class HeaderStub {}

@Component({ selector: 'app-sidebar', standalone: true, template: '' })
class SidebarStub {}

@Component({ selector: 'app-kpi-detail-drawer', standalone: true, template: '' })
class DrawerStub {
  readonly kpi = input.required<KpiDefinition>();
  readonly mode = input<KpiViewerMode>('viewer');
  readonly closed = output<void>();
  readonly decide = output<KpiDecision>();
  readonly edit = output<void>();
  readonly submitForApproval = output<void>();
  readonly toggleStatus = output<'ACTIVE' | 'INACTIVE'>();
}

@Component({ selector: 'app-kpi-form-modal', standalone: true, template: '' })
class FormStub {
  readonly mode = input.required<KpiFormMode>();
  readonly kpi = input<KpiDefinition | null>(null);
  readonly groups = input<readonly KpiGroupOption[]>([]);
  readonly positions = input<readonly unknown[]>([]);
  readonly periods = input<readonly EvaluationPeriodOption[]>([]);
  readonly products = input<readonly string[]>([]);
  readonly units = input<readonly string[]>([]);
  readonly prefill = input<Partial<KpiFormValues> | null>(null);
  readonly canSubmit = input(true);
  readonly autoApprove = input(false);
  readonly closed = output<void>();
  readonly saved = output<KpiFormResult>();
}

@Component({ selector: 'app-kpi-decision-modal', standalone: true, template: '' })
class DecisionStub {
  readonly kpi = input.required<KpiDefinition>();
  readonly initial = input<KpiDecision>('APPROVE');
  readonly closed = output<void>();
  readonly decided = output<{ decision: KpiDecision; kpi: KpiDefinition }>();
}

@Component({ selector: 'app-kpi-deactivate-batch-modal', standalone: true, template: '' })
class DeactivateModalStub {
  readonly items = input.required<readonly BulkSubmitCandidate[]>();
  readonly quarterLabel = input.required<string>();
  readonly busy = input(false);
  readonly closed = output<void>();
  readonly confirmed = output<string>();
}

@Component({ selector: 'app-kpi-reject-batch-modal', standalone: true, template: '' })
class RejectModalStub {
  readonly items = input.required<readonly BulkSubmitCandidate[]>();
  readonly busy = input(false);
  readonly closed = output<void>();
  readonly confirmed = output<string>();
}

@Component({ selector: 'app-kpi-reactivate-batch-modal', standalone: true, template: '' })
class ReactivateModalStub {
  readonly items = input.required<readonly BulkSubmitCandidate[]>();
  readonly quarterLabel = input.required<string>();
  readonly endPeriods = input.required<readonly EvaluationPeriodOption[]>();
  readonly busy = input(false);
  readonly closed = output<void>();
  readonly confirmed = output<string | null>();
}

const period = (code: string, endDate: string): KpiPeriodRef => ({
  id: code,
  code,
  name: code,
  startDate: '2026-01-01',
  endDate,
});

const item = (code: string, extra: Partial<KpiDefinition> = {}): KpiDefinition =>
  ({
    id: code,
    code,
    name: `KPI ${code}`,
    kpiGroupId: 'g1',
    kpiGroupName: 'Sales',
    unit: 'VND',
    aggregationType: 'SUM',
    direction: 'HIGHER_BETTER',
    maxAchievementPercent: null,
    status: 'ACTIVE',
    productName: null,
    creditRole: 'PROCESSOR',
    dataSource: 'TRANSACTION',
    jobPositions: [{ id: 'p1', code: 'SALES', title: 'RM Khách hàng cá nhân' }],
    effectiveFrom: period('2026-Q1', '2026-03-31'),
    effectiveTo: null,
    submittedAt: null,
    rejectReason: null,
    requestNote: null,
    ...extra,
  }) as KpiDefinition;

const SUMMARY: KpiSummary = {
  total: 24,
  draft: 1,
  pendingApproval: 2,
  rejected: 0,
  active: 18,
  inactive: 3,
  archived: 0,
};

const QUARTERS = [
  {
    id: 'q4',
    code: '2026-Q4',
    name: 'Quý 4/2026',
    periodType: 'QUARTER',
    startDate: '2026-10-01',
    endDate: '2026-12-31',
    status: 'OPEN',
    isActive: true,
  },
  {
    id: 'm10',
    code: '2026-10',
    name: 'Tháng 10',
    periodType: 'MONTH',
    startDate: '2026-10-01',
    endDate: '2026-10-31',
    status: 'OPEN',
    isActive: true,
  },
] as EvaluationPeriodOption[];

describe('KpiDefinitionsComponent', () => {
  let api: jasmine.SpyObj<KpiDefinitionService>;
  let rows: KpiDefinition[];
  const permissions = signal<string[]>([]);

  const text = (el: Element | null | undefined) =>
    (el?.textContent ?? '').replace(/\s+/g, ' ').trim();
  const root = (fixture: ComponentFixture<unknown>) => fixture.nativeElement as HTMLElement;
  const lastList = () => api.list.calls.mostRecent().args[0]!;

  async function create(
    userPermissions: string[],
  ): Promise<ComponentFixture<KpiDefinitionsComponent>> {
    permissions.set(userPermissions);
    const fixture = TestBed.createComponent(KpiDefinitionsComponent);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    return fixture;
  }

  const click = (fixture: ComponentFixture<unknown>, selector: string, index = 0) => {
    root(fixture).querySelectorAll<HTMLElement>(selector)[index]?.click();
    fixture.detectChanges();
  };

  const choose = (fixture: ComponentFixture<unknown>, selector: string, value: string) => {
    const field = root(fixture).querySelector<HTMLSelectElement | HTMLInputElement>(selector)!;
    field.value = value;
    field.dispatchEvent(new Event(field instanceof HTMLSelectElement ? 'change' : 'input'));
    fixture.detectChanges();
  };

  /** Picks an option from an `app-ui-select` identified by its trigger button id. */
  const pickSelect = (fixture: ComponentFixture<unknown>, triggerId: string, label: string) => {
    const trigger = root(fixture).querySelector<HTMLElement>(`#${triggerId}`)!;
    trigger.click();
    fixture.detectChanges();
    const host = trigger.closest('app-ui-select')!;
    const option = Array.from(host.querySelectorAll<HTMLElement>('.ui-select-option')).find((opt) =>
      text(opt).includes(label),
    )!;
    option.click();
    fixture.detectChanges();
  };

  /** Reads every option label from an `app-ui-select` without leaving the menu open. */
  const readSelectOptions = (fixture: ComponentFixture<unknown>, triggerId: string): string[] => {
    const trigger = root(fixture).querySelector<HTMLElement>(`#${triggerId}`)!;
    trigger.click();
    fixture.detectChanges();
    const host = trigger.closest('app-ui-select')!;
    const labels = Array.from(host.querySelectorAll<HTMLElement>('.ui-select-option')).map((opt) =>
      text(opt),
    );
    trigger.click();
    fixture.detectChanges();
    return labels;
  };

  /** The page size is an app-ui-select in the pagination bar: open it and choose the option at the index. */
  const pickPageSize = (fixture: ComponentFixture<unknown>, index: number) => {
    click(fixture, '.ui-size-dropdown .ui-select-trigger');
    click(fixture, '.ui-size-dropdown .ui-select-option', index);
  };

  const ADMIN = ['KPI_MANAGE'];
  const MANAGER = ['KPI_APPROVE', 'KPI_REQUEST'];

  beforeEach(async () => {
    rows = [
      item('KPI-CARD-P', { productName: 'Thẻ / E-banking', name: 'Mở thẻ – xử lý' }),
      item('KPI-CARD-R', {
        productName: 'Thẻ / E-banking',
        creditRole: 'REFERRER',
        status: 'PENDING_APPROVAL',
        submittedAt: '2026-10-22T10:12:00+07:00',
      }),
      item('KPI-OPS', { maxAchievementPercent: 150 }),
      item('KPI-OLD', { status: 'INACTIVE' }),
    ];
    api = jasmine.createSpyObj<KpiDefinitionService>('KpiDefinitionService', [
      'list',
      'summary',
      'groups',
      'changeStatus',
      'changeStatusDirect',
      'submitBatch',
      'approveBatch',
      'rejectBatch',
      'deactivateBatch',
      'deactivateBatchDirect',
      'reactivateBatch',
      'reactivateBatchDirect',
    ]);
    api.list.and.callFake(() =>
      of({ items: rows, totalCount: rows.length, page: 1, pageSize: 20 }),
    );
    api.summary.and.returnValue(of(SUMMARY));
    api.groups.and.returnValue(of([{ id: 'g1', code: 'KD', name: 'Sales' }]));
    api.changeStatus.and.returnValue(of(undefined));
    api.changeStatusDirect.and.returnValue(of(undefined));
    api.submitBatch.and.returnValue(
      of({ succeededCount: 0, failedCount: 0, succeededIds: [], failed: [] }),
    );
    api.approveBatch.and.returnValue(
      of({ succeededCount: 0, failedCount: 0, succeededIds: [], failed: [] }),
    );
    api.rejectBatch.and.returnValue(
      of({ succeededCount: 0, failedCount: 0, succeededIds: [], failed: [] }),
    );
    api.deactivateBatch.and.returnValue(
      of({ succeededCount: 0, failedCount: 0, succeededIds: [], failed: [] }),
    );
    api.deactivateBatchDirect.and.returnValue(
      of({ succeededCount: 0, failedCount: 0, succeededIds: [], failed: [] }),
    );
    api.reactivateBatch.and.returnValue(
      of({ succeededCount: 0, failedCount: 0, succeededIds: [], failed: [] }),
    );
    api.reactivateBatchDirect.and.returnValue(
      of({ succeededCount: 0, failedCount: 0, succeededIds: [], failed: [] }),
    );
    await TestBed.configureTestingModule({
      imports: [KpiDefinitionsComponent],
      providers: [
        { provide: KpiDefinitionService, useValue: api },
        { provide: AuthService, useValue: { currentUser: () => ({ permissions: permissions() }) } },
        {
          provide: JobPositionService,
          useValue: {
            list: () =>
              of({ items: [{ id: 'p1', code: 'SALES', title: 'RM Khách hàng cá nhân' }] }),
          },
        },
        { provide: EvaluationService, useValue: { periods: () => of(QUARTERS) } },
      ],
    })
      .overrideComponent(KpiDefinitionsComponent, {
        remove: {
          imports: [
            HeaderComponent,
            SidebarComponent,
            KpiFormModalComponent,
            KpiDecisionModalComponent,
            KpiDeactivateBatchModalComponent,
            KpiRejectBatchModalComponent,
            KpiReactivateBatchModalComponent,
            KpiDetailDrawerComponent,
          ],
        },
        add: {
          imports: [
            HeaderStub,
            SidebarStub,
            FormStub,
            DecisionStub,
            DeactivateModalStub,
            RejectModalStub,
            ReactivateModalStub,
            DrawerStub,
          ],
        },
      })
      .compileComponents();
    TestBed.inject(I18nService).setLanguage('vi');
  });

  describe('as the System Admin', () => {
    it('groups the KPIs by product and shows the catalog columns', async () => {
      const fixture = await create(ADMIN);

      expect(Array.from(root(fixture).querySelectorAll('thead th')).map((th) => text(th))).toEqual([
        'Mã',
        'Tên KPI',
        'Vị trí',
        'Credit',
        'Nguồn',
        'Tổng hợp',
        'Trần',
        'Hiệu lực',
        'Trạng thái',
      ]);
      expect(Array.from(root(fixture).querySelectorAll('.group-row')).map((r) => text(r))).toEqual([
        'Sản phẩm: Thẻ / E-banking',
        'Không theo sản phẩm',
      ]);
      const first = root(fixture).querySelector('.kpi-row')!;
      expect(text(first)).toContain('KPI-CARD-P');
      expect(text(first)).toContain('RM Khách hàng cá nhân');
      expect(text(first)).toContain('Xử lý');
      expect(text(first)).toContain('Transaction');
      expect(text(first)).toContain('(VND)');
      expect(text(first)).toContain('Q1/2026 → vô thời hạn');
      expect(text(root(fixture).querySelectorAll('.kpi-row')[2])).toContain('150%');
    });

    it('shows the tabs with their counts', async () => {
      const fixture = await create(ADMIN);

      expect(Array.from(root(fixture).querySelectorAll('.tab')).map((tab) => text(tab))).toEqual([
        'Tất cả 24',
        'Chờ duyệt 2',
        'Đang hoạt động 18',
        'Nháp 1',
        'Ngừng hoạt động 3',
      ]);
      expect(text(root(fixture).querySelector('.tab.is-active'))).toBe('Chờ duyệt 2');
    });

    it('shows a Rejected tab only when something was rejected', async () => {
      api.summary.and.returnValue(of({ ...SUMMARY, rejected: 2 }));
      const fixture = await create(ADMIN);

      expect(Array.from(root(fixture).querySelectorAll('.tab')).map((tab) => text(tab))).toContain(
        'Từ chối 2',
      );
    });

    it('reloads with the status of the tab, from the first page', async () => {
      const fixture = await create(ADMIN);

      click(fixture, '.tab[data-tab="PENDING_APPROVAL"]');

      expect(lastList()).toEqual(jasmine.objectContaining({ status: 'PENDING_APPROVAL', page: 1 }));
      click(fixture, '.tab[data-tab="ALL"]');
      expect(lastList().status).toBeUndefined();
    });

    it('sends every filter to the API', async () => {
      const fixture = await create(ADMIN);

      choose(fixture, '#kpi-filter-keyword', 'thẻ');
      root(fixture)
        .querySelector<HTMLInputElement>('#kpi-filter-keyword')!
        .dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));
      pickSelect(fixture, 'kpi-filter-period', 'Q4/2026');
      pickSelect(fixture, 'kpi-filter-position', 'RM Khách hàng cá nhân');
      pickSelect(fixture, 'kpi-filter-credit', 'Giới thiệu');
      pickSelect(fixture, 'kpi-filter-source', 'Rating');
      pickSelect(fixture, 'kpi-filter-group', 'Sales');

      expect(lastList()).toEqual(
        jasmine.objectContaining({
          keyword: 'thẻ',
          effectiveAtPeriodId: 'q4',
          jobPositionId: 'p1',
          creditRole: 'REFERRER',
          dataSource: 'SERVICE_RATING',
          kpiGroupId: 'g1',
        }),
      );
    });

    it('only lists quarters in the period filter', async () => {
      const fixture = await create(ADMIN);

      expect(readSelectOptions(fixture, 'kpi-filter-period')).toEqual([
        'Hiệu lực tại kỳ: Tất cả',
        'Q4/2026',
      ]);
    });

    it('clears the search keyword using the search clear button', async () => {
      const fixture = await create(ADMIN);
      choose(fixture, '#kpi-filter-keyword', 'thẻ');
      click(fixture, '.ui-search-clear');
      await fixture.whenStable();
      fixture.detectChanges();

      expect(root(fixture).querySelector<HTMLInputElement>('#kpi-filter-keyword')?.value).toBe('');
      expect(lastList().keyword).toBe('');
    });

    it('updates headings and status labels immediately when switching VI/EN', async () => {
      const fixture = await create(ADMIN);
      const i18n = TestBed.inject(I18nService);
      expect(text(root(fixture).querySelector('.ui-page-title'))).toBe('Danh sách KPI');

      i18n.setLanguage('en');
      fixture.detectChanges();

      expect(text(root(fixture).querySelector('.ui-page-title'))).toBe('KPI List');
      expect(text(root(fixture).querySelector('.tab.is-active'))).toContain('Awaiting approval');
    });

    it('omits redundant helper text, credit callout, and save/clear filter buttons', async () => {
      const fixture = await create(ADMIN);

      expect(root(fixture).querySelector('.ui-page-subtitle')).toBeNull();
      expect(root(fixture).querySelector('.filter-summary')).toBeNull();
      expect(root(fixture).querySelector('.ui-callout')).toBeNull();
      expect(root(fixture).querySelector('#kpi-save-filters')).toBeNull();
      expect(root(fixture).querySelector('#kpi-clear-filters')).toBeNull();
      expect(root(fixture).querySelector('#kpi-request')).toBeNull();
    });

    it('opens the form to create a KPI, and the next one for the Processor item when asked', async () => {
      const fixture = await create(ADMIN);

      click(fixture, '#kpi-create');
      const form = fixture.debugElement.query((d) => d.name === 'app-kpi-form-modal')
        .componentInstance as FormStub;
      expect(form.mode()).toBe('create');

      const saved = item('KPI-DEP-R', { creditRole: 'REFERRER', productName: 'Tiền gửi' });
      form.saved.emit({ kpi: saved, submitted: false, submitFailed: false, pair: true });
      fixture.detectChanges();

      expect(text(root(fixture).querySelector('.ui-banner span'))).toBe('Đã tạo KPI KPI-DEP-R.');
      const next = fixture.debugElement.query((d) => d.name === 'app-kpi-form-modal')
        .componentInstance as FormStub;
      expect(next.prefill()).toEqual(
        jasmine.objectContaining({
          creditRole: 'PROCESSOR',
          productName: 'Tiền gửi',
          positionIds: ['p1'],
        }),
      );
      expect(api.list).toHaveBeenCalledTimes(2);
    });

    it('tells whether the KPI was also sent, or the sending failed', async () => {
      const fixture = await create(ADMIN);
      const saved = item('KPI-NEW');
      const emit = (result: Partial<KpiFormResult>) => {
        click(fixture, '#kpi-create');
        const form = fixture.debugElement.query((d) => d.name === 'app-kpi-form-modal')
          .componentInstance as FormStub;
        form.saved.emit({
          kpi: saved,
          submitted: false,
          submitFailed: false,
          pair: false,
          ...result,
        });
        fixture.detectChanges();
        return text(root(fixture).querySelector('.ui-banner span'));
      };

      expect(emit({ submitted: true })).toBe('Đã gửi KPI-NEW chờ duyệt.');
      expect(emit({ submitFailed: true })).toBe('Không thực hiện được. Vui lòng thử lại.');
    });

    it('removes row menu button and popup, and handles edit/submit/status via the drawer', async () => {
      rows = [
        item('KPI-DRAFT', { status: 'DRAFT' }),
        item('KPI-ACT', { status: 'ACTIVE' }),
        item('KPI-OLD', { status: 'INACTIVE' }),
      ];
      const fixture = await create(ADMIN);

      expect(root(fixture).querySelector('.menu-button')).toBeNull();
      expect(root(fixture).querySelector('.menu')).toBeNull();

      click(fixture, '.kpi-row', 0);
      let drawer = fixture.debugElement.query((d) => d.name === 'app-kpi-detail-drawer')
        .componentInstance as DrawerStub;
      drawer.submitForApproval.emit();
      fixture.detectChanges();
      expect(api.changeStatus).toHaveBeenCalledWith('KPI-DRAFT', 'PENDING_APPROVAL');
      expect(text(root(fixture).querySelector('.ui-banner span'))).toBe(
        'Đã gửi KPI-DRAFT chờ duyệt.',
      );

      click(fixture, '.kpi-row', 0);
      drawer = fixture.debugElement.query((d) => d.name === 'app-kpi-detail-drawer')
        .componentInstance as DrawerStub;
      drawer.edit.emit();
      fixture.detectChanges();
      const form = fixture.debugElement.query((d) => d.name === 'app-kpi-form-modal')
        .componentInstance as FormStub;
      expect(form.mode()).toBe('edit');
      expect(form.kpi()?.code).toBe('KPI-DRAFT');

      click(fixture, '.kpi-row', 1);
      drawer = fixture.debugElement.query((d) => d.name === 'app-kpi-detail-drawer')
        .componentInstance as DrawerStub;
      drawer.toggleStatus.emit('INACTIVE');
      fixture.detectChanges();
      click(fixture, '.kpi-row', 2);
      drawer = fixture.debugElement.query((d) => d.name === 'app-kpi-detail-drawer')
        .componentInstance as DrawerStub;
      drawer.toggleStatus.emit('ACTIVE');
      fixture.detectChanges();

      expect(api.changeStatus.calls.allArgs()).toEqual([
        ['KPI-DRAFT', 'PENDING_APPROVAL'],
        ['KPI-ACT', 'INACTIVE'],
        ['KPI-OLD', 'ACTIVE'],
      ]);
    });

    it('explains an action that fails and reloads when the KPI changed meanwhile', async () => {
      const fixture = await create(ADMIN);
      api.changeStatus.and.returnValue(throwError(() => new HttpErrorResponse({ status: 409 })));

      click(fixture, '.kpi-row', 0);
      const drawer = fixture.debugElement.query((d) => d.name === 'app-kpi-detail-drawer')
        .componentInstance as DrawerStub;
      drawer.toggleStatus.emit('INACTIVE');
      fixture.detectChanges();

      expect(root(fixture).querySelector('.ui-banner')?.classList).toContain('tone-danger');
      expect(text(root(fixture).querySelector('.ui-banner span'))).toContain('đã thay đổi');
      expect(api.list).toHaveBeenCalledTimes(2);
    });

    it('opens the drawer on a row, with the System Admin actions', async () => {
      const fixture = await create(ADMIN);

      click(fixture, '.kpi-row');

      const drawer = fixture.debugElement.query((d) => d.name === 'app-kpi-detail-drawer')
        .componentInstance as DrawerStub;
      expect(drawer.kpi().code).toBe('KPI-CARD-P');
      expect(drawer.mode()).toBe('admin');
    });

    it('flags a KPI that is about to end instead of its status', async () => {
      const soon = new Date();
      soon.setDate(soon.getDate() + 15);
      rows = [item('KPI-END', { effectiveTo: period('2026-Q4', soon.toISOString().slice(0, 10)) })];
      const fixture = await create(ADMIN);

      expect(text(root(fixture).querySelector('.kpi-row app-status-badge'))).toBe(
        'Sắp hết hiệu lực',
      );
      expect(root(fixture).querySelector('.kpi-row .is-warning')).not.toBeNull();
    });

    it('pages and changes the page size', async () => {
      api.list.and.callFake(() => of({ items: rows, totalCount: 45, page: 1, pageSize: 20 }));
      const fixture = await create(ADMIN);

      expect(text(root(fixture).querySelector('.ui-pagination-range'))).toBe('1–20 / 45');
      // Previous, the three pages and next.
      expect(root(fixture).querySelectorAll('.ui-page-btn').length).toBe(5);

      click(fixture, '.ui-page-btn', 2);
      expect(lastList()).toEqual(jasmine.objectContaining({ page: 2, pageSize: 20 }));

      pickPageSize(fixture, 1);
      expect(lastList()).toEqual(jasmine.objectContaining({ page: 1, pageSize: 50 }));
    });

    it('says so when nothing matches, and offers a retry when loading fails', async () => {
      rows = [];
      const fixture = await create(ADMIN);
      expect(text(root(fixture).querySelector('.ui-empty-cell'))).toBe('Không có KPI nào phù hợp.');

      api.list.and.returnValue(throwError(() => new HttpErrorResponse({ status: 500 })));
      click(fixture, '.tab[data-tab="ACTIVE"]');
      expect(text(root(fixture).querySelector('.state-error'))).toContain(
        'Không tải được danh sách KPI',
      );

      api.list.and.callFake(() => of({ items: [item('A')], totalCount: 1, page: 1, pageSize: 20 }));
      click(fixture, '.state-error button');
      expect(root(fixture).querySelector('.kpi-row')).not.toBeNull();
    });

    it('lets System Admin bulk-select Draft and Rejected KPIs, confirm, and handles partial failures', async () => {
      rows = [
        item('KPI-D1', { status: 'DRAFT' }),
        item('KPI-R1', { status: 'REJECTED' }),
        item('KPI-ACT', {
          status: 'ACTIVE',
          canDeactivateFromNextPeriod: true,
          currentQuarterCode: '2026-Q4',
        }),
      ];
      api.submitBatch.and.returnValue(
        of({
          succeededCount: 1,
          failedCount: 1,
          succeededIds: ['KPI-D1'],
          failed: [{ id: 'KPI-R1', code: 'KPI-R1', message: 'Conflict' }],
        }),
      );
      const fixture = await create(ADMIN);
      click(fixture, '.tab[data-tab="ALL"]');

      const checkboxes = root(fixture).querySelectorAll<HTMLInputElement>(
        'tbody .ui-select-checkbox',
      );
      expect(checkboxes.length).toBe(3);
      expect(checkboxes[0].disabled).toBeFalse();
      expect(checkboxes[1].disabled).toBeFalse();
      expect(checkboxes[2].disabled).toBeFalse();

      // Selecting a draft locks selection mode to submit and disables ACTIVE rows.
      checkboxes[0].click();
      fixture.detectChanges();
      expect(checkboxes[2].disabled).toBeTrue();

      const selectAll = root(fixture).querySelector<HTMLInputElement>('thead .ui-select-checkbox')!;
      selectAll.click();
      fixture.detectChanges();

      expect(text(root(fixture).querySelector('.bulk-count'))).toBe('2 KPI được chọn');
      click(fixture, '.bulk-btn-primary');
      expect(root(fixture).querySelector('.bulk-modal')).not.toBeNull();

      click(fixture, '.bulk-modal .bulk-btn-primary');
      expect(api.submitBatch).toHaveBeenCalledWith(['KPI-D1', 'KPI-R1']);
      expect(root(fixture).querySelector('.ui-banner')?.classList).toContain('tone-danger');
      expect(text(root(fixture).querySelector('.ui-banner span'))).toContain('KPI-R1: Conflict');
      expect(checkboxes[0].checked).toBeFalse();
      expect(checkboxes[1].checked).toBeTrue();
    });

    it('hides checkboxes on PENDING_APPROVAL and supports bulk deactivate on ACTIVE and bulk reactivate on INACTIVE', async () => {
      rows = [
        item('KPI-OK', {
          status: 'ACTIVE',
          canDeactivateFromNextPeriod: true,
          currentQuarterCode: '2026-Q4',
          futureActiveTargetPeriods: [],
        }),
        item('KPI-BLK', {
          status: 'ACTIVE',
          canDeactivateFromNextPeriod: false,
          currentQuarterCode: '2026-Q4',
          futureActiveTargetPeriods: ['2027-Q1'],
        }),
        item('KPI-INACT', {
          status: 'INACTIVE',
          currentQuarterCode: '2026-Q4',
        }),
      ];
      api.deactivateBatch.and.returnValue(
        of({ succeededCount: 1, failedCount: 0, succeededIds: ['KPI-OK'], failed: [] }),
      );
      api.reactivateBatch.and.returnValue(
        of({ succeededCount: 1, failedCount: 0, succeededIds: ['KPI-INACT'], failed: [] }),
      );
      const fixture = await create(ADMIN);

      expect(root(fixture).querySelectorAll('.ui-select-checkbox').length).toBe(0);
      expect(root(fixture).querySelector('.filter-note')).toBeNull();

      click(fixture, '.tab[data-tab="ACTIVE"]');
      const checkboxes = root(fixture).querySelectorAll<HTMLInputElement>(
        'tbody .ui-select-checkbox',
      );
      expect(checkboxes.length).toBe(3);
      expect(checkboxes[0].disabled).toBeFalse();
      expect(checkboxes[1].disabled).toBeTrue();
      expect(checkboxes[1].title).toContain('2027-Q1');

      checkboxes[0].click();
      fixture.detectChanges();
      click(fixture, '#kpi-deactivate-open');
      const modal = fixture.debugElement.query((d) => d.name === 'app-kpi-deactivate-batch-modal')
        .componentInstance as DeactivateModalStub;
      expect(modal.quarterLabel()).toBe('Q4/2026');

      modal.confirmed.emit('Dừng quý sau');
      fixture.detectChanges();
      expect(api.deactivateBatch).toHaveBeenCalledWith(['KPI-OK'], 'Dừng quý sau');
      expect(root(fixture).querySelector('.ui-banner')?.classList).toContain('tone-success');

      click(fixture, '.tab[data-tab="INACTIVE"]');
      const inactiveBoxes = root(fixture).querySelectorAll<HTMLInputElement>(
        'tbody .ui-select-checkbox',
      );
      inactiveBoxes[2].click();
      fixture.detectChanges();
      click(fixture, '#kpi-reactivate-open');
      const reactivateModal = fixture.debugElement.query(
        (d) => d.name === 'app-kpi-reactivate-batch-modal',
      ).componentInstance as ReactivateModalStub;
      expect(reactivateModal.quarterLabel()).toBe('Q4/2026');
      reactivateModal.confirmed.emit('q4');
      fixture.detectChanges();
      expect(api.reactivateBatch).toHaveBeenCalledWith(['KPI-INACT'], 'q4');
    });
  });

  describe('as the Branch Manager', () => {
    it('opens on pending KPIs and has full create with autoApprove enabled', async () => {
      const fixture = await create(MANAGER);

      expect(lastList().status).toBe('PENDING_APPROVAL');
      expect(text(root(fixture).querySelector('.tab.is-active'))).toBe('Chờ duyệt 2');
      expect(text(root(fixture).querySelector('#kpi-create'))).toBe('+ Tạo KPI');
      expect(root(fixture).querySelector('#kpi-request')).toBeNull();
      expect(text(root(fixture).querySelector('.breadcrumb'))).toContain('Chỉ tiêu & chiến dịch');

      click(fixture, '#kpi-create');
      const form = fixture.debugElement.query((d) => d.name === 'app-kpi-form-modal')
        .componentInstance as FormStub;
      expect(form.mode()).toBe('create');
      expect(form.autoApprove()).toBeTrue();
      form.saved.emit({
        kpi: item('KPI-BM'),
        submitted: false,
        submitFailed: false,
        pair: false,
        autoApproved: true,
      });
      fixture.detectChanges();
      expect(text(root(fixture).querySelector('.ui-banner span'))).toBe(
        'Đã tạo và tự động duyệt KPI KPI-BM.',
      );
    });

    it('shows full columns including selection and row menu on pending tab', async () => {
      rows = [rows[1], rows[2]];
      const fixture = await create(MANAGER);

      expect(Array.from(root(fixture).querySelectorAll('thead th')).map((th) => text(th))).toEqual([
        '',
        'Mã',
        'Tên KPI',
        'Vị trí',
        'Credit',
        'Nguồn',
        'Tổng hợp',
        'Trần',
        'Hiệu lực',
        'Gửi lúc',
        'Thao tác',
      ]);
      const pending = root(fixture).querySelectorAll('.kpi-row')[0];
      expect(text(pending)).toContain('22/10/2026');
      expect(Array.from(pending.querySelectorAll('button')).map((b) => text(b))).toEqual([
        'Từ chối',
        'Duyệt',
      ]);
      expect(root(fixture).querySelectorAll('.kpi-row')[1].querySelectorAll('button').length).toBe(
        0,
      );
      expect(root(fixture).querySelector('.menu-button')).toBeNull();
      expect(text(root(fixture).querySelector('.ui-pagination-range'))).toContain(
        '2 KPI chờ duyệt',
      );
    });

    it('shows all filters for full catalog control', async () => {
      const fixture = await create(MANAGER);

      expect(root(fixture).querySelector('#kpi-filter-period')).not.toBeNull();
      expect(root(fixture).querySelector('#kpi-filter-source')).not.toBeNull();
      expect(root(fixture).querySelector('.ui-page-subtitle')).toBeNull();
      expect(root(fixture).querySelector('.ui-callout')).toBeNull();
    });

    it('supports bulk approve and bulk deactivate direct without mixing on ALL tab', async () => {
      rows = [
        item('KPI-P1', { status: 'PENDING_APPROVAL' }),
        item('KPI-D1', { status: 'DRAFT' }),
        item('KPI-ACT', {
          status: 'ACTIVE',
          canDeactivateFromNextPeriod: true,
          currentQuarterCode: '2026-Q4',
        }),
      ];
      api.approveBatch.and.returnValue(
        of({ succeededCount: 2, failedCount: 0, succeededIds: ['KPI-P1', 'KPI-D1'], failed: [] }),
      );
      api.deactivateBatchDirect.and.returnValue(
        of({ succeededCount: 1, failedCount: 0, succeededIds: ['KPI-ACT'], failed: [] }),
      );
      const fixture = await create(MANAGER);
      click(fixture, '.tab[data-tab="ALL"]');

      const checkboxes = root(fixture).querySelectorAll<HTMLInputElement>(
        'tbody .ui-select-checkbox',
      );
      checkboxes[0].click();
      fixture.detectChanges();
      expect(checkboxes[2].disabled).toBeTrue();
      const rejectBtn = root(fixture).querySelector<HTMLButtonElement>('.bulk-btn-danger-outline')!;
      expect(rejectBtn.disabled).toBeFalse();

      checkboxes[1].click();
      fixture.detectChanges();
      expect(rejectBtn.disabled).toBeTrue();
      expect(text(root(fixture).querySelector('.bulk-count'))).toBe('Đã chọn 2 KPI để duyệt');
      click(fixture, '.bulk-btn-primary');
      click(fixture, '.bulk-modal .bulk-btn-primary');
      expect(api.approveBatch).toHaveBeenCalledWith(['KPI-P1', 'KPI-D1']);

      // Select only pending KPI, then bulk reject
      checkboxes[0].click();
      fixture.detectChanges();
      click(fixture, '.bulk-btn-danger-outline');
      const rejectModal = fixture.debugElement.query((d) => d.name === 'app-kpi-reject-batch-modal')
        .componentInstance as RejectModalStub;
      api.rejectBatch.and.returnValue(
        of({ succeededCount: 1, failedCount: 0, succeededIds: ['KPI-P1'], failed: [] }),
      );
      rejectModal.confirmed.emit('Thiếu thông tin');
      fixture.detectChanges();
      expect(api.rejectBatch).toHaveBeenCalledWith(['KPI-P1'], 'Thiếu thông tin');

      click(fixture, '.tab[data-tab="ACTIVE"]');
      const activeBox = root(fixture).querySelectorAll<HTMLInputElement>(
        'tbody .ui-select-checkbox',
      )[2];
      activeBox.click();
      fixture.detectChanges();
      click(fixture, '#kpi-deactivate-open');
      const modal = fixture.debugElement.query((d) => d.name === 'app-kpi-deactivate-batch-modal')
        .componentInstance as DeactivateModalStub;
      modal.confirmed.emit('BM ngừng quý sau');
      fixture.detectChanges();
      expect(api.deactivateBatchDirect).toHaveBeenCalledWith(['KPI-ACT'], 'BM ngừng quý sau');
    });

    it('lets BM approve a draft directly and toggle status via the drawer', async () => {
      rows = [item('KPI-DRAFT', { status: 'DRAFT' }), item('KPI-ACT', { status: 'ACTIVE' })];
      api.approveBatch.and.returnValue(
        of({ succeededCount: 1, failedCount: 0, succeededIds: ['KPI-DRAFT'], failed: [] }),
      );
      const fixture = await create(MANAGER);

      expect(root(fixture).querySelector('.menu-button')).toBeNull();

      click(fixture, '.kpi-row', 0);
      let drawer = fixture.debugElement.query((d) => d.name === 'app-kpi-detail-drawer')
        .componentInstance as DrawerStub;
      drawer.decide.emit('APPROVE');
      fixture.detectChanges();
      expect(api.approveBatch).toHaveBeenCalledWith(['KPI-DRAFT']);

      click(fixture, '.kpi-row', 1);
      drawer = fixture.debugElement.query((d) => d.name === 'app-kpi-detail-drawer')
        .componentInstance as DrawerStub;
      drawer.toggleStatus.emit('INACTIVE');
      fixture.detectChanges();
      expect(api.changeStatusDirect).toHaveBeenCalledWith('KPI-ACT', 'INACTIVE');
    });

    it('opens the decision with the button that was pressed, then reloads and says what was decided', async () => {
      const fixture = await create(MANAGER);

      click(fixture, '.reject-button');
      let decision = fixture.debugElement.query((d) => d.name === 'app-kpi-decision-modal')
        .componentInstance as DecisionStub;
      expect([decision.kpi().code, decision.initial()]).toEqual(['KPI-CARD-R', 'REJECT']);

      decision.decided.emit({ decision: 'REJECT', kpi: decision.kpi() });
      fixture.detectChanges();
      expect(text(root(fixture).querySelector('.ui-banner span'))).toBe('Đã từ chối KPI-CARD-R.');
      expect(fixture.debugElement.query((d) => d.name === 'app-kpi-decision-modal')).toBeNull();
      expect(api.list).toHaveBeenCalledTimes(2);

      click(fixture, '.approve-button');
      decision = fixture.debugElement.query((d) => d.name === 'app-kpi-decision-modal')
        .componentInstance as DecisionStub;
      expect(decision.initial()).toBe('APPROVE');
      decision.decided.emit({ decision: 'APPROVE', kpi: decision.kpi() });
      fixture.detectChanges();
      expect(text(root(fixture).querySelector('.ui-banner span'))).toBe('Đã duyệt KPI-CARD-R.');
    });

    it('lets the drawer start a decision on a pending KPI and edit with autoApprove', async () => {
      const fixture = await create(MANAGER);

      click(fixture, '.kpi-row', 1);
      const drawer = fixture.debugElement.query((d) => d.name === 'app-kpi-detail-drawer')
        .componentInstance as DrawerStub;
      expect(drawer.mode()).toBe('approver');
      drawer.decide.emit('APPROVE');
      fixture.detectChanges();
      expect(fixture.debugElement.query((d) => d.name === 'app-kpi-decision-modal')).not.toBeNull();

      drawer.edit.emit();
      fixture.detectChanges();
      const form = fixture.debugElement.query((d) => d.name === 'app-kpi-form-modal')
        .componentInstance as FormStub;
      expect([form.mode(), form.autoApprove()]).toEqual(['edit', true]);
    });
  });

  it('is read only for someone who can neither manage nor approve', async () => {
    const fixture = await create(['KPI_READ']);

    expect(root(fixture).querySelector('#kpi-create')).toBeNull();
    expect(root(fixture).querySelector('#kpi-request')).toBeNull();
    expect(root(fixture).querySelector('.menu-button')).toBeNull();
    expect(root(fixture).querySelector('.ui-select-checkbox')).toBeNull();
    click(fixture, '.kpi-row');
    const drawer = fixture.debugElement.query((d) => d.name === 'app-kpi-detail-drawer')
      .componentInstance as DrawerStub;
    expect(drawer.mode()).toBe('viewer');
  });
});
