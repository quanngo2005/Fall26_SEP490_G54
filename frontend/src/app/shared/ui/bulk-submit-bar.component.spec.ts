import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { BulkSubmitCandidate } from '../../core/batch-submit.models';
import { BulkSubmitBarComponent } from './bulk-submit-bar.component';

@Component({
  standalone: true,
  imports: [BulkSubmitBarComponent],
  template: `
    <app-bulk-submit-bar
  [items]="items()"
  [busy]="busy()"
  ariaLabel="Bulk actions"
  selectedCountText="2 selected"
  helperText="Ready to submit"
  clearLabel="Clear"
  submitLabel="Submit (2)"
  submittingLabel="Submitting..."
  modalTitle="Confirm 2 items"
  modalLead="All items move to pending."
  cancelLabel="Cancel"
  confirmLabel="Confirm (2)"
  (clearSelection)="cleared = true"
  (confirmed)="confirmed = true"
/>
  `,
})
class HostComponent {
  readonly items = signal<BulkSubmitCandidate[]>([
    { id: '1', code: 'A', name: 'Item A', meta: 'Draft' },
    { id: '2', code: 'B', name: 'Item B' },
  ]);
  readonly busy = signal(false);
  cleared = false;
  confirmed = false;
}

describe('BulkSubmitBarComponent', () => {
  it('renders the bar when items are selected, opens confirmation modal, and emits clear/confirm', () => {
    TestBed.configureTestingModule({ imports: [HostComponent] });
    const fixture = TestBed.createComponent(HostComponent);
    fixture.detectChanges();

    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelector('.bulk-bar')?.textContent).toContain('2 selected');
    expect(root.querySelector('.bulk-modal')).toBeNull();

    root.querySelector<HTMLButtonElement>('.bulk-btn-primary')!.click();
    fixture.detectChanges();

    const modal = root.querySelector('.bulk-modal')!;
    expect(modal.textContent).toContain('Confirm 2 items');
    expect(modal.textContent).toContain('Item A');
    expect(modal.textContent).toContain('Item B');

    modal.querySelector<HTMLButtonElement>('.bulk-btn-primary')!.click();
    fixture.detectChanges();

    expect(fixture.componentInstance.confirmed).toBeTrue();
    expect(root.querySelector('.bulk-modal')).toBeNull();

    root.querySelector<HTMLButtonElement>('.bulk-btn-secondary')!.click();
    expect(fixture.componentInstance.cleared).toBeTrue();

    fixture.componentInstance.items.set([]);
    fixture.detectChanges();
    expect(root.querySelector('.bulk-bar')).toBeNull();
  });

  it('renders and handles the optional secondary action button', () => {
    @Component({
      standalone: true,
      imports: [BulkSubmitBarComponent],
      template: `
        <app-bulk-submit-bar
  [items]="items"
  ariaLabel="Bulk actions"
  selectedCountText="2 selected"
  clearLabel="Clear"
  [secondaryLabel]="'Reject (2)'"
  [secondaryDisabled]="disabled()"
  [secondaryTitle]="disabled() ? 'Pending only' : ''"
  submitLabel="Approve (2)"
  submittingLabel="Working..."
  modalTitle="Approve"
  modalLead="Lead"
  cancelLabel="Cancel"
  confirmLabel="Confirm"
  (secondaryClicked)="rejected = true"
/>
      `,
    })
    class SecondaryHostComponent {
      readonly items: BulkSubmitCandidate[] = [{ id: '1', code: 'A', name: 'Item A' }];
      readonly disabled = signal(true);
      rejected = false;
    }

    TestBed.configureTestingModule({ imports: [SecondaryHostComponent] });
    const fixture = TestBed.createComponent(SecondaryHostComponent);
    fixture.detectChanges();

    const root = fixture.nativeElement as HTMLElement;
    const secondary = root.querySelector<HTMLButtonElement>('.bulk-btn-danger-outline')!;
    expect(secondary.textContent?.trim()).toBe('Reject (2)');
    expect(secondary.disabled).toBeTrue();
    expect(secondary.title).toBe('Pending only');

    fixture.componentInstance.disabled.set(false);
    fixture.detectChanges();
    secondary.click();
    expect(fixture.componentInstance.rejected).toBeTrue();
  });
});
