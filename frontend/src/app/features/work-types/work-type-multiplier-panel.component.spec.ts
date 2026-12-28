import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { I18nService } from '../../core/i18n/i18n.service';
import { WorkTypeMultiplierPanelComponent } from './work-type-multiplier-panel.component';

describe('WorkTypeMultiplierPanelComponent', () => {
  it('auto-selects a single eligible KPI, submits without loading history, and shows confirmation', () => {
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
    http.expectNone(url);
    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelector('#multiplier-kpi')).toBeNull();
    expect(root.querySelector('.mp-assigned-kpi')?.textContent).toContain('K1');
    const value = root.querySelector<HTMLInputElement>('#multiplier-value')!;
    value.value = '1.5';
    value.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    root.querySelector<HTMLButtonElement>('.button-primary')!.click();
    const request = http.expectOne(url);
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({
      kpiDefinitionId: 'k1',
      effectiveFrom: '2026-01-01',
      proposedMultiplier: 1.5,
    });
    request.flush({ success: true, data: { id: 'r1' } });
    fixture.detectChanges();
    expect(root.querySelector('.mp-success')?.textContent).toContain('Đã gửi đề xuất');
    http.verify();
  });

  it('shows the KPI dropdown when multiple eligible KPIs exist', () => {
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
          kpiName: 'KPI 1',
          isRequired: true,
          multiplier: 1,
          effectiveFrom: '2026-01-01',
          effectiveTo: null,
        },
        {
          kpiDefinitionId: 'k2',
          kpiCode: 'K2',
          kpiName: 'KPI 2',
          isRequired: false,
          multiplier: 1.2,
          effectiveFrom: '2026-01-01',
          effectiveTo: null,
        },
      ],
    });
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelector('.mp-assigned-kpi')).toBeNull();
    const select = root.querySelector<HTMLSelectElement>('#multiplier-kpi')!;
    expect(select).not.toBeNull();
    const value = root.querySelector<HTMLInputElement>('#multiplier-value')!;
    value.value = '1.5';
    value.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(root.querySelector<HTMLButtonElement>('.button-primary')!.disabled).toBeTrue();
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
