import { useEffect, useState } from 'react'
import { Link, useSearchParams } from 'react-router'
import { errorMessage, getHistory, type JobSummary, type PagedResponse } from '../api'
import { ErrorMessage } from '../components/ErrorMessage'
import { StatusBadge } from '../components/StatusBadge'
import { formatDate } from '../format'

const PAGE_SIZE = 20

export function HistoryPage() {
  // The page number is in the URL (/jobs?page=2), so refresh and the back button work.
  const [searchParams] = useSearchParams()
  const page = Math.max(1, Math.trunc(Number(searchParams.get('page'))) || 1)

  return (
    <>
      <h1>History</h1>
      {/* The key resets all state when the page number changes. */}
      <HistoryTable key={page} page={page} />
    </>
  )
}

function HistoryTable({ page }: { page: number }) {
  const [history, setHistory] = useState<PagedResponse<JobSummary> | null>(null)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    const controller = new AbortController()
    getHistory(page, PAGE_SIZE, controller.signal)
      .then(setHistory)
      .catch((e) => {
        if (!controller.signal.aborted) setError(errorMessage(e))
      })
    return () => controller.abort()
  }, [page])

  if (error) return <ErrorMessage message={error} />
  if (!history) return <p>Loading history…</p>
  if (history.total === 0) return <p>No jobs yet. <Link to="/">Start a crawl</Link>.</p>

  const lastPage = Math.ceil(history.total / history.pageSize)
  return (
    <>
      <table>
        <thead>
          <tr><th>URL</th><th>Status</th><th>Created</th></tr>
        </thead>
        <tbody>
          {history.items.map((job) => (
            <tr key={job.jobId}>
              <td><Link to={`/jobs/${job.jobId}`}>{job.url}</Link></td>
              <td><StatusBadge status={job.status} /></td>
              <td>{formatDate(job.createdAt)}</td>
            </tr>
          ))}
        </tbody>
      </table>
      <div className="paging">
        {page > 1 && <Link to={`/jobs?page=${Math.min(page - 1, lastPage)}`}>← Previous</Link>}
        <span>Page {page} of {lastPage}</span>
        {page < lastPage && <Link to={`/jobs?page=${page + 1}`}>Next →</Link>}
      </div>
    </>
  )
}
