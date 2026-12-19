import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { AppealCreateModalComponent } from './appeal-create-modal.component';

describe('AppealCreateModalComponent', () => {
  let http: HttpTestingController;
  const evalId = '00000000-0000-0000-0000-000000000001';

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [AppealCreateModalComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('loads eligible works and risk events on init', () => {
    const fixture = TestBed.createComponent(AppealCreateModalComponent);
    fixture.componentRef.setInput('evaluationId', evalId);
    fixture.detectChanges();

    http
      .expectOne(`${environment.apiUrl}/evaluations/${evalId}/appeals/eligible-works`)
      .flush({ success: true, data: [] });
    http
      .expectOne(`${environment.apiUrl}/evaluations/${evalId}/appeals/eligible-risk-events`)
      .flush({ success: true, data: [] });

    fixture.detectChanges();
    expect(fixture.componentInstance).toBeTruthy();
  });
});
