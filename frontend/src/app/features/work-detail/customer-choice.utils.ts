import { WorkListItem } from '../../core/work.models';
import { isOpen } from './work-panel.utils';

/** A customer known from the works the user may see. */
export interface KnownCustomer {
  name: string | null;
  cif: string | null;
  phone: string | null;
  /** Who worked with this customer last. */
  employeeId: string;
  employeeName: string | null;
  openCount: number;
}

export type CustomerChoice =
  | { kind: 'known'; customer: KnownCustomer }
  | { kind: 'none' }
  | { kind: 'new'; name: string; phone: string; cif: string; duplicate: KnownCustomer | null };

export function plain(text: string): string {
  return text
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .replace(/đ/gi, 'd')
    .toLowerCase();
}

/** Digits only, with the country code written as a leading 0. */
export function cleanPhone(text: string): string {
  return text.replace(/\D/g, '').replace(/^84/, '0');
}

export const isPhone = (digits: string): boolean => /^0\d{8,10}$/.test(digits);

const keyOf = (item: { cif: string | null; phone: string | null; name: string | null }): string =>
  item.cif ?? item.phone ?? item.name ?? '';

export function customerOf(work: WorkListItem): KnownCustomer {
  return {
    name: work.customerName ?? null,
    cif: work.customerCif ?? null,
    phone: work.customerPhone ?? null,
    employeeId: work.assigneeEmployeeId,
    employeeName: work.assigneeEmployeeName,
    openCount: isOpen(work) ? 1 : 0,
  };
}

/** One row per customer, in the order of the works. */
export function groupCustomers(works: readonly WorkListItem[]): KnownCustomer[] {
  const found = new Map<string, KnownCustomer>();
  for (const work of works) {
    const customer = customerOf(work);
    const key = keyOf(customer);
    if (!key) continue;
    const known = found.get(key);
    if (known) known.openCount += customer.openCount;
    else found.set(key, customer);
  }
  return [...found.values()];
}

export function isSameCustomer(work: WorkListItem, customer: KnownCustomer): boolean {
  return keyOf(customerOf(work)) === keyOf(customer);
}

/** The search of the server also reads work codes and titles, so the customer is checked again. */
export function matches(customer: KnownCustomer, search: string): boolean {
  const digits = search.replace(/\s/g, '');
  return (
    plain(customer.name ?? '').includes(plain(search.trim())) ||
    (/^\d{3,}$/.test(digits) &&
      [customer.phone, customer.cif].some((value) => value?.includes(digits)))
  );
}
