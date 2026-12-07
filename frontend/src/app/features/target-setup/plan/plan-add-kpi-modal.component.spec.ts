import { ComponentFixture, TestBed } from '@angular/core/testing';
import { I18nService } from '../../../core/i18n/i18n.service';
import { PlanCatalogKpi } from '../../../core/target-plan.models';
import { PlanAddKpiModalComponent } from './plan-add-kpi-modal.component';

const catalog: PlanCatalogKpi[] = [
  {
    kpiId: 'k1',
    code: 'DU_NO',
    name: 'Giải ngân',
    unit: 'VND',
    aggregationType: 'SUM',
    groupName: 'Kinh doanh',
    hadPreviousYearTarget: true,
  },
  {
    kpiId: 'k2',
    code: 'CSAT',
    name: 'Hài lòng',
    unit: 'điểm',
    aggregationType: 'AVG',
    groupName: 'Chất lượng',
    hadPreviousYearTarget: false,
  },
];

describe('PlanAddKpiModalComponent', () => {
  let fixture: ComponentFixture<PlanAddKpiModalComponent>;
  const host = (): HTMLElement => fixture.nativeElement as HTMLElement;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [PlanAddKpiModalComponent],
    }).compileComponents();
    TestBed.inject(I18nService).setLanguage('vi');
    fixture = TestBed.createComponent(PlanAddKpiModalComponent);
    fixture.componentRef.setInput('year', 2027);
    fixture.componentRef.setInput('catalog', catalog);
    fixture.componentRef.setInput('planCodes', ['DU_NO']);
    fixture.detectChanges();
  });

  /** Sets an input's value the way the user types it. */
  function type(selector: string, value: string): void {
    const input = host().querySelector<HTMLInputElement>(selector)!;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
  }

  it('emits the picked catalogue KPIs', () => {
    const emit = spyOn(fixture.componentInstance.addCatalog, 'emit');
    const boxes = host().querySelectorAll<HTMLInputElement>('.list input[type="checkbox"]');
    boxes[1].click();
    fixture.detectChanges();
    host().querySelector<HTMLButtonElement>('.side:first-child .foot .button-primary')!.click();
    expect(emit).toHaveBeenCalledWith(['k2']);
  });

  it('blocks a draft KPI code that is in the catalogue or already on the plan', () => {
    type('.side:last-child .field:nth-of-type(1) input', 'du_no');
    expect(host().querySelector('.side:last-child .field small')!.classList).toContain('bad');
    type('.side:last-child .field:nth-of-type(1) input', 'CSAT');
    expect(host().querySelector('.side:last-child .field small')!.classList).toContain('bad');
  });

  it('creates a draft KPI with an upper-case code and no catalogue write', () => {
    const emit = spyOn(fixture.componentInstance.addTemp, 'emit');
    type('.side:last-child .field:nth-of-type(1) input', 'kpi_fx_sales');
    type('.side:last-child .field:nth-of-type(2) input', 'Doanh số ngoại tệ');
    host().querySelector<HTMLButtonElement>('.side:last-child .foot .button-primary')!.click();
    expect(emit).toHaveBeenCalledWith(
      jasmine.objectContaining({
        code: 'KPI_FX_SALES',
        name: 'Doanh số ngoại tệ',
        aggregationType: 'SUM',
      }),
    );
  });

  it('keeps the draft button disabled until the name is entered', () => {
    type('.side:last-child .field:nth-of-type(1) input', 'KPI_NEW');
    const button = host().querySelector<HTMLButtonElement>(
      '.side:last-child .foot .button-primary',
    )!;
    expect(button.disabled).toBeTrue();
  });
});
