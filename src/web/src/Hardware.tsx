export function Laptop() {
  return <svg className="laptop" viewBox="0 0 136 120" aria-hidden="true">
    <defs>
      <linearGradient id="metal" x2="1" y2="1"><stop stopColor="#f9fcff"/><stop offset="1" stopColor="#b1c3e5"/></linearGradient>
      <linearGradient id="screen" x2=".9" y2="1"><stop stopColor="#162957"/><stop offset="1" stopColor="#355ec9"/></linearGradient>
    </defs>
    <path d="M7 84L82 119l47-24-73-34Z" fill="#a7bde7" opacity=".45"/>
    <g stroke="#566d97" strokeWidth="1.5" strokeLinejoin="round">
      <path d="M49 60V12q0-8 8-7l67 30q5 2 5 9v48l-5 3Z" fill="url(#metal)"/>
      <path d="M47 61V14q0-8 7-5l65 29q5 2 5 8v49Z" fill="#254373"/>
      <path d="M52 58V15l67 30v43Z" fill="url(#screen)" stroke="#5477b2"/>
      <path d="M6 81l76 31 47-22v5l-43 21q-4 2-9 0L9 86q-3-2-3-5Z" fill="#9db1d3"/>
      <path d="M6 81l41-20 77 34-42 19Z" fill="url(#metal)"/>
    </g>
    <path d="M70 38l9 11-9 4m15 5 12 5" fill="none" stroke="#a5f3ff" strokeWidth="3.4" strokeLinecap="round" strokeLinejoin="round"/>
    <g transform="matrix(1 .44 -1 .48 48 66)">
      <rect width="63" height="19" rx="2" fill="#50688d"/>
      {[3,8,13].map(y => <path key={y} d={'M3 '+y+'h57'} stroke="#a7bbde" strokeWidth="2" strokeDasharray="4 2"/>)}
      <rect x="21" y="23" width="22" height="10" rx="2" fill="#b4c6e3" stroke="#95accd"/>
    </g>
  </svg>
}

export function Balancer() {
  return <svg className="balancer" viewBox="0 0 144 135" aria-hidden="true">
    <defs>
      <linearGradient id="face"><stop stopColor="#4e81ff"/><stop offset=".5" stopColor="#315fee"/><stop offset=".51" stopColor="#2247cf"/><stop offset="1" stopColor="#1a39a9"/></linearGradient>
      <linearGradient id="top" x2="1" y2="1"><stop stopColor="#77acff"/><stop offset=".75" stopColor="#396bff"/><stop offset="1" stopColor="#3455ed"/></linearGradient>
    </defs>
    <path d="M4 97L72 63l68 34-68 36Z" fill="#aec6fc" opacity=".5"/>
    {[46,23,0].map(y => <g key={y} transform={'translate(0 '+y+')'}>
      <path d="M9 39H135V55Q135 59 130 62L78 88Q72 91 66 88L14 62Q9 59 9 55Z" fill="url(#face)" stroke="#2142b3" strokeWidth="1.4"/>
      <path d="M12 36L66 9Q72 6 78 9L132 36Q139 40 132 44L78 71Q72 74 66 71L12 44Q5 40 12 36Z" fill={y ? '#163fb5' : 'url(#top)'} stroke={y ? '#87cfff' : '#3867ec'} strokeWidth="1.6"/>
      <path d="M21 55l9 4.5" stroke="#99f4ff" strokeWidth="3.2" strokeLinecap="round"/>
      <path d="M123 54l-13 6" stroke="#6389ff" strokeWidth="2.5" strokeDasharray="2 2"/>
    </g>)}
    <g fill="none" stroke="white" strokeWidth="4" strokeLinecap="round" strokeLinejoin="round">
      <path d="M50 50l43-21m-31 15c14-7 2-14 8-17l5-3m-3 15c12-5 22 2 29-2l4-2"/>
      <path d="M86 28l10-1-2 6M65 24l12-2-2 6m22 5 11 1-2 6"/>
    </g>
  </svg>
}

export function Server({ active }: { active: boolean }) {
  return <svg className="server" viewBox="0 0 64 66" aria-hidden="true">
    {[28,14,0].map(y => <g key={y} transform={'translate(0 '+y+')'} stroke="#7387a7" strokeWidth="1" strokeLinejoin="round">
      <path d="M3 14v12l29 12 29-12V14Z" fill="#9db0cd"/>
      <path d="M3 14v12l29 12V26Z" fill="#d3def0"/>
      <path d="M3 14L32 2l29 12-29 12Z" fill="#eef4ff"/>
      <path d="M8 22l10 4" stroke="#4b628a" strokeWidth="2.3" strokeLinecap="round"/>
      <circle cx="25" cy="29" r="1.7" stroke="none" fill={active ? '#00af85' : '#ed604f'}/>
      <path d="M39 29l16-7" stroke="#7489ad" strokeWidth="2.3" strokeDasharray="2 2"/>
    </g>)}
  </svg>
}
