/** The API sends UTC; this shows the user's local time. */
export function formatDate(utc: string | null): string {
  return utc ? new Date(utc).toLocaleString('en-GB') : '–'
}

export function formatRatio(ratio: number | null): string {
  return ratio === null ? '–' : ratio.toFixed(2)
}
