import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { CampaignDetail } from '../../core/campaign.models';
import { CampaignService } from '../../core/campaign.service';
import { I18nService } from '../../core/i18n/i18n.service';
import { CampaignRejectModalComponent } from './campaign-reject-modal.component';

const plan = (customerTotal: number) =>
  ({ id: 'c1', code: 'CMP-1', metrics: { customerTotal } }) as unknown as CampaignDetail;

describe('CampaignRejectModalComponent', () => {
  const api = { decide: jasmine.createSpy('decide') };

  const open = async (customers = 0) => {
    const fixture = TestBed.createComponent(CampaignRejectModalComponent);
    fixture.componentRef.setInput('campaign', plan(customers));
    const rejected = jasmine.createSpy('rejected');
    fixture.componentInstance.rejected.subscribe(rejected);
    fixture.detectChanges();
    await fixture.whenStable();
    const root: HTMLElement = fixture.nativeElement;
    const submit = async (reason: string) => {
      const input = root.querySelector('textarea')!;
      input.value = reason;
      input.dispatchEvent(new Event('input'));
      root.querySelector<HTMLButtonElement>('.button-danger')!.click();
      fixture.detectChanges();
      await fixture.whenStable();
    };
    return { root, rejected, submit };
  };

  beforeEach(() => {
    api.decide.calls.reset();
    api.decide.and.returnValue(of({}));
    TestBed.configureTestingModule({
      imports: [CampaignRejectModalComponent],
      providers: [{ provide: CampaignService, useValue: api }],
    });
    TestBed.inject(I18nService).setLanguage('vi');
  });

  it('warns how many customers are cancelled with the plan', async () => {
    expect((await open(150)).root.textContent).toContain('hủy cùng 150 khách');
    expect((await open(0)).root.textContent).toContain('Kế hoạch bị hủy. Không mở lại được.');
  });

  it('needs a reason that is not blank', async () => {
    const { root, rejected, submit } = await open();

    await submit('   ');
    expect(root.querySelector('.field-error')?.textContent).toContain('Nhập lý do.');
    expect(api.decide).not.toHaveBeenCalled();

    await submit(' Thiếu chỉ tiêu ');
    expect(api.decide).toHaveBeenCalledOnceWith('c1', {
      decision: 'REJECT',
      note: 'Thiếu chỉ tiêu',
    });
    expect(rejected).toHaveBeenCalledTimes(1);
  });

  it('stays open with the server message when rejecting fails', async () => {
    api.decide.and.returnValue(
      throwError(() => new HttpErrorResponse({ status: 409, error: { message: 'Đã được duyệt' } })),
    );
    const { root, rejected, submit } = await open();

    await submit('Thiếu chỉ tiêu');

    expect(root.textContent).toContain('Đã được duyệt');
    expect(rejected).not.toHaveBeenCalled();
    expect(root.querySelector<HTMLButtonElement>('.button-danger')!.disabled).toBeFalse();
  });
});
