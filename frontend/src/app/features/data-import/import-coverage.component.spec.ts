import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { ImportCoverage } from '../../core/import-history.models';
import { ImportCoverageComponent } from './import-coverage.component';

describe('ImportCoverageComponent', () => {
  let fixture: ComponentFixture<ImportCoverageComponent>;
  let http: HttpTestingController;
  let emitted: (ImportCoverage | null | undefined)[];

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [ImportCoverageComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(ImportCoverageComponent);
    fixture.componentRef.setInput('source', 'TRANSACTION');
    emitted = [];
    fixture.componentInstance.coverageChange.subscribe((value) => emitted.push(value));
    fixture.detectChanges();
  });

  const root = () => fixture.nativeElement as HTMLElement;
  const units = () =>
    http.expectOne((r) => r.url === `${environment.apiUrl}/transaction-imports/departments`);
  const set = async (selector: string, value: string, event: string) => {
    const field = root().querySelector<HTMLInputElement | HTMLSelectElement>(selector)!;
    field.value = value;
    field.dispatchEvent(new Event(event));
    await fixture.whenStable();
    fixture.detectChanges();
  };

  it('emits only a complete pair and flags a half-filled one', async () => {
    const request = units();
    request.flush({ success: true, status: 200, data: [{ id: 'd1', name: 'PGD' }] });
    fixture.detectChanges();
    await fixture.whenStable();

    await set('input', '2027-01-15', 'input');
    expect(emitted.at(-1)).toBeUndefined();
    expect(root().querySelector('[role=alert]')).not.toBeNull();

    await set('select', 'd1', 'change');
    expect(emitted.at(-1)).toEqual({
      dataCompleteThrough: '2027-01-15',
      coveredDepartmentId: 'd1',
    });
    expect(root().querySelector('[role=alert]')).toBeNull();

    await set('input', '', 'input');
    await set('select', '', 'change');
    expect(emitted.at(-1)).toBeNull();
  });

  it('says so when the units cannot be loaded', () => {
    units().flush(null, { status: 500, statusText: 'x' });
    fixture.detectChanges();
    expect(root().querySelector('[role=alert]')?.textContent).toContain('đơn vị');
  });
});
