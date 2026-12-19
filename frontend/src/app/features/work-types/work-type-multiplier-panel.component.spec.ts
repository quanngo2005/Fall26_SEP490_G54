import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { I18nService } from '../../core/i18n/i18n.service';
import { WorkTypeMultiplierPanelComponent } from './work-type-multiplier-panel.component';

describe('WorkTypeMultiplierPanelComponent', () => {
  it('submits a multiplier request and reloads its history', () => {
    TestBed.configureTestingModule({
      imports: [WorkTypeMultiplierPanelComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    TestBed.inject(I18nService).setLanguage('vi');
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(WorkTypeMultiplierPanelComponent);
    fixture.componentRef.setInput('canManage', true);
    fixture.componentRef.setInput('workType', {
      id: 'w1',
      code: 'WT',
      name: 'Work',
      productCode: 'P1',
      status: 'ACTIVE',
      createdAt: '2026-01-01T00:00:00Z',
      description: null,
      kpis: [
        {
          kpiDefinitionId: 'k1',
          kpiCode: 'K1',
          kpiName: 'KPI',
          isRequired: true,
          multiplier: 1,
          effectiveFrom: '2026-01-01',
          effectiveTo: null,
        },
      ],
    });
    fixture.detectChanges();
    const url = `${environment.apiUrl}/work-types/w1/multiplier-requests`;
    http.expectOne(url).flush({ success: true, data: [] });
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    const select = root.querySelector<HTMLSelectElement>('#multiplier-kpi')!;
    select.value = 'k1|2026-01-01';
    select.dispatchEvent(new Event('change'));
    const value = root.querySelector<HTMLInputElement>('#multiplier-value')!;
    value.value = '1.5';
    value.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    root.querySelector<HTMLButtonElement>('.button-primary')!.click();
    const request = http.expectOne(url);
    expect(request.request.body).toEqual({
      kpiDefinitionId: 'k1',
      effectiveFrom: '2026-01-01',
      proposedMultiplier: 1.5,
    });
    request.flush({ success: true, data: { id: 'r1' } });
    http.expectOne(url).flush({ success: true, data: [] });
    http.verify();
  });

  it('asks for approval confirmation and reloads the queue after a stale conflict', () => {
    TestBed.configureTestingModule({
      imports: [WorkTypeMultiplierPanelComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    TestBed.inject(I18nService).setLanguage('vi');
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(WorkTypeMultiplierPanelComponent);
    fixture.componentRef.setInput('queue', true);
    fixture.detectChanges();
    const base = `${environment.apiUrl}/work-types`;
    const queue = () => http.expectOne((req) => req.url === `${base}/multiplier-requests`);
    queue().flush({
      success: true,
      data: [
        {
          id: 'r1',
          workTypeId: 'w1',
          workTypeCode: 'WT',
          workTypeName: 'Work',
          productCode: 'P1',
          kpiDefinitionId: 'k1',
          kpiCode: 'K1',
          kpiName: 'KPI',
          effectiveFrom: '2026-01-01',
          effectiveTo: null,
          originalMultiplier: 1,
          proposedMultiplier: 2,
          status: 'PENDING_APPROVAL',
          reason: null,
        },
      ],
    });
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    const button = (label: string) =>
      Array.from(root.querySelectorAll('button')).find(
        (item) => item.textContent?.trim() === label,
      )!;
    button('Duyệt').click();
    fixture.detectChanges();
    expect(root.textContent).toContain('Duyệt hệ số đề xuất cho khoảng hiệu lực này?');
    button('Xác nhận duyệt').click();
    http
      .expectOne(`${base}/w1/multiplier-requests/r1/approve`)
      .flush({}, { status: 409, statusText: 'Conflict' });
    queue().flush({ success: true, data: [] });
    fixture.detectChanges();
    expect(root.textContent).toContain('Đề xuất hoặc cấu hình đã thay đổi');
    expect(root.textContent).toContain('Chưa có đề xuất.');
    http.verify();
  });
});
