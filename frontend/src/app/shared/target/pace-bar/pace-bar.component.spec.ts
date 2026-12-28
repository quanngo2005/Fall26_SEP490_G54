import { TestBed } from '@angular/core/testing';
import { I18nService } from '../../../core/i18n/i18n.service';
import { PaceBarComponent } from './pace-bar.component';

describe('PaceBarComponent', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        {
          provide: I18nService,
          useValue: jasmine.createSpyObj('I18nService', ['formatNumber'], {
            localization: new I18nService().localization,
          }),
        },
      ],
    });
    (TestBed.inject(I18nService).formatNumber as jasmine.Spy).and.callFake((v: number) =>
      String(v),
    );
  });

  const render = (inputs: Record<string, unknown>) => {
    const fixture = TestBed.createComponent(PaceBarComponent);
    for (const [key, value] of Object.entries(inputs)) {
      fixture.componentRef.setInput(key, value);
    }
    fixture.detectChanges();
    return fixture;
  };

  it('is colored by the status it is given and marks the expected pace', () => {
    const element = render({ status: 'AT_RISK', progressPercent: 43, expectedPacePercent: 48 })
      .nativeElement as HTMLElement;
    expect(element.querySelector('.pace-bar')?.classList).toContain('is-at_risk');
    expect(element.querySelector<HTMLElement>('.tick')?.style.left).toBe('48%');
    expect(element.querySelector('.caption')?.textContent?.trim()).toBe('43%');
  });

  it('shows a dash and no tick when the figures are unknown', () => {
    const element = render({ status: 'NO_DATA', progressPercent: null, expectedPacePercent: null })
      .nativeElement as HTMLElement;
    expect(element.querySelector('.tick')).toBeNull();
    expect(element.querySelector('.caption')?.textContent?.trim()).toBe('—');
  });

  it('shows a level instead of a tick for a balance KPI', () => {
    const element = render({ kind: 'BALANCE', balanceLevelPercent: 92 })
      .nativeElement as HTMLElement;
    expect(element.querySelector('.tick')).toBeNull();
    expect(element.textContent).toContain('Mức 92%');
  });

  it('shows an above-threshold check for a ratio KPI', () => {
    const element = render({ kind: 'RATIO', ratioAboveThreshold: true })
      .nativeElement as HTMLElement;
    expect(element.querySelector('.track')).toBeNull();
    expect(element.querySelector('.ratio-status')?.classList).toContain('is-above');
    expect(element.textContent).toContain('Đạt ngưỡng');
  });
});
