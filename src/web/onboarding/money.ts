const peso = new Intl.NumberFormat('en-PH', { style: 'currency', currency: 'PHP' })

export function formatCentavos(value: number) {
  const magnitude = Math.abs(value)
  const wholePesos = Math.floor(magnitude / 100)
  const fraction = String(magnitude % 100).padStart(2, '0')
  return peso.formatToParts(value < 0 ? -wholePesos : wholePesos)
    .map(part => part.type === 'fraction' ? fraction : part.value).join('')
}

export function parseCentavos(value: string) {
  const [whole, fraction = ''] = value.split('.')
  return Number(whole) * 100 + Number(fraction.padEnd(2, '0'))
}
