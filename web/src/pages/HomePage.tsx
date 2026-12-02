import { useQuery } from '@tanstack/react-query'
import { api } from '../api/client'
import { PageTitle, Spinner } from '../components/Ui'

/** Placeholder home page: proves the app can reach the API (event browsing comes next). */
export function HomePage() {
  const ping = useQuery({
    queryKey: ['ping'],
    queryFn: () => api<{ status: string; time: string }>('/api/ping', { auth: false }),
  })

  return (
    <div>
      <PageTitle subtitle="Concerts, matches, workshops and campus nights across Sri Lanka">Find your next event</PageTitle>
      {ping.isLoading && <Spinner label="Contacting the API…" />}
      {ping.data && <p className="text-emerald-700">API is up ({ping.data.status}).</p>}
      {ping.isError && <p className="text-rose-700">Can't reach the API. Is it running on port 5107?</p>}
    </div>
  )
}
