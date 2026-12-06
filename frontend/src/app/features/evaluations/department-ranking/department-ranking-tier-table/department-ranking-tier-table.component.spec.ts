import { Component, input } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { LayoutIconComponent } from '../../../../shared/layout/layout-icon.component';
import {
  DepartmentRankingTierTableComponent,
  RankingBoardTierRow,
} from './department-ranking-tier-table.component';

@Component({ selector: 'app-layout-icon', standalone: true, template: '' })
class StubLayoutIconComponent {
  readonly name = input<string>();
}

describe('DepartmentRankingTierTableComponent', () => {
  let component: DepartmentRankingTierTableComponent;
  let fixture: ComponentFixture<DepartmentRankingTierTableComponent>;

  const rows: RankingBoardTierRow[] = [
    { tier: 'A1', share: 10, headcount: 1, actualCount: 1, isFilled: true },
    { tier: 'B', share: 70, headcount: 7, actualCount: 6, isFilled: false },
    { tier: 'C', share: 20, headcount: null, actualCount: 1, isFilled: true, isFlex: true },
  ];

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [DepartmentRankingTierTableComponent],
    })
      .overrideComponent(DepartmentRankingTierTableComponent, {
        remove: { imports: [LayoutIconComponent] },
        add: { imports: [StubLayoutIconComponent] },
      })
      .compileComponents();

    fixture = TestBed.createComponent(DepartmentRankingTierTableComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('tierTableRows', rows);
    fixture.componentRef.setInput('totalSlots', 10);
    fixture.componentRef.setInput('totalActual', 8);
    fixture.componentRef.setInput('sendBlockers', ['Thiếu lý do điều chỉnh']);
    fixture.componentRef.setInput('canSend', false);
    fixture.componentRef.setInput('editable', true);
    fixture.detectChanges();
  });

  it('renders tier quota rows, blockers, and formats numbers safely', () => {
    expect(component).toBeTruthy();
    expect(fixture.nativeElement.textContent).toContain('A1');
    expect(fixture.nativeElement.textContent).toContain('Thiếu lý do điều chỉnh');
    expect(component.formatNumber(null)).toBe('-');
    expect(component.formatNumber(10, 0)).toBe('10');
    expect(component.tierClass('A2')).toBe('tier-a');
    expect(component.tierClass('B')).toBe('tier-b');
    expect(component.tierClass('C')).toBe('tier-c');
  });

  it('emits parsed non-negative headcount or null on empty input', () => {
    const emitSpy = spyOn(component.headcountChange, 'emit');

    component.onHeadcountInput('A1', {
      target: { value: '3' },
    } as unknown as Event);
    expect(emitSpy).toHaveBeenCalledWith({ tier: 'A1', headcount: 3 });

    component.onHeadcountInput('A1', {
      target: { value: '' },
    } as unknown as Event);
    expect(emitSpy).toHaveBeenCalledWith({ tier: 'A1', headcount: null });
  });
});
