/** The plan in effect: published for the current calendar year. A year published early is not in effect yet. */
export function isYearInEffect(year: number, published: boolean): boolean {
  return published && year === new Date().getFullYear();
}

/** A published year that has started has results to show against its targets. */
export function hasResults(year: number, published: boolean): boolean {
  return published && year <= new Date().getFullYear();
}

/** The two sections of the list: the plan of the current calendar year, then the other years, newest first. */
export function planSections<T extends { year: number }>(
  plans: readonly T[],
): { id: 'current' | 'others'; plans: T[] }[] {
  const thisYear = new Date().getFullYear();
  const sorted = [...plans].sort((a, b) => b.year - a.year);
  return [
    { id: 'current' as const, plans: sorted.filter((p) => p.year === thisYear) },
    { id: 'others' as const, plans: sorted.filter((p) => p.year !== thisYear) },
  ].filter((section) => section.plans.length > 0);
}
