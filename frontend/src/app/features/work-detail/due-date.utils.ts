const iso = (date: Date): string => date.toISOString().slice(0, 10);

/** `YYYY-MM-DD` of a day typed as D/M/YYYY, or null when there is no such day. */
export function parseDay(text: string): string | null {
  const match = /^(\d{1,2})[/.-](\d{1,2})[/.-](\d{4})$/.exec(text.trim());
  if (!match) return null;
  const [day, month, year] = match.slice(1).map(Number);
  const date = new Date(Date.UTC(year, month - 1, day));
  return date.getUTCDate() === day && date.getUTCMonth() === month - 1 ? iso(date) : null;
}

export function showDay(day: string): string {
  return day.split('-').reverse().join('/');
}

export function addDays(day: string, count: number): string {
  const date = new Date(`${day}T00:00:00Z`);
  date.setUTCDate(date.getUTCDate() + count);
  return iso(date);
}

export function monthEnd(day: string): string {
  const [year, month] = day.split('-').map(Number);
  return iso(new Date(Date.UTC(year, month, 0)));
}
