import { useEffect, useState } from 'react'
import { useParams } from 'react-router'
import { ApiError, errorMessage, getJob, type Job } from '../api'
import { ErrorMessage } from '../components/ErrorMessage'
import { JobTree } from '../components/JobTree'
import { StatusBadge } from '../components/StatusBadge'
import { formatDate, formatRatio } from '../format'

const POLL_INTERVAL_MS = 2000

export function JobDetailsPage() {
  const { id = '' } = useParams()
  // The key resets all state when the user opens another job.
  return <JobDetails key={id} id={id} />
}

function JobDetails({ id }: { id: string }) {
  const { job, error } = usePolledJob(id)

  return (
    <>
      <h1>Job Details</h1>
      {error && <ErrorMessage message={error} />}
      {!job && !error && <p>Loading job…</p>}
      {job && <JobSummaryView job={job} />}
      {job && (job.status === 'Completed' || job.status === 'Failed') && (
        <>
          <h2>Discovered pages</h2>
          <JobTree jobId={job.jobId} />
        </>
      )}
    </>
  )
}

/** Reads the job every 2 seconds, until it is finished or the user leaves the page. */
function usePolledJob(id: string) {
  const [job, setJob] = useState<Job | null>(null)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    const controller = new AbortController()
    let timer: number | undefined

    async function poll() {
      let pollAgain: boolean
      try {
        const latest = await getJob(id, controller.signal)
        setJob(latest)
        setError(null)
        pollAgain = isActive(latest)
      } catch (e) {
        if (controller.signal.aborted) return
        setError(errorMessage(e))
        // 4xx (bad id, unknown job) will not change. Anything else may be temporary.
        pollAgain = !(e instanceof ApiError && e.status < 500)
      }
      // The next request starts only after this one ended, so requests never overlap.
      if (pollAgain && !controller.signal.aborted) {
        timer = window.setTimeout(poll, POLL_INTERVAL_MS)
      }
    }

    poll()
    return () => {
      controller.abort()
      window.clearTimeout(timer)
    }
  }, [id])

  return { job, error }
}

function isActive(job: Job) {
  return job.status === 'Pending' || job.status === 'Running'
}

function JobSummaryView({ job }: { job: Job }) {
  return (
    <>
      <p>
        <StatusBadge status={job.status} />{' '}
        <strong>Pages crawled: {job.pagesCrawled}</strong>
        {isActive(job) && <span className="muted"> · updating every 2 seconds…</span>}
      </p>
      {job.failureReason && <ErrorMessage message={job.failureReason} />}
      {job.limitReached && <p className="warning">The page limit was reached, so some pages were not crawled.</p>}
      <dl>
        <dt>URL</dt><dd>{job.url}</dd>
        <dt>Job ID</dt><dd>{job.jobId}</dd>
        <dt>Max depth</dt><dd>{job.maxDepth}</dd>
        <dt>Created</dt><dd>{formatDate(job.createdAt)}</dd>
        <dt>Started</dt><dd>{formatDate(job.startedAt)}</dd>
        <dt>Completed</dt><dd>{formatDate(job.completedAt)}</dd>
        <dt>Pages failed</dt><dd>{job.pagesFailed}</dd>
        <dt>Average ratio</dt><dd>{formatRatio(job.averageRatio)}</dd>
      </dl>
    </>
  )
}
