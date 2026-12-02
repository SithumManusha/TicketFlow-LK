// Sound + vibration so gate staff know the result without looking at the screen.

let audio: AudioContext | null = null

/** A short beep: high for OK, low for problems. Uses the Web Audio API (no sound files needed). */
export function beep(ok: boolean) {
  try {
    audio ??= new AudioContext()
    const oscillator = audio.createOscillator()
    const gain = audio.createGain()
    oscillator.frequency.value = ok ? 880 : 220 // Hz
    oscillator.type = ok ? 'sine' : 'square'
    gain.gain.value = 0.15
    oscillator.connect(gain).connect(audio.destination)
    oscillator.start()
    oscillator.stop(audio.currentTime + (ok ? 0.15 : 0.4))
  } catch {
    // Some browsers block audio until the user has tapped the page. Not important.
  }
}

/** One buzz for OK, three for problems (phones only; ignored elsewhere). */
export function vibrate(ok: boolean) {
  navigator.vibrate?.(ok ? 120 : [100, 60, 100, 60, 100])
}
