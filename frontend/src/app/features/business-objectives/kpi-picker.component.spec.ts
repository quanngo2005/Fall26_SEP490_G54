import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { KpiPickerComponent } from './kpi-picker.component';

describe('KpiPickerComponent', () => {
  it('locks existing links and sends selections sequentially, preserving failures', async () => {
    TestBed.configureTestingModule({
      imports: [KpiPickerComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    const fixture = TestBed.createComponent(KpiPickerComponent);
    fixture.componentRef.setInput('objectiveId', 'obj');
    fixture.componentRef.setInput('linked', [
      { kpiDefinitionId: '1', kpiCode: 'K1', kpiName: 'One', unit: 'VND' },
    ]);
    fixture.detectChanges();
    await fixture.whenStable();
    const http = TestBed.inject(HttpTestingController);
    const url = `${environment.apiUrl}/business-objectives/obj/kpis`;
    http.expectOne(`${url}/available`).flush({
      success: true,
      data: [
        { id: '1', code: 'K1', name: 'One', unit: 'VND' },
        { id: '2', code: 'K2', name: 'Two', unit: 'VND' },
        { id: '3', code: 'K3', name: 'Three', unit: 'VND' },
      ],
    });
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    const boxes = root.querySelectorAll<HTMLInputElement>('input[type=checkbox]');
    expect(boxes[0].disabled).toBeTrue();
    boxes[1].click();
    boxes[2].click();
    fixture.detectChanges();
    const buttons = Array.from(root.querySelectorAll('button'));
    buttons.find((button) => button.textContent?.includes('Gắn KPI 2'))?.click();
    const first = http.expectOne({ method: 'POST', url });
    expect(first.request.body.kpiDefinitionId).toBe('2');
    first.flush({ success: true, data: { kpiDefinitionId: '2' } });
    const second = http.expectOne({ method: 'POST', url });
    expect(second.request.body.kpiDefinitionId).toBe('3');
    second.flush({ message: 'Conflict' }, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    expect(root.textContent).toContain('K3 lỗi: Conflict');
    expect(root.textContent).toContain('Đã gắn 1/2 KPI');
    http.verify();
  });
});
