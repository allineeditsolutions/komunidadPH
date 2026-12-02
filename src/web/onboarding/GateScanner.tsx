import { useEffect, useRef, useState } from 'react'
import jsQR from 'jsqr'

export default function GateScanner({ onScan, onClose }: { onScan: (text: string) => void; onClose: () => void }) {
  const video = useRef<HTMLVideoElement>(null)
  const stream = useRef<MediaStream>(null)
  const timer = useRef<number>(null)
  const active = useRef(false)
  const [camera, setCamera] = useState(false)
  const [starting, setStarting] = useState(false)
  const [error, setError] = useState('')

  function stopCamera() {
    if (timer.current != null) window.clearInterval(timer.current)
    timer.current = null
    stream.current?.getTracks().forEach(track => track.stop())
    stream.current = null
  }

  useEffect(() => {
    active.current = true
    return () => {
      active.current = false
      stopCamera()
    }
  }, [])

  function decode(source: CanvasImageSource, width: number, height: number, canvas: HTMLCanvasElement) {
    const scale = Math.min(1, 800 / Math.max(width, height))
    canvas.width = Math.max(1, Math.floor(width * scale))
    canvas.height = Math.max(1, Math.floor(height * scale))
    const context = canvas.getContext('2d', { willReadFrequently: true })
    if (!context) return
    context.drawImage(source, 0, 0, canvas.width, canvas.height)
    const pixels = context.getImageData(0, 0, canvas.width, canvas.height)
    return jsQR(pixels.data, pixels.width, pixels.height)?.data
  }

  async function startCamera() {
    setStarting(true)
    setError('')
    try {
      const capture = await navigator.mediaDevices.getUserMedia({ video: { facingMode: { ideal: 'environment' } }, audio: false })
      if (!active.current || !video.current) { capture.getTracks().forEach(track => track.stop()); return }
      stream.current = capture
      video.current.srcObject = capture
      await video.current.play()
      if (!active.current) return
      setCamera(true)
      const frame = document.createElement('canvas')
      timer.current = window.setInterval(() => {
        const source = video.current
        if (!source?.videoWidth || source.readyState < 2) return
        const text = decode(source, source.videoWidth, source.videoHeight, frame)
        if (text) { stopCamera(); onScan(text) }
      }, 180)
    } catch {
      stopCamera()
      if (active.current) setError('The camera is unavailable. Choose a QR image or enter the six-digit code.')
    } finally {
      if (active.current) setStarting(false)
    }
  }

  return <section className="review-panel gate-scanner" aria-label="QR scanner">
    <video ref={video} autoPlay playsInline muted hidden={!camera} aria-label="Camera preview" />
    <div className="actions">
      {!camera && <button type="button" disabled={starting} onClick={() => void startCamera()}>Use camera</button>}
      <button type="button" className="secondary" onClick={onClose}>Close scanner</button>
    </div>
    <label className="field">Choose QR image<input type="file" accept="image/*" disabled={starting} onChange={async event => {
      const file = event.currentTarget.files?.[0]
      event.currentTarget.value = ''
      if (!file) return
      stopCamera()
      setCamera(false)
      setError('')
      try {
        const image = await createImageBitmap(file)
        const text = decode(image, image.width, image.height, document.createElement('canvas'))
        image.close()
        if (!active.current) return
        if (text) { onScan(text); return }
        setError('Choose a clear image of the visitor QR code.')
      } catch {
        if (active.current) setError('The QR image could not be opened.')
      }
    }} /></label>
    {error && <p className="message error" role="alert">{error}</p>}
  </section>
}
