/** A small coloured pill for statuses (Pending, Paid, Valid, Used, Published, ...). */
export function StatusBadge({ status }: { status: string }) {
  const colour =
    {
      Paid: 'bg-emerald-100 text-emerald-800',
      Valid: 'bg-emerald-100 text-emerald-800',
      Published: 'bg-emerald-100 text-emerald-800',
      Approved: 'bg-emerald-100 text-emerald-800',
      Pending: 'bg-amber-100 text-amber-800',
      Draft: 'bg-slate-200 text-slate-700',
      Used: 'bg-slate-200 text-slate-700',
      Expired: 'bg-slate-200 text-slate-700',
      Cancelled: 'bg-rose-100 text-rose-800',
      Rejected: 'bg-rose-100 text-rose-800',
      Refunded: 'bg-sky-100 text-sky-800',
    }[status] ?? 'bg-slate-100 text-slate-700'

  return <span className={`rounded-full px-2 py-0.5 text-xs font-semibold ${colour}`}>{status}</span>
}
