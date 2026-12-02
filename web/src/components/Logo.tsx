/** The TicketFlow LK mark (same drawing as public/favicon.svg) plus the word mark. */
export function Logo({ withText = true }: { withText?: boolean }) {
  return (
    <span className="inline-flex items-center gap-2">
      <img src="/favicon.svg" alt="" width={32} height={32} className="h-8 w-8" />
      {withText && (
        <span className="font-display text-xl font-extrabold tracking-tight text-ink">
          TicketFlow<span className="text-saffron-500">LK</span>
        </span>
      )}
    </span>
  )
}
