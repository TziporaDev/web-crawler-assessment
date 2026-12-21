import { NavLink, Route, Routes } from 'react-router'
import { HistoryPage } from './pages/HistoryPage'
import { JobDetailsPage } from './pages/JobDetailsPage'
import { StartCrawlPage } from './pages/StartCrawlPage'

export function App() {
  return (
    <>
      <header>
        <strong>Web Crawler</strong>
        <nav>
          <NavLink to="/">Start Crawl</NavLink>
          <NavLink to="/jobs" end>History</NavLink>
        </nav>
      </header>
      <main>
        <Routes>
          <Route path="/" element={<StartCrawlPage />} />
          <Route path="/jobs" element={<HistoryPage />} />
          <Route path="/jobs/:id" element={<JobDetailsPage />} />
          <Route path="*" element={<h1>Page not found</h1>} />
        </Routes>
      </main>
    </>
  )
}
