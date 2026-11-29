import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { ObjectiveDialogComponent } from './objective-dialog.component';

describe('ObjectiveDialogComponent', () => {
  it('validates dates and sends a new objective with no status', async () => {
    TestBed.configureTestingModule({
      imports: [ObjectiveDialogComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    const fixture = TestBed.createComponent(ObjectiveDialogComponent);
    fixture.detectChanges();
    await fixture.whenStable();
    const http = TestBed.inject(HttpTestingController);
    const url = `${environment.apiUrl}/business-objectives`;
    http.expectOne(url).flush({ success: true, data: [] });
    const root: HTMLElement = fixture.nativeElement;
    function enter(selector: string, value: string): void {
      const input = root.querySelector(selector) as HTMLInputElement;
      input.value = value;
      input.dispatchEvent(new Event('input'));
    }
    enter('#objective-code', 'OBJ-TEST');
    enter('#objective-name', 'Test');
    enter('#objective-start', '2026-12-31');
    enter('#objective-end', '2026-01-01');
    fixture.detectChanges();
    root.querySelector('form')?.dispatchEvent(new Event('submit'));
    fixture.detectChanges();
    expect(root.textContent).toContain('Ngày kết thúc phải');
    http.expectNone({ method: 'POST', url });
    enter('#objective-end', '2026-12-31');
    fixture.detectChanges();
    root.querySelector('form')?.dispatchEvent(new Event('submit'));
    const request = http.expectOne({ method: 'POST', url });
    expect(request.request.body.code).toBe('OBJ-TEST');
    expect(request.request.body.status).toBeUndefined();
    request.flush({ success: true, data: { id: '1' } });
    http.verify();
  });
});
