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
    fixture.detectChanges();
  });

  it('emits the picked catalogue KPIs', () => {
    const emit = spyOn(fixture.componentInstance.addCatalog, 'emit');
    const boxes = host().querySelectorAll<HTMLInputElement>('.list input[type="checkbox"]');
    boxes[1].click();
    fixture.detectChanges();
    host().querySelector<HTMLButtonElement>('.foot .button-primary')!.click();
    expect(emit).toHaveBeenCalledWith(['k2']);
  });
});
