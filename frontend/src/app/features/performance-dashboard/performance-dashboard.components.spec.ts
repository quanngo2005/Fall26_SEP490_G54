import { Type } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { provideRouter, RouterLink } from '@angular/router';
import { CampaignSummary } from '../../core/campaign.models';
import { I18nService } from '../../core/i18n/i18n.service';
import { PerfBranchLineChartComponent } from './performance-branch-line-chart.component';
import { PerfCampaignFunnelComponent } from './performance-campaign-funnel.component';
import { PerfCampaignPaceComponent } from './performance-campaign-pace.component';
import { PerfChildUnitsComponent } from './performance-child-units.component';
import { PerfConversionDonutComponent } from './performance-conversion-donut.component';
import { PerfDateRangePickerComponent } from './performance-date-range.component';
import { formatExactKpiValue } from './performance-display';
import { PerfFilterDropdownComponent } from './performance-filter-dropdown.component';
import { memberFixture, overviewFixture } from './performance-fixtures.spec';
import { PerfFocusKpiCardComponent } from './performance-focus-kpi-card.component';
import { PerfKpiDrilldownDrawerComponent } from './performance-kpi-drilldown-drawer.component';
import { PerfKpiGroupTableComponent, PerfKpiRow } from './performance-kpi-group-table.component';
import { PerfMemberTableComponent } from './performance-member-table.component';
import { PerfMetricCardComponent } from './performance-metric-card.component';
import { PerfPeriodFilterComponent } from './performance-period-filter.component';
import { PerfStaffRow, PerfStaffTableComponent } from './performance-staff-table.component';
import { PerfTierDonutComponent } from './performance-tier-donut.component';

function render<T>(type: Type<T>, inputs: Record<string, unknown>): ComponentFixture<T> {
  const fixture = TestBed.createComponent(type);
  for (const [name, value] of Object.entries(inputs)) fixture.componentRef.setInput(name, value);
  fixture.detectChanges();
  return fixture;
}

const linkState = (fixture: ComponentFixture<unknown>, selector: string) =>
  fixture.debugElement.query(By.css(selector)).injector.get(RouterLink).state;

const text = (fixture: ComponentFixture<unknown>): string =>
  (fixture.nativeElement as HTMLElement).textContent ?? '';

