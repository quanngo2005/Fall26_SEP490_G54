import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { computed } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../environments/environment';
import { BusinessDateService, businessDateInterceptor } from './business-date.service';

describe('BusinessDateService', () => {
  const create = () => {
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([businessDateInterceptor])),
        provideHttpClientTesting(),
      ],
    });
    const date = TestBed.inject(BusinessDateService);
    return {
      date,
      year: computed(() => date.today().getFullYear()),
      answer: (url: string, headers: Record<string, string>) => {
        TestBed.inject(HttpClient).get(url).subscribe();
        TestBed.inject(HttpTestingController).expectOne(url).flush({}, { headers });
      },
    };
  };
  const API = `${environment.apiUrl}/departments`;

  afterEach(() => localStorage.removeItem('g54.businessDate'));

  it('is the pinned demo day of the API, else the day of the computer', () => {
    const { date, year, answer } = create();
    expect(date.today().toDateString()).toBe(new Date().toDateString());

    answer(API, { 'X-Business-Date': '2031-01-18' });
    expect(date.today()).toEqual(new Date(2031, 0, 18));
    expect(year()).toBe(2031);

    // another host says nothing about the day
    answer('https://files.test/logo.svg', {});
    expect(year()).toBe(2031);

    // the API back on the system clock
    answer(API, {});
    expect(year()).toBe(new Date().getFullYear());
  });

  it('starts on the pinned day after a reload', () => {
    create().answer(API, { 'X-Business-Date': '2031-01-18' });

    expect(create().year()).toBe(2031);
  });
});
