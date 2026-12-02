/** A small "● Live" marker shown while a SignalR connection is up. */
export function LiveDot({ live }: { live: boolean }) {
  if (!live) return null
  return (
    <span className="inline-flex items-center gap-1 text-xs font-semibold text-emerald-700" title="Updates automatically">
      <span className="relative flex h-2 w-2">
        <span className="absolute inline-flex h-full w-full animate-ping rounded-full bg-emerald-400 opacity-75" />
        <span className="relative inline-flex h-2 w-2 rounded-full bg-emerald-500" />
      </span>
      Live
    </span>
  )
}
