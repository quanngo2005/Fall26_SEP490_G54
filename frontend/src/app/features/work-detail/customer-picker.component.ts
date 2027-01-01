import { Component, computed, DestroyRef, inject, input, model, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { catchError, debounceTime, map, of, Subject, switchMap } from 'rxjs';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { WorkService } from '../../core/work.service';
import {
  cleanPhone,
  CustomerChoice,
  groupCustomers,
  isPhone,
  KnownCustomer,
  matches,
} from './customer-choice.utils';

const SHOWN = 5;
const SEARCH_DELAY_MS = 250;
const SEARCH_WORKS = 100;

interface SearchResult {
  customers: readonly KnownCustomer[];
  /** More works matched than were read, so the count is not final. */
  partial: boolean;
}

/** M5: find a customer among the works the user may see, add a new one, or go without. */
@Component({
  selector: 'app-customer-picker',
  templateUrl: './customer-picker.component.html',
  styleUrls: ['../../shared/ui/ui-controls.scss', './work-dialog.scss', './create-work.scss'],
})
export class CustomerPickerComponent extends LocalizedComponent {
  private readonly works = inject(WorkService);

  readonly choice = model.required<CustomerChoice | null>();
  readonly suggestions = input<readonly KnownCustomer[]>([]);
  readonly team = input(false);
  readonly attempted = input(false);
  readonly disabled = input(false);

  private readonly searches = new Subject<string>();
  private readonly lookups = new Subject<{ phone: string; cif: string }>();

  protected readonly search = signal('');
  protected readonly opened = signal(false);
  protected readonly searching = signal(false);
  protected readonly failed = signal(false);
  private readonly result = signal<SearchResult>({ customers: [], partial: false });

  protected readonly typed = computed(() => this.search().trim().length > 1);
  protected readonly hits = computed(() =>
    this.typed() ? this.result().customers : this.suggestions(),
  );
  protected readonly shown = computed(() => this.hits().slice(0, SHOWN));
  protected readonly hasMore = computed(
    () => this.typed() && (this.hits().length > SHOWN || this.result().partial),
  );
  protected readonly fresh = computed(() => {
    const choice = this.choice();
    return choice?.kind === 'new' ? choice : null;
  });
  protected readonly chosen = computed(() => {
    const choice = this.choice();
    return choice?.kind === 'known' ? choice.customer : null;
  });
  protected readonly contactError = computed(() => {
    const fresh = this.fresh();
    const text = this.localization.workCreate.errors;
    if (!this.attempted() || !fresh) return '';
    if (fresh.phone.trim()) return isPhone(cleanPhone(fresh.phone)) ? '' : text.phone;
    return fresh.cif.trim() ? '' : text.contact;
  });

  constructor() {
    super();
    const destroyRef = inject(DestroyRef);
    this.searches
      .pipe(
        debounceTime(SEARCH_DELAY_MS),
        switchMap((search) => this.find(search)),
        takeUntilDestroyed(destroyRef),
      )
      .subscribe((result) => {
        this.searching.set(false);
        this.failed.set(!result);
        this.result.set(result ?? { customers: [], partial: false });
      });
    this.lookups
      .pipe(
        debounceTime(SEARCH_DELAY_MS),
        switchMap(({ phone, cif }) =>
          this.find(isPhone(phone) ? phone : cif).pipe(
            map(
              (result) =>
                result?.customers.find(
                  (customer) =>
                    (!!cif && customer.cif === cif) || (isPhone(phone) && customer.phone === phone),
                ) ?? null,
            ),
          ),
        ),
        takeUntilDestroyed(destroyRef),
      )
      .subscribe((duplicate) => this.editNew({ duplicate }, false));
  }

  protected type(event: Event): void {
    this.search.set((event.target as HTMLInputElement).value);
    this.opened.set(true);
    if (!this.typed()) return;
    this.searching.set(true);
    this.searches.next(this.search().trim());
  }

  protected line(customer: KnownCustomer): string {
    const text = this.localization.workCreate;
    return [
      customer.cif ? `CIF ${customer.cif}` : text.noCif,
      customer.phone ? `${text.phone} •••${customer.phone.slice(-3)}` : text.noPhone,
      ...(this.team() && customer.employeeName ? [customer.employeeName] : []),
    ].join(' · ');
  }

  protected openWorks(customer: KnownCustomer): string {
    return customer.openCount
      ? this.i18n.translate('workCreate.openWorks', { count: customer.openCount })
      : this.localization.workCreate.noOpenWork;
  }

  protected pick(customer: KnownCustomer): void {
    this.opened.set(false);
    this.search.set('');
    this.choice.set({ kind: 'known', customer });
  }

  protected goWithout(): void {
    this.choice.set({ kind: 'none' });
  }

  protected clear(): void {
    this.choice.set(null);
  }

  /** What was typed in the search becomes the phone, the CIF or the name of the new customer. */
  protected addNew(): void {
    const typed = this.search().trim();
    const isNumber = /^[\d\s+]+$/.test(typed);
    const phone = isNumber && isPhone(cleanPhone(typed)) ? typed : '';
    this.choice.set({
      kind: 'new',
      name: isNumber ? '' : typed,
      phone,
      cif: isNumber && !phone ? typed.replace(/\s/g, '') : '',
      duplicate: null,
    });
    this.editNew({});
  }

  protected edit(field: 'name' | 'phone' | 'cif', event: Event): void {
    const value = (event.target as HTMLInputElement).value;
    this.editNew({ [field]: value }, field !== 'name');
  }

  private editNew(change: Partial<Extract<CustomerChoice, { kind: 'new' }>>, look = true): void {
    const fresh = this.fresh();
    if (!fresh) return;
    const next = { ...fresh, ...change, ...(look ? { duplicate: null } : {}) };
    this.choice.set(next);
    const phone = cleanPhone(next.phone);
    const cif = next.cif.trim();
    if (look && (isPhone(phone) || cif)) this.lookups.next({ phone, cif });
  }

  private find(search: string) {
    return this.works
      .list({
        keyword: search,
        includeCampaignCustomers: true,
        sort: 'URGENCY',
        pageSize: SEARCH_WORKS,
      })
      .pipe(
        map((page) => ({
          customers: groupCustomers(page.items).filter((customer) => matches(customer, search)),
          partial: page.totalCount > page.items.length,
        })),
        catchError(() => of(null)),
      );
  }
}
