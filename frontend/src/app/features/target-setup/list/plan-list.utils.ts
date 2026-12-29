/** The plan in effect: published for the current calendar year. A year published early is not in effect yet. */
export function isYearInEffect(year: number, published: boolean, today: Date): boolean {
  return published && year === today.getFullYear();
}

/** A published year that has started has results to show against its targets. */
export function hasResults(year: number, published: boolean, today: Date): boolean {
  return published && year <= today.getFullYear();
}

/** The two sections of the list: the plan of the current calendar year, then the other years, newest first. */
export function planSections<T extends { year: number }>(
  plans: readonly T[],
  today: Date,
): { id: 'current' | 'others'; plans: T[] }[] {
  const thisYear = today.getFullYear();
  const sorted = [...plans].sort((a, b) => b.year - a.year);
  return [
    { id: 'current' as const, plans: sorted.filter((p) => p.year === thisYear) },
    { id: 'others' as const, plans: sorted.filter((p) => p.year !== thisYear) },
  ].filter((section) => section.plans.length > 0);
}
