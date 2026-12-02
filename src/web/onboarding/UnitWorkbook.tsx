import { useState } from 'react'
import { describe, postFile } from './api'

type Result = {
  importId: string | null
  reviewHash: string
  unitCount: number
  occupancyCount: number
  issues: { row: number; code: string; sheet: string | null }[]
}

const workbookType = 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet'
const messages: Record<string, string> = {
  'import.invalid_workbook': 'The workbook could not be read. Save it as .xlsx and try again.',
  'import.property_sheets_required': 'Use the two worksheets in the template.',
  'import.property_sheet_required': 'This worksheet is required, even when it has no data rows.',
  'import.property_header_invalid': 'Keep the template headers in row 1.',
  'import.property_columns_invalid': 'Use literal values in the template columns.',
  'import.too_many_rows': 'Use up to 1,000 rows per worksheet.',
  'import.empty': 'Add at least one unit or occupancy.',
  'import.invalid_unit_code': 'Enter a valid unit code.',
  'import.unit_exists': 'This code already exists in the association or workbook.',
  'import.invalid_area': 'Enter a positive area with up to two decimal places.',
  'import.invalid_location': 'Use the full path of an existing block or floor.',
  'import.unknown_unit': 'Use a unit code listed in this workbook or already in the association.',
  'import.invalid_occupant': 'Check the name, person type, relationship, and YYYY-MM-DD dates. A tenant needs an end date.',
  'import.occupancy_overlap': 'This term conflicts with another occupancy for the unit.',
  'import.person_reference_mismatch': 'Use the same name and person type wherever a person reference repeats.',
}

export function UnitWorkbook({ unitsPath, onImported }: { unitsPath: string; onImported: () => Promise<void> }) {
  const [file, setFile] = useState<File>()
  const [result, setResult] = useState<Result>()
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)

  async function upload(reviewHash?: string) {
    if (!file || !file.name.toLowerCase().endsWith('.xlsx') || file.size > 2 * 1024 * 1024) {
      setError('Choose an Excel .xlsx workbook up to 2 MB.')
      return
    }
    setBusy(true)
    setError('')
    try {
      const path = unitsPath + '/imports' + (reviewHash ? '?reviewHash=' + encodeURIComponent(reviewHash) : '')
      const response = await postFile<Result>(path, file, workbookType)
      setResult(response)
      if (response.importId) await onImported()
    } catch (cause) {
      setError(describe(cause))
    } finally {
      setBusy(false)
    }
  }

  return <details className="unit-import">
    <summary>Import units and occupants from Excel</summary>
    <p><a className="resolution-link" href={import.meta.env.BASE_URL + 'units-and-occupants-template.xlsx'} download>Download the units and occupants template</a></p>
    <p>Use the Units and Occupants sheets. Enter dates as YYYY-MM-DD. Location paths and person references are optional.</p>
    <details>
      <summary>Workbook column values</summary>
      <ul>
        <li>Location path uses the full label from the unit drawer, for example <code>Phase P1 / Block B4</code>.</li>
        <li>Person type uses <code>Individual</code> or <code>Corporate</code>.</li>
        <li>Relationship uses <code>Owner</code>, <code>CoOwner</code>, <code>Tenant</code>, or <code>Household</code>. Tenants need an end date.</li>
        <li>Repeat a person reference on rows that refer to the same person within this workbook.</li>
      </ul>
    </details>
    <form className="opening-upload" onSubmit={event => { event.preventDefault(); void upload() }}>
      <label className="field">Units and occupants workbook
        <input type="file" accept=".xlsx" required disabled={busy} onChange={event => {
          setFile(event.target.files?.[0])
          setResult(undefined)
          setError('')
        }} />
      </label>
      <button type="submit" disabled={busy || !file}>Validate workbook</button>
    </form>
    {error && <p className="message error" role="alert">{error}</p>}
    {result && (result.issues.length > 0 ? <div className="message error" role="alert">
      <strong>Fix these issues and validate again.</strong>
      <ul>{result.issues.map((issue, index) => <li key={index}>
        {issue.sheet && `${issue.sheet} · `}{issue.row > 0 && `Row ${issue.row} · `}{messages[issue.code] ?? issue.code}
      </li>)}</ul>
    </div> : <div className="message">
      <p role="status">{result.importId ? 'Import saved.' : 'Workbook ready to import.'} {result.unitCount} units · {result.occupancyCount} occupancy records</p>
      {!result.importId && <button type="button" disabled={busy} onClick={() => void upload(result.reviewHash)}>Confirm import</button>}
    </div>)}
  </details>
}