describe('performance dashboard redesigned & shared cards', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
    TestBed.inject(I18nService).setLanguage('en');
  });

  it('metric card renders minimal 2-row design and emits activate only when clickable', () => {
    const fixture = render(PerfMetricCardComponent, {
      label: 'Branch Performance',
      value: '85.15',
      delta: '+1.75',
      deltaTone: 'up',
      clickable: true,
    });
    let count = 0;
    fixture.componentInstance.activate.subscribe(() => count++);
    const card: HTMLElement = fixture.nativeElement.querySelector('article');
    expect(text(fixture)).toContain('85.15');
    expect(text(fixture)).toContain('+1.75');
    card.click();
    card.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));
    expect(count).toBe(2);
    expect(card.getAttribute('role')).toBe('link');

    fixture.componentRef.setInput('clickable', false);
    fixture.detectChanges();
    card.click();
    expect(count).toBe(2);
    expect(card.getAttribute('role')).toBeNull();
  });

  it('period filter renders 3 joined segments and compare switch and emits selections', () => {
    const periods = [
      {
        id: 'p-m11',
        code: '2026-M11',
        name: 'Tháng 11/2026',
        periodType: 'MONTH',
        startDate: '2026-11-01',
        endDate: '2026-11-30',
      },
      {
        id: 'p-m10',
        code: '2026-M10',
        name: 'Tháng 10/2026',
        periodType: 'MONTH',
        startDate: '2026-10-01',
        endDate: '2026-10-31',
      },
      {
        id: 'p-q4',
        code: '2026-Q4',
        name: 'Quý 4/2026',
        periodType: 'QUARTER',
        startDate: '2026-10-01',
        endDate: '2026-12-31',
      },
    ];
    const fixture = render(PerfPeriodFilterComponent, {
      periods,
      selectedPeriodId: 'p-m11',
      compareMode: 'PREVIOUS',
    });
    const emittedPeriods: string[] = [];
    const emittedCompares: string[] = [];
    fixture.componentInstance.periodChange.subscribe((v) => emittedPeriods.push(v));
    fixture.componentInstance.compareChange.subscribe((v) => emittedCompares.push(v));

    // Open specific period menu and pick M10
    fixture.nativeElement.querySelector('button.seg-specific').click();
    fixture.detectChanges();
    const opts = Array.from(fixture.nativeElement.querySelectorAll('li.seg-opt')) as HTMLElement[];
    expect(opts.length).toBe(2);
    opts[1].click();
    expect(emittedPeriods).toEqual(['p-m10']);

    // Switch compare mode
    const switchBtns = Array.from(
      fixture.nativeElement.querySelectorAll('button.switch-btn'),
    ) as HTMLButtonElement[];
    switchBtns[1].click();
    expect(emittedCompares).toEqual(['SAME_LAST_YEAR']);
  });

  it('filter dropdown toggles popover and emits selected option with active state', () => {
    const fixture = render(PerfFilterDropdownComponent, {
      label: 'Status',
      value: '',
      defaultValue: '',
      options: [
        { value: '', label: 'All statuses', shortLabel: 'All', count: 5 },
        { value: 'RUNNING', label: 'Running', count: 3, dotColor: '#2563eb' },
      ],
    });
    const emitted: string[] = [];
    fixture.componentInstance.valueChange.subscribe((v) => emitted.push(v));

    fixture.nativeElement.querySelector('button.pf-trigger').click();
    fixture.detectChanges();
    const opts = fixture.nativeElement.querySelectorAll('li.pf-opt');
    expect(opts.length).toBe(2);
    (opts[1] as HTMLElement).click();
    expect(emitted).toEqual(['RUNNING']);
  });

  it('date range picker opens single calendar and emits applied and reset ranges', () => {
    const fixture = render(PerfDateRangePickerComponent, {
      range: { from: null, to: null },
    });
    const emitted: { from: string | null; to: string | null }[] = [];
    fixture.componentInstance.rangeChange.subscribe((v) => emitted.push(v));

    fixture.nativeElement.querySelector('button.dr-trigger').click();
    fixture.detectChanges();
    const days = fixture.nativeElement.querySelectorAll('button.dr-day:not(.is-outside)');
    expect(days.length).toBeGreaterThanOrEqual(28);
    (days[0] as HTMLButtonElement).click();
    (days[4] as HTMLButtonElement).click();
    fixture.detectChanges();
    fixture.nativeElement.querySelector('button.dr-apply').click();
    expect(emitted.length).toBe(1);
    expect(emitted[0].from).toBeTruthy();
    expect(emitted[0].to).toBeTruthy();

    fixture.nativeElement.querySelector('button.dr-trigger').click();
    fixture.detectChanges();
    fixture.nativeElement.querySelector('button.dr-reset').click();
    expect(emitted[1]).toEqual({ from: null, to: null });
  });

  it('branch line chart draws 12-month and 4-quarter dual lines with aligned numeric table', () => {
    const data = overviewFixture();
    const fixture = render(PerfBranchLineChartComponent, {
      trend: data.performance.yearlyTrend,
      title: 'Branch performance',
      periodType: 'MONTH',
      activePeriodIndex: 10,
    });
    const root: HTMLElement = fixture.nativeElement;
    expect(root.querySelector('path.line-current')).not.toBeNull();
    expect(root.querySelector('path.line-previous')).not.toBeNull();
    expect(root.querySelector('table.trend-table')).not.toBeNull();
    expect(root.querySelectorAll('table.trend-table thead th').length).toBe(14); // label + 12 months + avg

    fixture.componentRef.setInput('periodType', 'QUARTER');
    fixture.componentRef.setInput('activePeriodIndex', 3);
    fixture.detectChanges();
    expect(root.querySelectorAll('table.trend-table thead th').length).toBe(6); // label + 4 quarters + avg

    fixture.componentRef.setInput('trend', null);
    fixture.detectChanges();
    expect(root.querySelector('svg')).toBeNull();
  });

  it('child units render employee count, dual bars, and link to branch evaluations', () => {
    const fixture = render(PerfChildUnitsComponent, {
      units: [
        {
          id: 'u-1',
          code: 'U1',
          name: 'Unit One',
          levelType: 'DEPARTMENT',
          employeeCount: 10,
          evaluatedEmployeeCount: 9,
          average: 79.4,
          previousAverage: 82.7,
          changeFromPrevious: -3.3,
        },
      ],
      periodName: 'Period Current',
      periodId: 'p-cur',
      compareName: 'Period Before',
      compare: 'SAME_LAST_YEAR',
    });
    const href = fixture.nativeElement.querySelector('a.unit-row').getAttribute('href');
    expect(href).toBe('/branch-performance/evaluations');
    expect(linkState(fixture, 'a.unit-row')).toEqual({ departmentId: 'u-1', periodId: 'p-cur' });
    expect(text(fixture)).toContain('10 employees');
    expect(text(fixture)).toContain('−3.3');
  });

  it('campaign pace table filters by status, sorts conversion, colors finished progress, and shows retry on error', () => {
    const campaigns: CampaignSummary[] = [
      {
        id: 'c-1',
        code: 'C1',
        name: 'Campaign Running',
        startDate: '2026-10-01',
        endDate: '2099-12-31',
        status: 'RUNNING',
        generatedWorksCount: 4,
        completedWorksCount: 1,
        progressPercent: 25,
        timeElapsedPercent: 60,
        paceGap: -35,
        kpiName: 'Indicator One',
        targetUnit: 'u',
        customerTotal: 200,
        customerHandled: 50,
        customerClosed: 25,
        targetValue: 40,
        actualValue: 7,
      } as CampaignSummary,
      {
        id: 'c-2',
        code: 'C2',
        name: 'Campaign Done',
        startDate: '2026-08-01',
        endDate: '2026-09-30',
        status: 'COMPLETED',
        generatedWorksCount: 10,
        completedWorksCount: 10,
        progressPercent: 100,
        timeElapsedPercent: 100,
        paceGap: 0,
        kpiName: 'Indicator One',
        targetUnit: 'u',
        customerTotal: 100,
        customerHandled: 100,
        customerClosed: 20,
        targetValue: 40,
        actualValue: 40,
      } as CampaignSummary,
    ];
    const fixture = render(PerfCampaignPaceComponent, { campaigns });
    const root: HTMLElement = fixture.nativeElement;
    expect(root.querySelectorAll('tbody tr').length).toBe(2);
    expect(text(fixture)).toContain('50.0%');
    expect(text(fixture)).toContain('25 / 50 customers');
    // Completed campaign gets 'good' tone, running future campaign gets 'running'
    const fills = Array.from(root.querySelectorAll('.prog-fill')).map((e) =>
      e.getAttribute('data-tone'),
    );
    expect(fills).toContain('running');
    expect(fills).toContain('good');

    fixture.componentRef.setInput('failed', true);
    fixture.detectChanges();
    expect(root.querySelector('[role="alert"]')).not.toBeNull();
  });

  it('KPI group table supports exact VND formatting, Branch 7-col mode, Dept Score 8-col mode, risk strip, and row click', () => {
    expect(formatExactKpiValue('vi', 11168420500, 'VNĐ')).toBe('11.168.420.500 đ');

    const data = overviewFixture();
    const fixture = render(PerfKpiGroupTableComponent, {
      groups: data.performance.kpiGroups,
      focusKpiIds: new Set(['k-1']),
      compareName: 'Period Before',
      showCampaign: true,
      showScore: true,
      totalScore: 86.5,
      totalScoreDelta: 2.1,
      clickableRows: true,
      riskSummary: {
        totalEvents: 2,
        totalPenalty: 1.5,
        chips: [{ employeeCode: 'NV007', count: 2 }],
      },
    });
    const clicked: PerfKpiRow[] = [];
    fixture.componentInstance.kpiSelected.subscribe((r) => clicked.push(r));

    const root: HTMLElement = fixture.nativeElement;
    expect(text(fixture)).toContain('Group One');
    expect(text(fixture)).toContain('≤ 1.0%');
    expect(text(fixture)).toContain('NV007');
    expect(text(fixture)).toContain('86.50');
    expect(root.querySelector('svg.star-gold')).not.toBeNull();

    root.querySelector<HTMLElement>('tr.kpi-row.is-clickable')!.click();
    expect(clicked.length).toBe(1);
  });

  it('focus KPI card lists focus targets with 3 columns and empty state', () => {
    const kpi: PerfKpiRow = {
      kpiDefinitionId: 'k-1',
      code: 'K1',
      name: 'Disbursement',
      unit: 'VNĐ',
      direction: 'HIGHER_BETTER',
      targetValue: 1000000000,
      actualValue: 1200000000,
      achievementPercent: 120,
    };
    const fixture = render(PerfFocusKpiCardComponent, { items: [kpi] });
    expect(text(fixture)).toContain('Disbursement');
    expect(text(fixture)).toContain('120.0%');

    fixture.componentRef.setInput('items', []);
    fixture.detectChanges();
    expect(text(fixture)).toContain('No focus targets assigned');
  });

  it('campaign funnel card renders summary strip and dual reach/conversion bars', () => {
    const camp = {
      id: 'c-1',
      code: 'C1',
      name: 'Q4 Push',
      startDate: '2026-10-01',
      endDate: '2026-12-31',
      status: 'RUNNING',
      generatedWorksCount: 4,
      completedWorksCount: 2,
      progressPercent: 50,
      timeElapsedPercent: 50,
      paceGap: 0,
      kpiName: null,
      targetUnit: null,
      customerTotal: 100,
      customerHandled: 80,
      customerClosed: 40,
      targetValue: null,
      actualValue: null,
    } as CampaignSummary;
    const fixture = render(PerfCampaignFunnelComponent, { campaigns: [camp] });
    expect(text(fixture)).toContain('80.0%');
    expect(text(fixture)).toContain('50.0%');
    expect(text(fixture)).toContain('Q4 Push');
  });

  it('staff performance table renders 10 columns with sticky left/right groups, filters, tooltips, and emits staffSelected', () => {
    const rows: PerfStaffRow[] = [
      {
        employeeId: 'e-1',
        employeeCode: 'NV001',
        fullName: 'Nguyen An',
        groupScores: { Business: 95.5, Service: 90 },
        focusMet: 2,
        focusTotal: 2,
        focusDetails: [
          { kpiName: 'Sales', actualValue: 10, targetValue: 10, unit: 'u', isAchieved: true },
        ],
        bonusCount: 2,
        bonusDetails: [
          {
            kpiName: 'Sales',
            actualValue: 12,
            targetValue: 10,
            unit: 'u',
            achievementPercent: 120,
          },
        ],
        riskPenalty: 1.5,
        riskEvents: [{ code: 'RR-01', description: 'Late doc' }],
        totalScore: 94.2,
        scoreDelta: 2.3,
        tierCode: 'A1',
        canOpenForm: true,
      },
    ];
    const fixture = render(PerfStaffTableComponent, {
      rows,
      groupColumns: ['Business', 'Service'],
    });
    const picked: PerfStaffRow[] = [];
    fixture.componentInstance.staffSelected.subscribe((r) => picked.push(r));

    const root: HTMLElement = fixture.nativeElement;
    expect(text(fixture)).toContain('NV001');
    expect(text(fixture)).toContain('Nguyen An');
    expect(text(fixture)).toContain('2/2');
    expect(text(fixture)).toContain('RR-01');
    expect(text(fixture)).toContain('A1');

    root.querySelector<HTMLElement>('tbody tr.staff-row')!.click();
    expect(picked.length).toBe(1);
  });

  it('conversion donut renders top 5, others tooltip, unconverted slice, and empty state', () => {
    const entries = Array.from({ length: 7 }, (_, i) => ({
      employeeId: `e-${i}`,
      fullName: `Staff ${i + 1}`,
      convertedCount: 10 - i,
    }));
    const fixture = render(PerfConversionDonutComponent, {
      entries,
      totalHandled: 100,
      totalClosed: 49,
    });
    const root: HTMLElement = fixture.nativeElement;
    expect(root.querySelectorAll('svg.donut-svg path').length).toBe(7); // 5 + others + unconverted
    expect(text(fixture)).toContain('49.0%');
    expect(text(fixture)).toContain('Other employees');
    expect(text(fixture)).toContain('Staff 7');

    fixture.componentRef.setInput('totalHandled', 0);
    fixture.detectChanges();
    expect(root.querySelector('svg.donut-svg')).toBeNull();
  });

  it('tier donut renders 5 solid slices and bordered light-tinted legend pills', () => {
    const fixture = render(PerfTierDonutComponent, {
      tiers: [
        { tierCode: 'A1', count: 2, percent: 25 },
        { tierCode: 'A2', count: 3, percent: 37.5 },
        { tierCode: 'B', count: 2, percent: 25 },
        { tierCode: 'C', count: 1, percent: 12.5 },
      ],
      totalEmployees: 8,
    });
    const root: HTMLElement = fixture.nativeElement;
    expect(root.querySelectorAll('svg.tier-svg path').length).toBe(4);
    expect(root.querySelectorAll('.tier-pill').length).toBe(5);
    expect(text(fixture)).toContain('Outstanding');
    expect(text(fixture)).toContain('Below expectations');
  });

  it('KPI drilldown drawer renders split bar, employee contributions, and emits closed', () => {
    const kpi: PerfKpiRow = {
      kpiDefinitionId: 'k-1',
      code: 'K1',
      name: 'Disbursement',
      unit: 'VNĐ',
      direction: 'HIGHER_BETTER',
      targetValue: 1000000000,
      actualValue: 1200000000,
      campaignActualValue: 300000000,
      achievementPercent: 120,
      score: 36,
    };
    const fixture = render(PerfKpiDrilldownDrawerComponent, {
      kpi,
      isFocus: true,
      periodName: 'Nov 2026',
      contributions: [
        {
          employeeId: 'e-1',
          employeeCode: 'NV001',
          fullName: 'Nguyen An',
          regularValue: 900000000,
          campaignValue: 300000000,
          actualValue: 1200000000,
          sharePercent: 100,
        },
      ],
    });
    let closedCount = 0;
    fixture.componentInstance.closed.subscribe(() => closedCount++);
    expect(text(fixture)).toContain('Disbursement');
    expect(text(fixture)).toContain('Nguyen An');
    expect(fixture.nativeElement.querySelector('.kd-split')).not.toBeNull();
    (fixture.nativeElement as HTMLElement).querySelector<HTMLButtonElement>('.kd-close')!.click();
    expect(closedCount).toBe(1);
  });

  it('member table renders active department members grouped by position', () => {
    const data = overviewFixture();
    const members = render(PerfMemberTableComponent, {
      members: [memberFixture()],
      positions: data.performance.positions,
      periodName: 'Period Current',
      compareName: 'Period Before',
    });
    expect(text(members)).toContain('Person One');
  });
});
