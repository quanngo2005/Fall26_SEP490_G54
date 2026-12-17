import { Component, input } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { LayoutIconComponent } from '../../../../shared/layout/layout-icon.component';
import {
  buildDepartmentTierRows,
  countTiersFromList,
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

  it('builds standardized department tier distribution rows from target ratios and actuals', () => {
    const counts = countTiersFromList(['A1', 'B', 'B', 'B', 'C', null, undefined]);
    expect(counts).toEqual({ A1: 1, A2: 0, A3: 0, B: 3, C: 1 });

    const built = buildDepartmentTierRows(
      { a1Percent: 7, a2Percent: 7, a3Percent: 7, bPercent: 60, cPercent: 15 },
      counts,
      5,
      5,
    );
    expect(
      built.map((r) => ({
        tier: r.tier,
        share: r.share,
        actualCount: r.actualCount,
        actualPercent: r.actualPercent,
        isOverTolerance: r.isOverTolerance,
      })),
    ).toEqual([
      { tier: 'A1', share: 7, actualCount: 1, actualPercent: 20, isOverTolerance: true },
      { tier: 'A2', share: 7, actualCount: 0, actualPercent: 0, isOverTolerance: false },
      { tier: 'A3', share: 7, actualCount: 0, actualPercent: 0, isOverTolerance: false },
      { tier: 'B', share: 60, actualCount: 3, actualPercent: 60, isOverTolerance: false },
      { tier: 'C', share: 15, actualCount: 1, actualPercent: 20, isOverTolerance: false },
    ]);
  });
});
