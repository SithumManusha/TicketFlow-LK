import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { useTranslation } from 'react-i18next'
import { api, ApiError } from '../../api/client'
import type { PromoCode, PromoCodeInput } from '../../api/types'
import { Alert, Badge } from '../../components/ui'
import { useToast } from '../../components/ui/toast'
import { formatDateTime, formatLkr, fromLocalInputValue } from '../../lib/format'

/**
 * Promo codes for one event: create (percent OR fixed amount, optional max uses and
 * end date), switch on/off, delete unused ones. Buyers type the code at checkout.
 */
export function PromoCodesPanel({ eventId }: { eventId: string }) {
  const queryClient = useQueryClient()
  const toast = useToast()
  const { t } = useTranslation()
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
      toast.success(t('promo.created', { code: created.code }))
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
      toast.show(p.isActive ? t('promo.nowOn', { code: p.code }) : t('promo.nowOff', { code: p.code }))
      refresh()
    },
    onError: (e) => toast.error(e instanceof ApiError ? e.message : t('promo.changeFailed')),
  })

  const remove = useMutation({
    mutationFn: (p: PromoCode) => api(`${url}/${p.id}`, { method: 'DELETE' }),
    onSuccess: () => {
      toast.show(t('promo.deleted'))
      refresh()
    },
    onError: (e) => toast.error(e instanceof ApiError ? e.message : t('promo.deleteFailed')),
  })

  const submit = (e: FormEvent) => {
    e.preventDefault()
    create.mutate()
  }

  return (
    <div className="card space-y-4 p-6">
      <h2 className="text-lg font-bold">{t('promo.title')}</h2>

      {codes.data && codes.data.length > 0 && (
        <ul className="divide-y divide-line">
          {codes.data.map((p) => (
            <li key={p.id} className="flex flex-wrap items-center gap-3 py-3">
              <span className="font-mono font-bold">{p.code}</span>
              <Badge tone="brand">{p.percentOff !== null ? t('promo.percentOff', { value: p.percentOff }) : t('promo.amountOff', { amount: formatLkr(p.amountOffLkr ?? 0) })}</Badge>
              <span className="text-sm text-ink-muted">
                {p.maxUses !== null ? t('promo.usedOf', { used: p.usedCount, max: p.maxUses }) : t('promo.used', { used: p.usedCount })}
              </span>
              {p.validTo && <span className="text-xs text-ink-subtle">{t('promo.until', { time: formatDateTime(p.validTo) })}</span>}
              {!p.isActive && <Badge tone="neutral">{t('promo.off')}</Badge>}
              <span className="ml-auto flex gap-2">
                <button type="button" className="btn-secondary px-3 py-1.5" disabled={toggle.isPending} onClick={() => toggle.mutate(p)}>
                  {p.isActive ? t('promo.switchOff') : t('promo.switchOn')}
                </button>
                {p.usedCount === 0 && (
                  <button type="button" className="btn-ghost px-3 py-1.5 text-rose-600" aria-label={t('promo.deleteLabel', { code: p.code })} onClick={() => remove.mutate(p)}>
                    {t('promo.delete')}
                  </button>
                )}
              </span>
            </li>
          ))}
        </ul>
      )}
      {codes.data?.length === 0 && <p className="text-sm text-ink-muted">{t('promo.none')}</p>}

      <form onSubmit={submit} className="grid gap-3 sm:grid-cols-2">
        <label className="block text-sm font-medium">
          {t('promo.code')}
          <input className="input mt-1 font-mono uppercase" required maxLength={30} pattern="[A-Za-z0-9_\-]+" value={code} onChange={(e) => setCode(e.target.value)} placeholder="VESAK25" />
        </label>
        <div className="grid grid-cols-2 gap-2">
          <label className="block text-sm font-medium">
            {t('promo.type')}
            <select className="input mt-1" value={kind} onChange={(e) => setKind(e.target.value as 'percent' | 'amount')}>
              <option value="percent">{t('promo.kindPercent')}</option>
              <option value="amount">{t('promo.kindAmount')}</option>
            </select>
          </label>
          <label className="block text-sm font-medium">
            {kind === 'percent' ? t('promo.percent') : t('promo.amount')}
            <input className="input mt-1" type="number" required min={kind === 'percent' ? 1 : 1} max={kind === 'percent' ? 100 : undefined} step={kind === 'percent' ? 1 : 0.01} value={value} onChange={(e) => setValue(e.target.value)} />
          </label>
        </div>
        <label className="block text-sm font-medium">
          {t('promo.maxUses')} <span className="font-normal text-ink-subtle">({t('promo.unlimitedHint')})</span>
          <input className="input mt-1" type="number" min={1} value={maxUses} onChange={(e) => setMaxUses(e.target.value)} />
        </label>
        <label className="block text-sm font-medium">
          {t('promo.validUntil')} <span className="font-normal text-ink-subtle">({t('promo.optional')})</span>
          <input className="input mt-1" type="datetime-local" value={validTo} onChange={(e) => setValidTo(e.target.value)} />
        </label>
        <div className="sm:col-span-2">
          <button type="submit" className="btn-primary" disabled={create.isPending}>
            {create.isPending ? t('promo.creating') : t('promo.create')}
          </button>
        </div>
      </form>
      {create.error instanceof ApiError && <Alert>{create.error.allMessages}</Alert>}
    </div>
  )
}
