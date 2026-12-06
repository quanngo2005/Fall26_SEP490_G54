import { Component } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { I18nService } from '../../core/i18n/i18n.service';
import { Desk, Lobby, QueueService } from '../../core/queue.service';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { QueueLobbyComponent } from './queue-lobby.component';

@Component({ selector: 'app-header', standalone: true, template: '' })
class StubHeaderComponent {}

@Component({ selector: 'app-sidebar', standalone: true, template: '' })
class StubSidebarComponent {}

describe('QueueLobbyComponent', () => {
  let component: QueueLobbyComponent;
  let fixture: ComponentFixture<QueueLobbyComponent>;
  let queueApi: jasmine.SpyObj<QueueService>;
  let i18n: I18nService;

  const sampleDesk: Desk = {
    counter: 1,
    position: 'TELLER',
    employee: 'emp-1',
    locked: false,
    revision: 3,
    services: ['deposit', 'withdrawal'],
    state: 'idle',
    number: null,
    service: null,
    calledAt: null,
  };

  const sampleLobby: Lobby = {
    serverTime: '2026-12-05T08:30:00Z',
    issuedToday: 12,
    waitLimitMinutes: 15,
    serviceLimitMinutes: 20,
    desks: [sampleDesk],
    staff: [{ id: 'emp-1', name: 'Trần Thị Bình', position: 'TELLER' }],
    waiting: [{ number: 'A010', service: 'deposit', issuedAt: '2026-12-05T08:20:00Z' }],
    daily: [
      {
        employee: 'emp-1',
        count: 7,
        waitSeconds: 180,
        serviceSeconds: 300,
        score: 4.8,
        ratings: 5,
      },
    ],
  };

  beforeEach(async () => {
    queueApi = jasmine.createSpyObj<QueueService>('QueueService', ['lobby', 'save']);
    queueApi.lobby.and.returnValue(of(sampleLobby));
    queueApi.save.and.returnValue(of({ ...sampleLobby, issuedToday: 13 }));

    await TestBed.configureTestingModule({
      imports: [QueueLobbyComponent],
      providers: [{ provide: QueueService, useValue: queueApi }, I18nService],
    })
      .overrideComponent(QueueLobbyComponent, {
        remove: { imports: [HeaderComponent, SidebarComponent] },
        add: { imports: [StubHeaderComponent, StubSidebarComponent] },
      })
      .compileComponents();

    i18n = TestBed.inject(I18nService);
    i18n.setLanguage('vi');
    fixture = TestBed.createComponent(QueueLobbyComponent);
    component = fixture.componentInstance;
    await component.refresh();
    fixture.detectChanges();
  });

  afterEach(() => {
    fixture.destroy();
  });

  it('loads lobby metrics, computes waiting minutes, resolves staff names, and supports VI/EN', () => {
    expect(component.lobby()?.issuedToday).toBe(12);
    expect(component.total).toBe(7);
    expect(component.minutes('2026-12-05T08:20:00Z')).toBe(10);
    expect(component.staffName('emp-1')).toBe('Trần Thị Bình');
    expect(component.staffName(null)).toBe(component.localization.queue.unassigned);
    expect(component.choices('SALES')).toContain('advice');
    expect(component.choices('TELLER')).toContain('deposit');

    i18n.setLanguage('en');
    fixture.detectChanges();
    expect(component.staffName(null)).toBe(component.localization.queue.unassigned);
  });

  it('configures desk services, saves updates, and handles 409 stale or offline errors', async () => {
    component.configure(sampleDesk);
    expect(component.edit).not.toBeNull();

    component.toggle(component.edit!, 'deposit');
    expect(component.edit!.services).not.toContain('deposit');
    component.toggle(component.edit!, 'account');
    expect(component.edit!.services).toContain('account');

    await component.save(component.edit!);
    expect(component.notice()).toBe('saved');
    expect(component.edit).toBeNull();

    queueApi.save.and.returnValue(
      throwError(() => new HttpErrorResponse({ status: 409, statusText: 'Conflict' })),
    );
    await component.save(sampleDesk);
    expect(component.notice()).toBe('stale');

    queueApi.lobby.and.returnValue(throwError(() => new Error('offline')));
    await component.refresh();
    expect(component.offline()).toBeTrue();
  });
});
