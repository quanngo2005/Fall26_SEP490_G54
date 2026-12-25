import { TestBed } from '@angular/core/testing';
import { AppealRiskEvent } from '../../../core/appeal.models';
import { I18nService } from '../../../core/i18n/i18n.service';
import { AppealRiskEventSnapshotCardComponent } from './appeal-risk-event-snapshot-card.component';

const mockRisk = (over: Partial<AppealRiskEvent> = {}): AppealRiskEvent => ({
  riskEventId: 'r1',
  code: 'RSK-009',
  eventType: 'COMPLIANCE',
  severity: 'HIGH',
  status: 'ACTIVE',
  description: 'Thiếu chữ ký khách hàng trên hồ sơ.',
  penaltyPoints: 15,
  occurredAt: '2026-10-15T00:00:00+07:00',
  recordedAt: '2026-10-16T08:00:00+07:00',
  recordedByName: 'QA Officer',
  workCode: 'WRK-101',
  ...over,
});

describe('AppealRiskEventSnapshotCardComponent', () => {
  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [AppealRiskEventSnapshotCardComponent],
    }).compileComponents();
    TestBed.inject(I18nService).setLanguage('vi');
  });

  it('renders risk event details and penalty points', () => {
    const fixture = TestBed.createComponent(AppealRiskEventSnapshotCardComponent);
    fixture.componentRef.setInput('riskEvent', mockRisk());
    fixture.detectChanges();

    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('RSK-009');
    expect(text).toContain('HIGH');
    expect(text).toContain('-15');
    expect(text).toContain('Thiếu chữ ký khách hàng');
  });
});
