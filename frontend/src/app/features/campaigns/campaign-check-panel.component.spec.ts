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
    expect(root.querySelector('.head')?.textContent).toContain('2 lỗi chặn · 1 cảnh báo');
    expect(rows[1].textContent).toContain('2 người có chức danh không hợp loại việc');
    expect(rows[1].textContent).toContain('An (QA), Bình');
    expect(rows[2].classList).toContain('is-warning');
    expect(root.querySelector('.waiting')).not.toBeNull();
    expect(root.querySelector('.passed')).toBeNull();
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

  it('says what passed, with or without warnings, in the chosen language', () => {
    const { fixture, root } = open([], true);
    expect(root.querySelector('.passed')?.textContent).toContain('Đạt hết');
    expect(root.querySelector('.waiting')).toBeNull();

    fixture.componentRef.setInput('issues', [issue('PARTICIPANT_NO_KPI_TARGET', false, 'An')]);
    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();
    expect(root.querySelector('.passed')?.textContent).toContain('No blocking issue');
    expect(root.textContent).toContain('No personal target for this KPI: 1');
  });
});
