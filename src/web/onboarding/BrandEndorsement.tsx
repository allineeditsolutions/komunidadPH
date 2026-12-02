import logo from './branding/all-i-need-horizontal.png'

export function BrandEndorsement() {
  return <footer className="brand-endorsement">
    <span>Powered by</span>
    <img src={logo} width={652} height={224} alt="All I Need I.T. Solutions" />
  </footer>
}
