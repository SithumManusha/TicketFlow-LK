// Every event gets its own colour pair, derived from its id/title, so the
// placeholder covers and wallet-style tickets look different but stay on-brand.

const PALETTES: [string, string][] = [
  ['#a31a43', '#f99107'], // maroon → saffron
  ['#741838', '#c52552'], // deep maroon
  ['#067e73', '#1fe0c6'], // lagoon
  ['#0e524d', '#ffb31f'], // teal → gold
  ['#94380c', '#ffca4a'], // clay → amber
  ['#410819', '#df416b'], // night → rose
]

/** A small, stable hash of a string (same text → same number every time). */
function hash(text: string) {
  let h = 0
  for (let i = 0; i < text.length; i++) h = (h * 31 + text.charCodeAt(i)) | 0
  return Math.abs(h)
}

export function eventColors(key: string) {
  const [from, to] = PALETTES[hash(key) % PALETTES.length]
  return { from, to, gradient: `linear-gradient(135deg, ${from}, ${to})` }
}
