import { Component } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { I18nService } from '../../core/i18n/i18n.service';
import { CounterState, QueueService } from '../../core/queue.service';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { QueueCounterComponent } from './queue-counter.component';

@Component({ selector: 'app-header', standalone: true, template: '' })
class StubHeaderComponent {}

@Component({ selector: 'app-sidebar', standalone: true, template: '' })
class StubSidebarComponent {}

describe('QueueCounterComponent', () => {
  let component: QueueCounterComponent;
  let fixture: ComponentFixture<QueueCounterComponent>;
  let queueApi: jasmine.SpyObj<QueueService>;
  let i18n: I18nService;

  const activeState: CounterState = {
    counter: 2,
    serverTime: '2026-12-05T08:10:00Z',
    options: ['GIAO_DICH', 'MO_TAI_KHOAN'],
    visit: {
      id: 'visit-1',
      number: 'A005',
      service: 'account',
      state: 'called',
      calledAt: '2026-12-05T08:08:30Z',
      workType: null,
      workId: null,
    },
  };

  beforeEach(async () => {
    queueApi = jasmine.createSpyObj<QueueService>('QueueService', ['state', 'command']);
    queueApi.state.and.returnValue(of(activeState));
    queueApi.command.and.returnValue(
      of({
        ...activeState,
        visit: { ...activeState.visit!, state: 'serving', workType: 'MO_TAI_KHOAN' },
      }),
    );

    await TestBed.configureTestingModule({
      imports: [QueueCounterComponent],
      providers: [provideRouter([]), { provide: QueueService, useValue: queueApi }, I18nService],
    })
      .overrideComponent(QueueCounterComponent, {
        remove: { imports: [HeaderComponent, SidebarComponent] },
        add: { imports: [StubHeaderComponent, StubSidebarComponent] },
      })
      .compileComponents();

    i18n = TestBed.inject(I18nService);
    i18n.setLanguage('vi');
    fixture = TestBed.createComponent(QueueCounterComponent);
    component = fixture.componentInstance;
    await component.refresh();
    fixture.detectChanges();
  });

  afterEach(() => {
    fixture.destroy();
  });

  it('loads counter state, filters allowed work types, computes elapsed time, and switches VI/EN', () => {
    expect(component.state()?.counter).toBe(2);
    expect(component.types('account')).toEqual(['MO_TAI_KHOAN']);
    expect(component.types('card')).toEqual([]);
    expect(component.elapsed('2026-12-05T08:08:30Z')).toBe('1:30');

    i18n.setLanguage('en');
    fixture.detectChanges();
    expect(component.localization.queue).toBeDefined();
  });

  it('sends commands and reuses requestId on retry after QUEUE_EMPTY or NO_FREE_COUNTER errors', async () => {
    await component.act('start');
    expect(queueApi.command).toHaveBeenCalled();
    expect(component.state()?.visit?.state).toBe('serving');

    queueApi.command.and.returnValue(
      throwError(
        () =>
          new HttpErrorResponse({
            status: 409,
            error: { errorCode: 'QUEUE_EMPTY' },
          }),
      ),
    );
    await component.act('next');
    expect(component.message()).toBe('emptyQueue');
    const firstRequestId = queueApi.command.calls.mostRecent().args[0].requestId;

    queueApi.command.and.returnValue(
      throwError(
        () =>
          new HttpErrorResponse({
            status: 409,
            error: { errorCode: 'NO_FREE_COUNTER' },
          }),
      ),
    );
    await component.act('next');
    expect(component.message()).toBe('noDesk');
    expect(queueApi.command.calls.mostRecent().args[0].requestId).toBe(firstRequestId);
  });
});
