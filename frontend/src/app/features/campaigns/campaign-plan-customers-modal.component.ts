import { Component, DestroyRef, inject, input, OnInit, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { catchError, debounceTime, EMPTY, finalize, Subject, switchMap } from 'rxjs';
import { CampaignCustomer } from '../../core/campaign-customer.models';
import { CampaignCustomerService } from '../../core/campaign-customer.service';
import { CampaignDetail } from '../../core/campaign.models';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { PagedResult } from '../../core/paged-result.model';
import { TablePaginationComponent, UiSearchInputComponent } from '../../shared/ui';

const PAGE_SIZE = 10;
const SEARCH_DEBOUNCE_MS = 300;

/** The customers imported into a plan, to read only. The API checks that the caller may read the campaign. */
@Component({
  selector: 'app-campaign-plan-customers-modal',
  imports: [TablePaginationComponent, UiSearchInputComponent],
  templateUrl: './campaign-plan-customers-modal.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/workspace-page.part2.scss',
    '../../shared/ui/modal.scss',
  ],
  styles: `
    .modal-dialog.is-wide {
      width: min(720px, 100%);
    }
    .ui-table-wrap {
      margin-top: 12px;
    }
    .muted {
      color: #64748b;
    }
  `,
})
export class CampaignPlanCustomersModalComponent extends LocalizedComponent implements OnInit {
  private readonly api = inject(CampaignCustomerService);
  private readonly load = new Subject<void>();
  private readonly searched = new Subject<void>();

  readonly campaign = input.required<CampaignDetail>();
  readonly closed = output<void>();

  protected readonly pageSize = PAGE_SIZE;
  protected readonly customers = signal<PagedResult<CampaignCustomer> | null>(null);
  protected readonly page = signal(1);
  protected readonly loading = signal(false);
  protected readonly failed = signal(false);
  protected search = '';

  constructor() {
    super();
    const destroyRef = inject(DestroyRef);
    this.load
      .pipe(
        switchMap(() => {
          this.loading.set(true);
          this.failed.set(false);
          return this.api
            .list(this.campaign().id, {
              search: this.search.trim(),
              page: this.page(),
              pageSize: PAGE_SIZE,
            })
            .pipe(
              catchError(() => {
                this.failed.set(true);
                return EMPTY;
              }),
              finalize(() => this.loading.set(false)),
            );
        }),
        takeUntilDestroyed(destroyRef),
      )
      .subscribe((result) => this.customers.set(result.page));
    this.searched
      .pipe(debounceTime(SEARCH_DEBOUNCE_MS), takeUntilDestroyed(destroyRef))
      .subscribe(() => this.goToPage(1));
  }

  ngOnInit(): void {
    this.load.next();
  }

  protected onSearch(value: string): void {
    this.search = value;
    this.searched.next();
  }

  protected goToPage(page: number): void {
    this.page.set(page);
    this.load.next();
  }

  protected rangeText(total: number): string {
    const from = (this.page() - 1) * PAGE_SIZE + 1;
    const to = Math.min(this.page() * PAGE_SIZE, total);
    return `${from}–${to} / ${total} ${this.localization.campaign.customersUnit}`;
  }
}
