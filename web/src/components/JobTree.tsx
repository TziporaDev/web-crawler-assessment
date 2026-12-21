import { useEffect, useState } from 'react'
import { errorMessage, getTree, type TreeNode } from '../api'
import { formatRatio } from '../format'
import { ErrorMessage } from './ErrorMessage'

/** Shown only when the job is finished, so the tree is loaded once. */
export function JobTree({ jobId }: { jobId: string }) {
  const [tree, setTree] = useState<TreeNode | null>(null)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    const controller = new AbortController()
    getTree(jobId, controller.signal)
      .then(setTree)
      .catch((e) => {
        if (!controller.signal.aborted) setError(errorMessage(e))
      })
    return () => controller.abort()
  }, [jobId])

  if (error) return <ErrorMessage message={error} />
  if (!tree) return <p>Loading pages…</p>
  return (
    <ul className="tree">
      <TreeItem node={tree} initiallyOpen />
    </ul>
  )
}

function TreeItem({ node, initiallyOpen = false }: { node: TreeNode; initiallyOpen?: boolean }) {
  const [open, setOpen] = useState(initiallyOpen)
  const hasChildren = node.children.length > 0

  return (
    <li>
      <div className="tree-row">
        {hasChildren ? (
          <button
            type="button"
            className="toggle"
            aria-expanded={open}
            aria-label={`${open ? 'Collapse' : 'Expand'} ${node.url}`}
            onClick={() => setOpen(!open)}
          >
            {open ? '▼' : '▶'}
          </button>
        ) : (
          <span className="toggle" />
        )}
        <a href={node.url} target="_blank" rel="noreferrer">{node.url}</a>
        {node.isCrawled && (
          <span className="muted">
            ratio: {formatRatio(node.ratio)} · outgoing links: {node.outgoingLinks.length}
          </span>
        )}
        {!node.isInternal && <span className="badge external">external</span>}
        {node.error && <span className="badge failed">error: {node.error}</span>}
      </div>
      {/* Closed branches are not rendered: a job can have thousands of pages. */}
      {open && hasChildren && (
        <ul>
          {node.children.map((child) => <TreeItem key={child.url} node={child} />)}
        </ul>
      )}
    </li>
  )
}
