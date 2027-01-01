import { TestBed } from '@angular/core/testing';
import { CampaignApprovalIssue, CampaignIssueCode } from '../../core/campaign.models';
import { I18nService } from '../../core/i18n/i18n.service';
import { CampaignCheckPanelComponent } from './campaign-check-panel.component';

const issue = (
  code: CampaignIssueCode,
  isBlocking: boolean,
  employeeName: string | null = null,
  jobPositionTitle: string | null = null,
): CampaignApprovalIssue => ({
  code,
  isBlocking,
  employeeId: employeeName,
  employeeName,
  jobPositionTitle,
});

describe('CampaignCheckPanelComponent', () => {
  const open = (issues: CampaignApprovalIssue[], showWaiting = false) => {
    const fixture = TestBed.createComponent(CampaignCheckPanelComponent);
    fixture.componentRef.setInput('issues', issues);
    fixture.componentRef.setInput('showWaiting', showWaiting);
    fixture.detectChanges();
    return { fixture, root: fixture.nativeElement as HTMLElement };
  };

  beforeEach(() => TestBed.inject(I18nService).setLanguage('vi'));

  it('groups people under one issue and counts kinds, not people', () => {
    const { root } = open(
      [
        issue('TARGET_MISSING', true),
        issue('POSITION_MISMATCH', true, 'An', 'QA'),
        issue('POSITION_MISMATCH', true, 'Bình'),
        issue('PARTICIPANT_NO_KPI_TARGET', false, 'Chi'),
      ],
      true,
    );

    const rows = root.querySelectorAll('.issue');
    expect(rows.length).toBe(3);
    expect(root.querySelector('.head')?.textContent).toMatch(/2 lỗi chặn\s*1 cảnh báo/);
    expect(rows[1].textContent).toContain('Chức danh không hợp sản phẩm');
    expect(rows[1].textContent).toContain('An (QA), Bình');
    expect(rows[2].classList).toContain('is-warning');
    expect(root.querySelector('.waiting')).not.toBeNull();
  });

  it('shortens a long list of people until asked for all', () => {
    const { fixture, root } = open(
      ['An', 'Bình', 'Chi', 'Dũng', 'Hà'].map((name) =>
        issue('PARTICIPANT_NO_KPI_TARGET', false, name),
      ),
    );

    expect(root.textContent).not.toContain('Dũng');
    const more = root.querySelector('button')!;
    expect(more.textContent).toContain('và 2 người khác');
    more.click();
    fixture.detectChanges();

    expect(root.textContent).toContain('An, Bình, Chi, Dũng, Hà');
    expect(root.querySelector('button')).toBeNull();
  });

  it('says all checks passed only when there is no issue, in the chosen language', () => {
    const { fixture, root } = open([], true);
    expect(root.querySelector('.head')?.textContent).toContain('Đạt hết');
    expect(root.querySelector('.waiting')).toBeNull();

    fixture.componentRef.setInput('issues', [issue('PARTICIPANT_NO_KPI_TARGET', false, 'An')]);
    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();
    expect(root.querySelector('.head')?.textContent).toContain('Warnings: 1');
    expect(root.querySelector('.head')?.textContent).not.toContain('All passed');
    expect(root.textContent).toContain('No personal target');
  });
});
