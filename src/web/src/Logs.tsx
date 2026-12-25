import { useEffect, useState } from 'react'
import { ArrowRight, ChevronDown, ChevronUp, Check, Copy, FileJson2, Search, Terminal } from 'lucide-react'
import { timestamp, type Hop, type Probe } from './telemetry'

export function Inspector({current}: {current?: Hop}) {
  const [copied, copiedLine] = useState('')
  return <section className="panel inspector">
    <div className="panelHead">
      <h2><FileJson2/>Journey Inspector</h2>
      {current && <button className="icon" title="Copy JSON" onClick={async () => {
        await navigator.clipboard.writeText(current.rawLine)
        copiedLine(current.rawLine)
      }}>{copied === current.rawLine ? <Check/> : <Copy/>}</button>}
    </div>
    {current ? <>
      <div className="inspectorStatus">
        <code>#{current.seq}</code><b>{current.kind}</b>
        <span className={current.status >= 400 ? 'bad code' : 'code'}>{current.status || 'In flight'}</span>
      </div>
      <pre data-seq={current.seq}>{current.rawLine}</pre>
    </> : <p className="empty">Select a hop to inspect its JSON log entry.</p>}
  </section>
}

function ProbeTable({probes}: {probes: Probe[]}) {
  const [history, setHistory] = useState<Probe[]>([])
  const [error, setError] = useState(false)
  useEffect(() => {
    const controller = new AbortController()
    fetch('/api/logs?kind=Probe&limit=150', {signal:controller.signal})
      .then(response => {
        if (!response.ok) throw new Error()
        return response.json()
      }).then(setHistory).catch(() => { if (!controller.signal.aborted) setError(true) })
    return () => controller.abort()
  }, [])
  const list = new Map([...history, ...probes].map(e => [e.time + e.seq, e]))
  return <div className="tableWrap">
    {error && <p className="empty">Probe history is unavailable. Showing live checks.</p>}
    <table>
      <thead><tr>{['Time','Event','Node','Status','Latency'].map(c => <th key={c}>{c}</th>)}</tr></thead>
      <tbody>{[...list.values()].sort((a,b) => b.time.localeCompare(a.time)).slice(0,150).map(e =>
        <tr key={e.time+e.seq}><td>{timestamp(e)}</td><td>{e.kind}</td><td>{e.node}</td>
          <td><span className={'code '+(e.status >= 400 ? 'bad' : '')}>{e.status}</span></td>
          <td>{e.latencyMs} ms</td></tr>)}</tbody>
    </table>
  </div>
}

export function LogDrawer({ rows, probes, openTrace, current }: {
  rows: Hop[], probes: Probe[], openTrace: (id: string, row?: Hop) => void, current?: Hop
}) {
  const [filter, select] = useState('Journeys')
  const [query, search] = useState('')
  const [collapsed, collapse] = useState(false)
  const list = rows.filter(e => e.requestId.includes(query.trim())).slice(-200).reverse()
  return <section className="panel logPanel">
    <div className="panelHead">
      <h2><Terminal/>Live logs<i className="dot"/></h2>
      <div className="tools">
        {filter === 'Journeys' && <form onSubmit={e => { e.preventDefault(); if (query.trim()) openTrace(query.trim()) }}>
          <Search/>
          <input placeholder="Search request ID" aria-label="Search request ID" value={query}
            type="search" onChange={e => search(e.target.value)} maxLength={64}/>
          {query ? <button title="Open saved request ID"><ArrowRight/></button> : null}
        </form>}
        <div className="select filter">
          <select aria-label="Log filter" value={filter} onChange={e => select(e.target.value)}>
            <option>Journeys</option><option>Probes</option>
          </select><ChevronDown/>
        </div>
        <button className="icon" title={collapsed ? 'Expand logs' : 'Collapse logs'} onClick={() => collapse(!collapsed)}>
          {collapsed ? <ChevronDown/> : <ChevronUp/>}
        </button>
      </div>
    </div>
    {!collapsed && (filter === 'Probes' ? <ProbeTable probes={probes}/> : <div className="tableWrap">
      <table>
        <thead><tr>{['Time','Request ID','Hop','Event','Node','Status','Elapsed'].map(c => <th key={c}>{c}</th>)}</tr></thead>
        <tbody>{list.map(e => <tr key={e.seq} data-request-id={e.requestId} data-seq={e.seq}
          className={'clickable' + (current?.journeyId === e.journeyId && current.seq === e.seq ? ' highlighted' : '')}
          onClick={() => openTrace(e.requestId,e)}>
          <td>{timestamp(e)}</td>
          <td><button title={e.requestId}>{e.requestId}</button></td>
          <td>{e.hopIndex}</td><td>{e.kind}</td><td>{e.node}</td>
          <td>{e.status ? <span className={'code ' + (e.status >= 400 ? 'bad' : '')}>{e.status}</span> : '—'}</td>
          <td>{e.elapsedMs} ms</td>
        </tr>)}</tbody>
      </table>
      {!list.length && <p className="empty">{query ? 'Press Enter with a full request ID to search saved logs.' :
        'Send one request to see its journey here.'}</p>}
    </div>)}
  </section>
}
