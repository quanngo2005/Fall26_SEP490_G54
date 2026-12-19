import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { I18nService } from '../../core/i18n/i18n.service';
import { ObjectiveDialogComponent } from './objective-dialog.component';

describe('ObjectiveDialogComponent', () => {
  it('auto-generates code on create without requiring manual code input and validates dates', async () => {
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
    expect(root.querySelector('#objective-code')).toBeNull();
    function enter(selector: string, value: string): void {
      const input = root.querySelector(selector) as HTMLInputElement;
      input.value = value;
      input.dispatchEvent(new Event('input'));
    }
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
    const cancel: HTMLButtonElement | null = root.querySelector('footer .button-secondary');
    cancel?.click();
    fixture.detectChanges();
    expect(root.querySelector('[role="alertdialog"]')).not.toBeNull();
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 's', ctrlKey: true }));
    http.expectNone({ method: 'POST', url });

    const i18n = TestBed.inject(I18nService);
    i18n.currentLanguage.set('en');
    fixture.detectChanges();
    expect(root.querySelector('#objective-discard-title')?.textContent).toContain(
      'Discard changes?',
    );
    expect(root.querySelector('.modal-close')?.getAttribute('aria-label')).toBe('Close');
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    fixture.detectChanges();
    expect(root.querySelector('[role="alertdialog"]')).toBeNull();
    expect(root.querySelector('button[type="submit"]')?.textContent?.trim()).toBe('Save');
    root.querySelector('form')?.dispatchEvent(new Event('submit'));
    const request = http.expectOne({ method: 'POST', url });
    fixture.detectChanges();
    expect(root.querySelector('button[type="submit"]')?.textContent?.trim()).toBe('Saving…');
    expect(request.request.body.code).toBe('');
    expect(request.request.body.status).toBeUndefined();
    request.flush({ success: true, data: { id: '1', code: 'OBJ-2026-001' } });
    http.verify();
  });

  it('sends selected branchId when creating a branch-scoped objective', async () => {
    TestBed.configureTestingModule({
      imports: [ObjectiveDialogComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    const fixture = TestBed.createComponent(ObjectiveDialogComponent);
    fixture.componentInstance.branches = [
      {
        id: 'b-pc',
        code: 'CN-HN',
        name: 'Chi nhánh Phố Cổ',
        levelType: 'BRANCH',
        status: 'ACTIVE',
      } as never,
      {
        id: 'b-hl',
        code: 'CN-HL',
        name: 'Chi nhánh Hoà Lạc',
        levelType: 'BRANCH',
        status: 'ACTIVE',
      } as never,
    ];
    fixture.detectChanges();
    await fixture.whenStable();
    const http = TestBed.inject(HttpTestingController);
    const url = `${environment.apiUrl}/business-objectives`;
    http.expectOne(url).flush({ success: true, data: [] });
    fixture.detectChanges();

    const root: HTMLElement = fixture.nativeElement;
    const branchSelect = root.querySelector('#objective-branch') as HTMLSelectElement;
    expect(branchSelect).not.toBeNull();
    const setInput = (selector: string, value: string) => {
      const input = root.querySelector(selector) as HTMLInputElement;
      input.value = value;
      input.dispatchEvent(new Event('input'));
    };
    setInput('#objective-name', 'Mục tiêu Hoà Lạc');
    setInput('#objective-start', '2026-01-01');
    setInput('#objective-end', '2026-12-31');
    branchSelect.selectedIndex = 2; // Chi nhánh Hoà Lạc
    branchSelect.dispatchEvent(new Event('change'));
    fixture.detectChanges();

    root.querySelector('form')?.dispatchEvent(new Event('submit'));
    const request = http.expectOne({ method: 'POST', url });
    expect(request.request.body.branchId).toBe('b-hl');
    request.flush({ success: true, data: { id: '2', code: 'OBJ-2026-002', branchId: 'b-hl' } });
    http.verify();
  });
});
