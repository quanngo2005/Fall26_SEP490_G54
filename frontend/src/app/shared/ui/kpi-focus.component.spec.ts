import { ComponentFixture, TestBed } from '@angular/core/testing';
import { KpiFocusComponent } from './kpi-focus.component';

describe('KpiFocusComponent', () => {
  let fixture: ComponentFixture<KpiFocusComponent>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [KpiFocusComponent] }).compileComponents();
    fixture = TestBed.createComponent(KpiFocusComponent);
    fixture.componentRef.setInput('title', 'Focus KPIs');
  });

  it('renders nothing without focus KPIs', () => {
    fixture.componentRef.setInput('kpis', []);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.focus-kpi-panel')).toBeNull();
  });

  it('lists each focus KPI under the title', () => {
    fixture.componentRef.setInput('kpis', [{ id: 'k1', code: 'K01', name: 'Revenue' }]);
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    expect(root.querySelector('.side-card-title')?.textContent).toContain('Focus KPIs');
    expect(root.querySelector('.focus-kpi-chip')?.textContent).toContain('K01');
  });
});
