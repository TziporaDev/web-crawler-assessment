// The types match the records in src/Crawler.Api/Models/JobModels.cs.

export type JobStatus = 'Pending' | 'Running' | 'Completed' | 'Failed' | 'Canceled'

export interface JobSummary {
  jobId: string
  url: string
  status: JobStatus
  createdAt: string
  startedAt: string | null
  completedAt: string | null
  pagesCrawled: number
}

export interface Job extends JobSummary {
  maxDepth: number
  pagesFailed: number
  durationMs: number | null
  averageRatio: number | null
  limitReached: boolean
  failureReason: string | null
}

export interface TreeNode {
  url: string
  ratio: number | null
  isInternal: boolean
  isCrawled: boolean
  httpStatus: number | null
  error: string | null
  outgoingLinks: string[]
  children: TreeNode[]
}

export interface PagedResponse<T> {
  items: T[]
  page: number
  pageSize: number
  total: number
}

/** The API answered with an error status. The message is safe to show to the user. */
export class ApiError extends Error {
  readonly status: number

  constructor(status: number, message: string) {
    super(message)
    this.status = status
  }
}

export function createJob(url: string, maxDepth: number | null): Promise<{ jobId: string }> {
  return request('/api/jobs', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ url, maxDepth }),
  })
}

export function getJob(id: string, signal: AbortSignal): Promise<Job> {
  return request(`/api/jobs/${encodeURIComponent(id)}`, { signal })
}

export function getTree(id: string, signal: AbortSignal): Promise<TreeNode> {
  return request(`/api/jobs/${encodeURIComponent(id)}/tree`, { signal })
}

export function getHistory(
  page: number, pageSize: number, signal: AbortSignal,
): Promise<PagedResponse<JobSummary>> {
  return request(`/api/jobs?page=${page}&pageSize=${pageSize}`, { signal })
}

export function errorMessage(error: unknown): string {
  return error instanceof ApiError ? error.message : 'Cannot reach the server. Is the API running?'
}

async function request<T>(path: string, init: RequestInit): Promise<T> {
  const response = await fetch(path, init)
  if (!response.ok) {
    // Our API sends ProblemDetails. A proxy error (API is down) is not JSON.
    const problem = await response.json().catch(() => null)
    throw new ApiError(
      response.status,
      problem?.detail ?? problem?.title ?? `The server is not available (HTTP ${response.status}).`)
  }
  return response.json()
}
