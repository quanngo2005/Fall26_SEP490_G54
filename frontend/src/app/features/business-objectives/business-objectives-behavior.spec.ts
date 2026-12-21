import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { environment } from '../../../environments/environment';
import { AuthService } from '../../core/auth.service';
import { I18nService } from '../../core/i18n/i18n.service';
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
      branchId: 'b-hl',
      branchCode: 'CN-HL',
      branchName: 'Hoà Lạc',
      startDate: '2026-01-01',
      endDate: '2026-12-31',
      status: 'ACTIVE',
      updatedAt: '2026-01-01T00:00:00Z',
    };
    http
      .expectOne((r) => r.url === `${environment.apiUrl}/departments`)
      .flush({
        success: true,
        data: {
          items: [
            {
              id: 'b-pc',
              code: 'CN-HN',
              name: 'Phố Cổ',
              levelType: 'BRANCH',
              status: 'ACTIVE',
            },
            {
              id: 'b-hl',
              code: 'CN-HL',
              name: 'Hoà Lạc',
              levelType: 'BRANCH',
              status: 'ACTIVE',
            },
            {
              id: 'b-hq',
              code: 'HQ',
              name: 'Hội sở',
              levelType: 'BRANCH',
              status: 'ACTIVE',
            },
          ],
          totalCount: 3,
          page: 1,
          pageSize: 100,
        },
      });
    http.expectOne(base).flush({ success: true, data: [objective] });
    fixture.detectChanges();
    const row = fixture.nativeElement.querySelector('tbody tr') as HTMLTableRowElement;
    expect(row.textContent).toContain('Hoà Lạc');
    const branchOptions = Array.from(
      (fixture.nativeElement as HTMLElement).querySelectorAll('select option'),
    )
      .map((option) => option.textContent?.trim())
      .filter((label) => label === 'Hội sở');
    expect(branchOptions.length).toBeLessThanOrEqual(1);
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

  it('renders a 3-level tree, preserves parent hint when filtered, and navigates parent/child in drawer', () => {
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
    TestBed.inject(I18nService).setLanguage('vi');
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(BusinessObjectivesPageComponent);
    const base = `${environment.apiUrl}/business-objectives`;

    const root = {
      id: 'root',
      code: 'OBJ-ROOT',
      name: 'Tăng trưởng Phố Cổ 2026',
      description: null,
      parentObjectiveId: null,
      branchId: 'b-pc',
      branchCode: 'CN-HN',
      branchName: 'Phố Cổ',
      startDate: '2026-01-01',
      endDate: '2026-12-31',
      status: 'ACTIVE',
      updatedAt: '2026-01-01T00:00:00Z',
    };
    const child = {
      ...root,
      id: 'child',
      code: 'OBJ-CHILD',
      name: 'Huy động vốn & CASA 2026',
      parentObjectiveId: 'root',
    };
    const grandchild = {
      ...root,
      id: 'grand',
      code: 'OBJ-GRAND',
      name: 'Tăng tốc CASA Q4/2026',
      parentObjectiveId: 'child',
    };

    http
      .expectOne((r) => r.url === `${environment.apiUrl}/departments`)
      .flush({ success: true, data: { items: [], totalCount: 0, page: 1, pageSize: 100 } });
    http.expectOne(base).flush({ success: true, data: [grandchild, root, child] });
    fixture.detectChanges();

    const el: HTMLElement = fixture.nativeElement;
    const rows = () => Array.from(el.querySelectorAll<HTMLTableRowElement>('tbody tr'));
    expect(rows().map((r) => r.querySelector('.col-mono')?.textContent?.trim())).toEqual([
      'OBJ-ROOT',
      'OBJ-CHILD',
      'OBJ-GRAND',
    ]);
    expect(rows()[0].querySelector('.child-count-pill')?.textContent?.trim()).toBe('1 con');
    expect(rows()[1].querySelector('.child-count-pill')?.textContent?.trim()).toBe('1 con');

    // Collapse child hides grandchild without opening drawer
    const childToggle = rows()[1].querySelector<HTMLButtonElement>('.tree-toggle')!;
    childToggle.click();
    fixture.detectChanges();
    expect(childToggle.getAttribute('aria-expanded')).toBe('false');
    expect(rows().length).toBe(2);
    expect(el.querySelector('aside.ui-drawer')).toBeNull();

    // Expand back
    childToggle.click();
    fixture.detectChanges();
    expect(rows().length).toBe(3);

    // Search returns only grandchild, parent hint resolves from cached catalog
    const searchInput = el.querySelector<HTMLInputElement>('app-ui-search-input input')!;
    searchInput.value = 'Q4';
    searchInput.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    http
      .expectOne((r) => r.url === base && r.params.get('keyword') === 'Q4')
      .flush({ success: true, data: [grandchild] });
    fixture.detectChanges();
    expect(rows().length).toBe(1);
    expect(rows()[0].querySelector('.tree-parent-hint')?.textContent).toContain(
      'Huy động vốn & CASA 2026',
    );
    expect(rows()[0].querySelector('.tree-parent-hint')?.textContent).toContain('OBJ-CHILD');

    // Open grandchild drawer -> click parent link -> child list visible -> switch EN
    rows()[0].click();
    http.expectOne(`${base}/grand`).flush({
      success: true,
      data: {
        objective: grandchild,
        usage: { kpiCount: 0, targetCount: 0, campaignCount: 0, childObjectiveCount: 0 },
        kpis: [],
      },
    });
    fixture.detectChanges();
    const parentBtn = el.querySelector<HTMLButtonElement>('.hierarchy-link')!;
    expect(parentBtn.textContent).toContain('Huy động vốn & CASA 2026');
    expect(parentBtn.textContent).toContain('OBJ-CHILD');
    parentBtn.click();
    http.expectOne(`${base}/child`).flush({
      success: true,
      data: {
        objective: child,
        usage: { kpiCount: 0, targetCount: 0, campaignCount: 0, childObjectiveCount: 1 },
        kpis: [],
      },
    });
    fixture.detectChanges();
    expect(el.querySelector('.child-row')?.textContent).toContain('Tăng tốc CASA Q4/2026');

    // Live EN switch
    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();
    expect(el.querySelector('.tree-parent-hint')?.textContent).toContain('Under:');
    expect(el.querySelector('aside.ui-drawer')?.textContent).toContain('Child objectives (1)');
    expect(el.querySelector('.hierarchy-link')?.getAttribute('title')).toBe(
      'Open parent objective',
    );
  });

  it('assigns distinct connector colors per direct parent group including nested children', () => {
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
    const sample = {
      description: null,
      branchId: 'b-pc',
      branchCode: 'CN-HN',
      branchName: 'Phố Cổ',
      startDate: '2026-01-01',
      endDate: '2026-12-31',
      status: 'ACTIVE',
      updatedAt: '2026-01-01T00:00:00Z',
    };
    const standalone = {
      ...sample,
      id: 'solo',
      code: 'SOLO',
      name: 'Solo',
      parentObjectiveId: null,
    };
    const rootA = { ...sample, id: 'a0', code: 'A-0', name: 'Root A', parentObjectiveId: null };
    const childA = { ...sample, id: 'a1', code: 'A-1', name: 'Child A', parentObjectiveId: 'a0' };
    const grandA = { ...sample, id: 'a2', code: 'A-2', name: 'Grand A', parentObjectiveId: 'a1' };
    const rootB = { ...sample, id: 'b0', code: 'B-0', name: 'Root B', parentObjectiveId: null };
    const childB = { ...sample, id: 'b1', code: 'B-1', name: 'Child B', parentObjectiveId: 'b0' };

    http
      .expectOne((r) => r.url === `${environment.apiUrl}/departments`)
      .flush({ success: true, data: { items: [], totalCount: 0, page: 1, pageSize: 100 } });
    http
      .expectOne(base)
      .flush({ success: true, data: [standalone, rootA, childA, grandA, rootB, childB] });
    fixture.detectChanges();

    const getRows = () =>
      Array.from(
        (fixture.nativeElement as HTMLElement).querySelectorAll<HTMLTableRowElement>('tbody tr'),
      );
    const rows = getRows();
    expect(rows[0].querySelector('.tree-branch-btn')).toBeNull();
    expect(rows[0].querySelector('.tree-toggle')).toBeNull();

    // rootA -> children tone 0 (blue)
    expect(rows[1].querySelector('.tree-toggle')?.getAttribute('data-tree-tone')).toBe('0');
    expect(rows[1].querySelector('.child-count-pill')?.getAttribute('data-tree-tone')).toBe('0');
    // childA -> single combined button holds L-hook (tone 0 blue) and caret (tone 1 emerald)
    expect(rows[2].querySelector('.tree-branch-btn')).toBeNull();
    const combinedChildA = rows[2].querySelector<HTMLButtonElement>('.tree-toggle.is-combined')!;
    const hookChildA = combinedChildA.querySelector<HTMLElement>('.tree-branch-hook')!;
    expect(hookChildA.getAttribute('data-tree-tone')).toBe('0');
    expect(getComputedStyle(hookChildA).borderLeftColor).toBe('rgb(37, 99, 235)');
    expect(combinedChildA.getAttribute('data-tree-tone')).toBe('1');
    expect(rows[2].querySelector('.child-count-pill')?.getAttribute('data-tree-tone')).toBe('1');
    // grandA -> L-hook is tone 1 (emerald), distinct from childA's L-hook
    const btnGrandA = rows[3].querySelector<HTMLButtonElement>('.tree-branch-btn')!;
    const hookGrandA = btnGrandA.querySelector<HTMLElement>('.tree-branch-hook')!;
    expect(btnGrandA.getAttribute('data-tree-tone')).toBe('1');
    expect(getComputedStyle(hookGrandA).borderLeftColor).toBe('rgb(5, 150, 105)');
    // rootB -> children tone 2 (violet)
    expect(rows[4].querySelector('.tree-toggle')?.getAttribute('data-tree-tone')).toBe('2');
    const btnChildB = rows[5].querySelector<HTMLButtonElement>('.tree-branch-btn')!;
    const hookChildB = btnChildB.querySelector<HTMLElement>('.tree-branch-hook')!;
    expect(btnChildB.getAttribute('data-tree-tone')).toBe('2');
    expect(getComputedStyle(hookChildB).borderLeftColor).toBe('rgb(124, 58, 237)');

    // Clicking combined button toggles childA's children without opening drawer
    combinedChildA.click();
    fixture.detectChanges();
    expect(getRows().length).toBe(5);
    expect(fixture.nativeElement.querySelector('aside.ui-drawer')).toBeNull();
    combinedChildA.click();
    fixture.detectChanges();
    expect(getRows().length).toBe(6);

    // Clicking leaf child's L-connector collapses its parent group without opening drawer
    btnChildB.click();
    fixture.detectChanges();
    expect(getRows().length).toBe(5);
    expect(fixture.nativeElement.querySelector('aside.ui-drawer')).toBeNull();
  });
});
