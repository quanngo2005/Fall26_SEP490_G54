import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { BusinessObjectivesPageComponent } from './business-objectives-page.component';

describe('BusinessObjectivesPageComponent', () => {
  it('renders the business objectives page title', () => {
    TestBed.configureTestingModule({
      imports: [BusinessObjectivesPageComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        {
          provide: AuthService,
          useValue: {
            currentUser: () => null,
            logout: () => undefined,
            isAuthenticated: () => true,
          },
        },
      ],
    });
    const fixture = TestBed.createComponent(BusinessObjectivesPageComponent);
    fixture.detectChanges();
    const title = (fixture.nativeElement as HTMLElement).querySelector('h1');
    expect(title?.textContent?.trim()).toBeTruthy();
  });
});
