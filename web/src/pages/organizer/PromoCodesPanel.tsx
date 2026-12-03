import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { api, ApiError } from '../../api/client'
import type { PromoCode, PromoCodeInput } from '../../api/types'
import { Alert, Badge } from '../../components/ui'
import { useToast } from '../../components/ui/toast'
import { formatLkr, fromLocalInputValue } from '../../lib/format'

/**
 * Promo codes for one event: create (percent OR fixed amount, optional max uses and
 * end date), switch on/off, delete unused ones. Buyers type the code at checkout.
 */
export function PromoCodesPanel({ eventId }: { eventId: string }) {
  const queryClient = useQueryClient()
  const toast = useToast()
  const url = `/api/organizer/events/${eventId}/promo-codes`
  const codes = useQuery({ queryKey: ['promo-codes', eventId], queryFn: () => api<PromoCode[]>(url) })
  const refresh = () => queryClient.invalidateQueries({ queryKey: ['promo-codes', eventId] })

  const [code, setCode] = useState('')
  const [kind, setKind] = useState<'percent' | 'amount'>('percent')
  const [value, setValue] = useState('')
  const [maxUses, setMaxUses] = useState('')
  const [validTo, setValidTo] = useState('')

  const create = useMutation({
    mutationFn: () => {
      const body: PromoCodeInput = {
        code: code.trim(),
        percentOff: kind === 'percent' ? Number(value) : null,
        amountOffLkr: kind === 'amount' ? Number(value) : null,
        maxUses: maxUses ? Number(maxUses) : null,
        validFrom: null,
        validTo: validTo ? fromLocalInputValue(validTo) : null,
        isActive: true,
      }
      return api<PromoCode>(url, { method: 'POST', body })
    },
    onSuccess: (created) => {
      toast.success(`Promo code ${created.code} created.`)
      setCode('')
      setValue('')
      setMaxUses('')
      setValidTo('')
      refresh()
    },
  })

  const toggle = useMutation({
    mutationFn: (p: PromoCode) => {
      const body: PromoCodeInput = { ...p, isActive: !p.isActive }
      return api<PromoCode>(`${url}/${p.id}`, { method: 'PUT', body })
    },
    onSuccess: (p) => {
      toast.show(`${p.code} is now ${p.isActive ? 'on' : 'off'}.`)
      refresh()
    },
    onError: (e) => toast.error(e instanceof ApiError ? e.message : 'Could not change the code.'),
  })

  const remove = useMutation({
    mutationFn: (p: PromoCode) => api(`${url}/${p.id}`, { method: 'DELETE' }),
    onSuccess: () => {
      toast.show('Promo code deleted.')
      refresh()
    },
    onError: (e) => toast.error(e instanceof ApiError ? e.message : 'Could not delete the code.'),
  })

  const submit = (e: FormEvent) => {
    e.preventDefault()
    create.mutate()
  }

  return (
    <div className="card space-y-4 p-6">
      <h2 className="text-lg font-bold">Promo codes</h2>

      {codes.data && codes.data.length > 0 && (
        <ul className="divide-y divide-line">
          {codes.data.map((p) => (
            <li key={p.id} className="flex flex-wrap items-center gap-3 py-3">
              <span className="font-mono font-bold">{p.code}</span>
              <Badge tone="brand">{p.percentOff !== null ? `${p.percentOff}% off` : `${formatLkr(p.amountOffLkr ?? 0)} off`}</Badge>
              <span className="text-sm text-ink-muted">
                used {p.usedCount}
                {p.maxUses !== null && ` / ${p.maxUses}`}
              </span>
              {p.validTo && <span className="text-xs text-ink-subtle">until {new Date(p.validTo).toLocaleDateString()}</span>}
              {!p.isActive && <Badge tone="neutral">Off</Badge>}
              <span className="ml-auto flex gap-2">
                <button type="button" className="btn-secondary px-3 py-1.5" disabled={toggle.isPending} onClick={() => toggle.mutate(p)}>
                  {p.isActive ? 'Switch off' : 'Switch on'}
                </button>
                {p.usedCount === 0 && (
                  <button type="button" className="btn-ghost px-3 py-1.5 text-rose-600" aria-label={`Delete ${p.code}`} onClick={() => remove.mutate(p)}>
                    Delete
                  </button>
                )}
              </span>
            </li>
          ))}
        </ul>
      )}
      {codes.data?.length === 0 && <p className="text-sm text-ink-muted">No promo codes yet.</p>}

      <form onSubmit={submit} className="grid gap-3 sm:grid-cols-2">
        <label className="block text-sm font-medium">
          Code
          <input className="input mt-1 font-mono uppercase" required maxLength={30} pattern="[A-Za-z0-9_\-]+" value={code} onChange={(e) => setCode(e.target.value)} placeholder="VESAK25" />
        </label>
        <div className="grid grid-cols-2 gap-2">
          <label className="block text-sm font-medium">
            Type
            <select className="input mt-1" value={kind} onChange={(e) => setKind(e.target.value as 'percent' | 'amount')}>
              <option value="percent">% off</option>
              <option value="amount">LKR off</option>
            </select>
          </label>
          <label className="block text-sm font-medium">
            {kind === 'percent' ? 'Percent' : 'Amount (LKR)'}
            <input className="input mt-1" type="number" required min={kind === 'percent' ? 1 : 1} max={kind === 'percent' ? 100 : undefined} step={kind === 'percent' ? 1 : 0.01} value={value} onChange={(e) => setValue(e.target.value)} />
          </label>
        </div>
        <label className="block text-sm font-medium">
          Max uses <span className="font-normal text-ink-subtle">(empty = unlimited)</span>
          <input className="input mt-1" type="number" min={1} value={maxUses} onChange={(e) => setMaxUses(e.target.value)} />
        </label>
        <label className="block text-sm font-medium">
          Valid until <span className="font-normal text-ink-subtle">(optional)</span>
          <input className="input mt-1" type="datetime-local" value={validTo} onChange={(e) => setValidTo(e.target.value)} />
        </label>
        <div className="sm:col-span-2">
          <button type="submit" className="btn-primary" disabled={create.isPending}>
            {create.isPending ? 'Creating…' : 'Create code'}
          </button>
        </div>
      </form>
      {create.error instanceof ApiError && <Alert>{create.error.allMessages}</Alert>}
    </div>
  )
}
