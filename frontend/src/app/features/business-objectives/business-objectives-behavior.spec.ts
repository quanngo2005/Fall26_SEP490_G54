import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { environment } from '../../../environments/environment';
import { AuthService } from '../../core/auth.service';
import { BusinessObjectivesPageComponent } from './business-objectives-page.component';

describe('Business objectives list and drawer', () => {
  it('shows usage and prevents deletion when referenced', () => {
    TestBed.configureTestingModule({
      imports: [BusinessObjectivesPageComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        {
          provide: AuthService,
          useValue: {
            currentUser: () => ({ permissions: ['OBJECTIVE_MANAGE'] }),
            isAuthenticated: () => true,
          },
        },
      ],
    });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(BusinessObjectivesPageComponent);
    const base = `${environment.apiUrl}/business-objectives`;
    const objective = {
      id: 'test',
      code: 'OBJ-1',
      name: 'Example',
      description: null,
      parentObjectiveId: null,
      startDate: '2026-01-01',
      endDate: '2026-12-31',
      status: 'ACTIVE',
      updatedAt: '2026-01-01T00:00:00Z',
    };
    http.expectOne(base).flush({ success: true, data: [objective] });
    fixture.detectChanges();
    const row = fixture.nativeElement.querySelector('tbody tr') as HTMLTableRowElement;
    row.click();
    http.expectOne(`${base}/test`).flush({
      success: true,
      data: {
        objective,
        usage: { kpiCount: 0, targetCount: 0, campaignCount: 0, childObjectiveCount: 1 },
        kpis: [],
      },
    });
    fixture.detectChanges();
    const buttons = Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('button'));
    expect(
      buttons.find((button) => button.textContent?.trim() === 'Gắn KPI')?.disabled,
    ).toBeFalse();
    buttons.find((button) => button.textContent?.trim() === 'Xóa')?.click();
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Không thể xóa');
    http.expectNone({ method: 'DELETE', url: `${base}/test` });

    // Clicking the selected row a second time collapses the detail drawer.
    row.click();
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).querySelector('aside.ui-drawer')).toBeNull();
  });
});
