import type { JobStatus } from '../api'

export function StatusBadge({ status }: { status: JobStatus }) {
  return <span className={`badge ${status.toLowerCase()}`}>{status}</span>
}
