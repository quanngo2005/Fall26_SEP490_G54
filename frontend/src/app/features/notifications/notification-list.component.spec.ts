import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { environment } from '../../../environments/environment';
import { AuthService } from '../../core/auth.service';
import { I18nService } from '../../core/i18n/i18n.service';
import { NotificationItem } from '../../core/notification.models';
import { SidebarConfigurationService } from '../../core/sidebar-configuration.service';
import { of } from 'rxjs';
import { NotificationListComponent } from './notification-list.component';

const item = (id: string, over: Partial<NotificationItem> = {}): NotificationItem => ({
  id,
  type: 'TRANSACTION_MISMATCH',
  severity: 'IMPORTANT',
  title: `Title ${id}`,
  body: `Body ${id}`,
  relatedType: 'WORK',
  relatedId: 'w1',
  senderEmployeeId: null,
  senderName: null,
  createdAt: '2026-11-17T09:00:00Z',
  isRead: false,
  readAt: null,
  ...over,
});

describe('NotificationListComponent', () => {
  let http: HttpTestingController;
  const url = `${environment.apiUrl}/notifications`;
  const envelope = <T>(data: T) => ({ success: true, status: 200, data });
  const page = (items: NotificationItem[], total = items.length) =>
    envelope({ items, totalCount: total, page: 1, pageSize: 20 });
  const user = signal({
    id: 'u1',
    email: 'u@test',
    fullName: 'User',
    roles: ['EMPLOYEE'],
    permissions: ['NOTIFICATION_READ'],
  });

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AuthService, useValue: { currentUser: user.asReadonly() } },
        { provide: SidebarConfigurationService, useValue: { current: () => of([]) } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  function render(perms: string[] = ['NOTIFICATION_READ']) {
    user.update((current) => ({ ...current, permissions: perms }));
    const fixture = TestBed.createComponent(NotificationListComponent);
    fixture.detectChanges();
    return fixture;
  }

  it('loads the inbox and shows unread rows first-class', () => {
    const fixture = render();
    http.expectOne((r) => r.url === url).flush(page([item('a'), item('b', { isRead: true })]));
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;

    expect(root.querySelectorAll('tbody tr').length).toBe(2);
    expect(root.querySelectorAll('tbody tr.is-unread').length).toBe(1);
    expect(root.textContent).toContain('Giao dịch không khớp');
  });

  it('shows an empty state and an error state with retry', () => {
    const fixture = render();
    http.expectOne((r) => r.url === url).flush(page([]));
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Không có thông báo nào.');

    fixture.componentInstance.load();
    http.expectOne((r) => r.url === url).flush({}, { status: 500, statusText: 'Error' });
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.state-error')).not.toBeNull();

    (fixture.nativeElement.querySelector('.state-error button') as HTMLButtonElement).click();
    http.expectOne((r) => r.url === url).flush(page([item('a')]));
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.state-error')).toBeNull();
  });

  it('applies the filters to the request and resets to the first page', () => {
    const fixture = render();
    http.expectOne((r) => r.url === url).flush(page([item('a')], 45));
    const component = fixture.componentInstance;

    component.goToPage(2);
    http
      .expectOne((r) => r.url === url && r.params.get('page') === '2')
      .flush(page([item('b')], 45));

    component.keyword.set(' mã ');
    component.readFilter.set('unread');
    component.typeFilter.set('TRANSACTION_MISMATCH');
    component.severityFilter.set('IMPORTANT');
    component.applyFilters();
    const request = http.expectOne((r) => r.url === url);
    expect(request.request.params.get('page')).toBe('1');
    expect(request.request.params.get('keyword')).toBe('mã');
    expect(request.request.params.get('unread')).toBe('true');
    expect(request.request.params.get('type')).toBe('TRANSACTION_MISMATCH');
    expect(request.request.params.get('severity')).toBe('IMPORTANT');
    request.flush(page([]));

    component.readFilter.set('read');
    component.applyFilters();
    http.expectOne((r) => r.url === url && r.params.get('unread') === 'false').flush(page([]));

    component.clearFilters();
    const cleared = http.expectOne((r) => r.url === url);
    expect(cleared.request.params.has('keyword')).toBeFalse();
    expect(cleared.request.params.has('unread')).toBeFalse();
    cleared.flush(page([]));
  });

  it('opens a notification: marks it read and navigates to the related screen', () => {
    const router = TestBed.inject(Router);
    const navigate = spyOn(router, 'navigate').and.resolveTo(true);
    const fixture = render();
    http.expectOne((r) => r.url === url).flush(page([item('a')]));
    fixture.detectChanges();

    (fixture.nativeElement.querySelector('tbody .ui-action-btn') as HTMLButtonElement).click();
    http.expectOne(`${url}/a/read`).flush(envelope(item('a', { isRead: true })));
    fixture.detectChanges();

    expect(navigate).toHaveBeenCalledWith(['/my-work'], { state: { workId: 'w1' } });
    expect(fixture.nativeElement.querySelectorAll('tbody tr.is-unread').length).toBe(0);
  });

  it('marks all read and reloads', () => {
    const fixture = render();
    http.expectOne((r) => r.url === url).flush(page([item('a')]));
    fixture.componentInstance.markAllRead();
    http.expectOne(`${url}/read-all`).flush(envelope({ count: 1 }));
    http.expectOne((r) => r.url === url).flush(page([item('a', { isRead: true })]));
    expect(fixture.componentInstance.markingAll()).toBeFalse();
  });

  it('hides the send button without the send permission', () => {
    const fixture = render(['NOTIFICATION_READ']);
    http.expectOne((r) => r.url === url).flush(page([]));
    fixture.detectChanges();
    expect(fixture.componentInstance.canSend()).toBeFalse();
    expect(fixture.nativeElement.querySelector('.ui-page-actions .button-primary')).toBeNull();
  });

  it('navigates to the unified announcement composer when the user holds NOTIFICATION_SEND', () => {
    const router = TestBed.inject(Router);
    const navigate = spyOn(router, 'navigate').and.resolveTo(true);
    const fixture = render(['NOTIFICATION_READ', 'notification:send']);
    http.expectOne((r) => r.url === url).flush(page([]));
    fixture.detectChanges();
    const component = fixture.componentInstance;
    expect(component.canSend()).toBeTrue();

    (
      fixture.nativeElement.querySelector('.ui-page-actions .button-primary') as HTMLButtonElement
    ).click();
    expect(navigate).toHaveBeenCalledWith(['/work-announcements'], {
      queryParams: { from: 'notifications' },
    });
  });

  it('hides the mark-read action button on already-read items without a link and removes rows from unread filter', () => {
    const fixture = render(['NOTIFICATION_READ']);
    http
      .expectOne((r) => r.url === url)
      .flush(
        page([
          item('read-no-link', {
            type: 'ANNOUNCEMENT',
            relatedType: null,
            relatedId: null,
            isRead: true,
          }),
          item('unread-no-link', {
            type: 'ANNOUNCEMENT',
            relatedType: null,
            relatedId: null,
            isRead: false,
          }),
        ]),
      );
    fixture.detectChanges();
    const rows = fixture.nativeElement.querySelectorAll('tbody tr');
    expect(rows[0].querySelector('.ui-action-btn')).toBeNull();
    expect(rows[0].querySelector('.action-read-label')?.textContent?.trim()).toBe('Đã đọc');
    expect(rows[1].querySelector('.ui-action-btn')).not.toBeNull();

    // Switching to unread filter and marking read removes the item from the visible list
    fixture.componentInstance.readFilter.set('unread');
    fixture.componentInstance.applyFilters();
    http
      .expectOne((r) => r.url === url && r.params.get('unread') === 'true')
      .flush(
        page([
          item('unread-no-link', {
            type: 'ANNOUNCEMENT',
            relatedType: null,
            relatedId: null,
            isRead: false,
          }),
        ]),
      );
    fixture.detectChanges();

    (fixture.nativeElement.querySelector('tbody .ui-action-btn') as HTMLButtonElement).click();
    http.expectOne(`${url}/unread-no-link/read`).flush(
      envelope(
        item('unread-no-link', {
          type: 'ANNOUNCEMENT',
          relatedType: null,
          relatedId: null,
          isRead: true,
        }),
      ),
    );
    fixture.detectChanges();
    expect(fixture.componentInstance.items().length).toBe(0);
    expect(fixture.componentInstance.totalCount()).toBe(0);
  });

  it('switches quick tabs, narrows type options by group, and opens the detail drawer on row click', () => {
    const router = TestBed.inject(Router);
    const navigate = spyOn(router, 'navigate').and.resolveTo(true);
    const fixture = render(['NOTIFICATION_READ']);
    const first = item('a', { body: 'Nội dung chi tiết đầy đủ để đọc trong drawer.' });
    http.expectOne((r) => r.url === url).flush(page([first]));
    fixture.detectChanges();
    const component = fixture.componentInstance;

    // Quick tab "Chưa đọc" triggers immediate reload with unread=true
    component.selectQuickTab('unread');
    http.expectOne((r) => r.url === url && r.params.get('unread') === 'true').flush(page([first]));

    // Quick tab "Quan trọng" triggers immediate reload with severity=IMPORTANT
    component.selectQuickTab('important');
    http
      .expectOne((r) => r.url === url && r.params.get('severity') === 'IMPORTANT')
      .flush(page([first]));

    // Narrowing by group reduces typeOptions to that group (+ 'all')
    component.onTypeGroupChange('campaign');
    expect(component.typeOptions().map((o) => o.value)).toEqual([
      '',
      'CAMPAIGN_DECIDED',
      'CAMPAIGN_END_REMINDER',
    ]);

    // Clicking a row opens the right drawer and marks the unread item read
    component.selectQuickTab('all');
    http.expectOne((r) => r.url === url && !r.params.has('unread')).flush(page([first]));
    fixture.detectChanges();

    (fixture.nativeElement.querySelector('tbody tr') as HTMLElement).click();
    http.expectOne(`${url}/a/read`).flush(envelope({ ...first, isRead: true }));
    fixture.detectChanges();

    const drawer = fixture.nativeElement.querySelector('.ui-drawer') as HTMLElement;
    expect(drawer).not.toBeNull();
    expect(drawer.textContent).toContain('Nội dung chi tiết đầy đủ để đọc trong drawer.');

    (drawer.querySelector('.ui-drawer-foot .button-primary') as HTMLButtonElement).click();
    expect(navigate).toHaveBeenCalledWith(['/my-work'], { state: { workId: 'w1' } });
    expect(component.selected()).toBeNull();
  });

  it('translates the page live', () => {
    const fixture = render();
    http.expectOne((r) => r.url === url).flush(page([item('a')]));
    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('h1')?.textContent).toContain('Notifications');
    expect(fixture.nativeElement.textContent).toContain('Transaction mismatch');
    TestBed.inject(I18nService).setLanguage('vi');
  });
});
