import { ComponentFixture, TestBed } from '@angular/core/testing';
import { FocusKpiSummary } from '../../../../core/evaluation.models';
import { RankingFocusKpiCardComponent } from './ranking-focus-kpi-card.component';

describe('RankingFocusKpiCardComponent', () => {
  let component: RankingFocusKpiCardComponent;
  let fixture: ComponentFixture<RankingFocusKpiCardComponent>;

  const focusKpis: FocusKpiSummary[] = [
    { id: 'k-1', code: 'KPI_NFI', name: 'Thu nhập thuần từ dịch vụ (NFI)', unit: 'VND' },
    { id: 'k-2', code: 'KPI_CASA', name: 'CASA tăng ròng', unit: 'VND' },
  ];

  const availableKpis: FocusKpiSummary[] = [
    { id: 'k-1', code: 'KPI_NFI', name: 'Thu nhập thuần từ dịch vụ (NFI)', unit: 'VND' },
    { id: 'k-2', code: 'KPI_CASA', name: 'CASA tăng ròng', unit: 'VND' },
  ];

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [RankingFocusKpiCardComponent],
    }).compileComponents();

    fixture = TestBed.createComponent(RankingFocusKpiCardComponent);
    component = fixture.componentInstance;
  });

  it('renders focus KPI chips and default badge count in read-only mode', () => {
    fixture.componentRef.setInput('kpis', focusKpis);
    fixture.detectChanges();

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('KPI Trọng tâm của Kỳ');
    expect(text).toContain('2 KPI');
    expect(text).toContain('KPI_NFI');
    expect(text).toContain('CASA tăng ròng');
    expect(fixture.nativeElement.querySelector('.focus-kpi-card-standalone')).toBeTruthy();
  });

  it('renders empty state text when no focus KPIs are provided', () => {
    fixture.componentRef.setInput('kpis', []);
    fixture.componentRef.setInput('emptyText', 'Chưa có KPI trọng tâm.');
    fixture.componentRef.setInput('embedded', true);
    fixture.detectChanges();

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Chưa có KPI trọng tâm.');
    expect(fixture.nativeElement.querySelector('.focus-kpi-card-standalone')).toBeFalsy();
  });

  it('emits editStart, toggleKpi, editSave, and editCancel in editable mode', () => {
    const startSpy = spyOn(component.editStart, 'emit');
    const toggleSpy = spyOn(component.toggleKpi, 'emit');
    const saveSpy = spyOn(component.editSave, 'emit');
    const cancelSpy = spyOn(component.editCancel, 'emit');

    fixture.componentRef.setInput('editable', true);
    fixture.componentRef.setInput('editing', false);
    fixture.componentRef.setInput('kpis', focusKpis);
    fixture.detectChanges();

    const editBtn = fixture.nativeElement.querySelector('.focus-kpi-add-btn') as HTMLButtonElement;
    expect(editBtn.textContent?.trim()).toBe('+');
    editBtn.click();
    expect(startSpy).toHaveBeenCalled();

    // When disabled (locked period), edit button is hidden
    fixture.componentRef.setInput('disabled', true);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.focus-kpi-add-btn')).toBeNull();
    fixture.componentRef.setInput('disabled', false);
    fixture.detectChanges();

    fixture.componentRef.setInput('editing', true);
    fixture.componentRef.setInput('availableKpis', availableKpis);
    fixture.componentRef.setInput('selectedKpiIds', ['k-1']);
    fixture.detectChanges();

    expect(component.isSelected('k-1')).toBeTrue();
    expect(component.isSelected('k-2')).toBeFalse();

    const checkboxes = fixture.nativeElement.querySelectorAll('input[type="checkbox"]');
    expect(checkboxes.length).toBe(2);
    (checkboxes[1] as HTMLInputElement).dispatchEvent(new Event('change'));
    expect(toggleSpy).toHaveBeenCalledWith('k-2');

    const buttons = Array.from(
      fixture.nativeElement.querySelectorAll('button'),
    ) as HTMLButtonElement[];
    buttons[0].click();
    expect(cancelSpy).toHaveBeenCalled();
    buttons[1].click();
    expect(saveSpy).toHaveBeenCalled();
  });
});
