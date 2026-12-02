import { createContext, useContext } from 'react'

export type ToastKind = 'success' | 'error' | 'info'

export type Toast = { id: number; kind: ToastKind; message: string }

export type ToastApi = {
  show: (message: string, kind?: ToastKind) => void
  success: (message: string) => void
  error: (message: string) => void
}

export const ToastContext = createContext<ToastApi | null>(null)

/** Show short notifications ("Order cancelled", "Saved"). Use inside <ToastProvider>. */
export function useToast() {
  const context = useContext(ToastContext)
  if (!context) throw new Error('useToast must be used inside <ToastProvider>')
  return context
}
