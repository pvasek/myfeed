export const plural = (n: number, word: string) => `${n} ${word}${n === 1 ? '' : 's'}`;
export const dollars = (n: number) => `$${n.toFixed(2)}`;
export const dayName = (date: string) =>
  new Date(date + 'T12:00:00').toLocaleDateString('en-GB', { weekday: 'long', day: 'numeric', month: 'long' });
/** The month of 2026-11, with its year unless that is this one. */
export const monthName = (month: string) => {
  const date = new Date(month + '-15T12:00:00');
  return date.toLocaleDateString('en-GB', { month: 'long', year: date.getFullYear() === new Date().getFullYear() ? undefined : 'numeric' });
};
export const isDay = (date: string) => /^\d{4}-\d\d-\d\d$/.test(date) && !Number.isNaN(Date.parse(date));
/** The day a path like /day/2026-11-26 shows. */
export const dayOf = (path: string) => (path.startsWith('/day/') && isDay(path.slice(5)) ? path.slice(5) : null);
export const time = (at: string) => new Date(at).toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' });
export const shortDay = (at: string) => new Date(at).toLocaleDateString('en-GB', { day: 'numeric', month: 'short' });
export const moment = (at: string) =>
  new Date(at).toLocaleString('en-GB', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' });
export const day = (at: string) => new Date(at).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' });
