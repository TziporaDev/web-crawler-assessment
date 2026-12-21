import { useState, type SubmitEvent } from 'react'
import { useNavigate } from 'react-router'
import { createJob, errorMessage } from '../api'
import { ErrorMessage } from '../components/ErrorMessage'

export function StartCrawlPage() {
  const navigate = useNavigate()
  const [url, setUrl] = useState('')
  const [maxDepth, setMaxDepth] = useState('')
  const [submitting, setSubmitting] = useState(false)
  const [error, setError] = useState<string | null>(null)

  async function handleSubmit(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault() // no full page reload
    setSubmitting(true)
    setError(null)
    try {
      // Empty depth = null, so the server uses its default. The server also checks the limits.
      const { jobId } = await createJob(url, maxDepth === '' ? null : Number(maxDepth))
      navigate(`/jobs/${jobId}`)
    } catch (e) {
      setError(errorMessage(e))
      setSubmitting(false)
    }
  }

  return (
    <>
      <h1>Start Crawl</h1>
      <form onSubmit={handleSubmit}>
        <label>
          URL
          <input
            type="url"
            required
            placeholder="https://example.com"
            value={url}
            onChange={(e) => { setUrl(e.target.value); setError(null) }}
          />
        </label>
        <label>
          Max depth (optional)
          <input
            type="number"
            min={0}
            max={5}
            placeholder="default"
            value={maxDepth}
            onChange={(e) => { setMaxDepth(e.target.value); setError(null) }}
          />
        </label>
        <button type="submit" disabled={submitting}>
          {submitting ? 'Starting…' : 'Start Crawl'}
        </button>
      </form>
      {error && <ErrorMessage message={error} />}
    </>
  )
}
