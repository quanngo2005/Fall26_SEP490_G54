import { TestBed } from '@angular/core/testing';
import { I18nService } from '../../core/i18n/i18n.service';
import { CampaignStatusBadgeComponent } from './campaign-status-badge.component';

describe('CampaignStatusBadgeComponent', () => {
  it('shows an icon and the status in words, in the chosen language', () => {
    const i18n = TestBed.inject(I18nService);
    i18n.setLanguage('vi');
    const fixture = TestBed.createComponent(CampaignStatusBadgeComponent);
    fixture.componentRef.setInput('status', 'RUNNING');
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('svg')).not.toBeNull();
    expect(fixture.nativeElement.textContent).toContain('Đang chạy');

    i18n.setLanguage('en');
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Running');
  });
});
