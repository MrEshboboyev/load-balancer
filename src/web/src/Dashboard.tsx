import { useEffect, useState, type ReactNode } from 'react'
import { createPortal } from 'react-dom'
import { Activity, ArrowRightLeft, ChevronDown, CircleAlert, Clock3, Play, RotateCcw, SlidersHorizontal, Square, Zap, SendHorizontal, Plus, X } from 'lucide-react'
import { algorithms, type Config, type Sample, type Send, type Snapshot } from './telemetry'

const stats = [
  ['total', 'Total requests', ArrowRightLeft, '#3465ef', ''],
  ['rps', 'Throughput', Activity, '#8658e8', 'req/s'],
  ['latency', 'Avg. latency', Clock3, '#009e88', 'ms'],
  ['errors', 'Error rate', CircleAlert, '#ef7651', '%']
] as const

function Sparkline({ data, id }: { data: number[], id: string }) {
  if (data.length < 2) return null
  const min = Math.min(...data), max = Math.max(...data)
  const points = data.map((value, i) => (i * 106 / (data.length - 1)).toFixed(1) + ',' +
    (max === min ? 25 : 31 - (value - min) / (max - min) * 25).toFixed(1)).join(' ')
  return <svg className="sparkline" viewBox="0 0 108 40" preserveAspectRatio="none" aria-hidden="true">
    <defs><linearGradient id={id} x1="0" x2="0" y1="0" y2="1">
      <stop stopColor="currentColor" stopOpacity=".19"/><stop offset="1" stopColor="currentColor" stopOpacity="0"/>
    </linearGradient></defs>
    <polygon fill={'url(#'+id+')'} points={'0,40 '+points+' 106,40'}/>
    <polyline fill="none" stroke="currentColor" strokeWidth="2" strokeLinejoin="round" points={points}/>
  </svg>
}

export function Metrics({ samples }: { samples: Sample[] }) {
  const latest = samples.at(-1)
  return <section className="panel metrics">
    {stats.map(([id, label, Icon, color, unit]) =>
      <div className="stat" key={id} style={{color}}>
        <div><Icon size={17}/><span>{label}</span></div>
        <strong>{latest ? latest[id].toLocaleString('en-US') : '–'}<small>{unit}</small></strong>
        <Sparkline data={samples.map(s => s[id])} id={id}/>
      </div>)}
  </section>
}

function Slider({ label, value, min = 0, max, step, unit, onChange }:
  { label: string, value: number, min?: number, max: number, step: number, unit: string, onChange: (n: number) => void }) {
  const [draft, edit] = useState<number>()
  const current = draft ?? value
  const progress = 100 * (current - min) / (max - min)
  function commit() {
    if (draft == null) return
    onChange(draft)
    edit(undefined)
  }
  return <label className="slider">
    <span>{label}<output>{current}{unit}</output></span>
    <input type="range" aria-label={label} min={min} max={max} step={step} value={current}
      style={{ background: `linear-gradient(to right, var(--blue) ${progress}%, var(--line) ${progress}%)` }}
      onChange={e => edit(+e.target.value)} onPointerUp={commit} onKeyUp={commit} onBlur={commit}
      onPointerCancel={() => edit(undefined)}/>
  </label>
}

export function Controls({ config, send }: { config: Config, send: Send }) {
  const [busy, burst] = useState(false)
  const update = (body: Partial<Config>) => send('traffic/config', body)
  return <section className="panel controls">
    <div className="panelHead">
      <h2><SlidersHorizontal/>Traffic controls</h2>
      <button className="icon" title="Reset traffic settings"
        onClick={() => update({ algorithm: 'RoundRobin', rps: 4, delayMs: 250, errorPercent: 0 })}><RotateCcw/></button>
    </div>
    <div className="settings">
      <label>Algorithm
        <div className="select">
          <select aria-label="Algorithm" value={config.algorithm} onChange={e => update({ algorithm: e.target.value as Config['algorithm'] })}>
            {Object.entries(algorithms).map(([key,label]) => <option key={key} value={key}>{label}</option>)}
          </select><ChevronDown/>
        </div>
      </label>
      <Slider label="Requests per second" min={1} max={50} step={1} value={config.rps} unit=" RPS" onChange={rps => update({ rps })}/>
      <Slider label="Worker delay" max={5000} step={50} value={config.delayMs} unit=" ms" onChange={delayMs => update({ delayMs })}/>
      <Slider label="Error injection" max={100} step={1} value={config.errorPercent} unit="%" onChange={errorPercent => update({ errorPercent })}/>
      <div className="actions">
        <button className="primary" onClick={() => send('traffic/' + (config.running ? 'stop' : 'start'))}>
          {config.running ? <><Square fill="currentColor"/>Stop traffic</> : <><Play fill="currentColor"/>Start traffic</>}
        </button>
        <button className="outline" disabled={busy} title="Send 10 requests" onClick={async () => {
          burst(true); await send('traffic/burst?count=10'); burst(false)
        }}><Zap/>{busy ? 'Sending' : 'Burst'}</button>
      </div>
    </div>
  </section>
}

// Move the same actions into the browser's fullscreen layer. The form stays
// mounted, including validation, selected worker, headers and pending state.
function DispatchDock({children}:{children:ReactNode}) {
  const [dock,setDock]=useState<Element|null>(null)
  useEffect(()=>{
    const sync=()=>setDock(document.fullscreenElement?.querySelector('.fullscreenDispatch') ?? null)
    document.addEventListener('fullscreenchange',sync)
    return ()=>document.removeEventListener('fullscreenchange',sync)
  },[])
  return dock ? createPortal(children,dock) : children
}

export function RequestPanel({state, send, online}: { state: Snapshot, send: Send, online: boolean }) {
  const [id, identify] = useState('')
  const [busy, sending] = useState(false)
  const [delay, changeDelay] = useState(250)
  const [target, changeTarget] = useState('')
  const [failOnce, fail] = useState(false)
  const [bursting, setBursting] = useState(false)
  const [headers, setHeaders] = useState<string[][]>([])
  const {config, nodes} = state
  const ready = online && nodes.some(n => n.status !== 'Starting')

  return <section className="panel controls">
    <div className="panelHead">
      <h2><SlidersHorizontal/>Request settings</h2>
      <button className="icon" title="Reset request settings" onClick={() => {
        identify(''); changeDelay(250); changeTarget(''); fail(false); setHeaders([])
        send('traffic/config', {algorithm:'RoundRobin'})
      }}><RotateCcw/></button>
    </div>
    <form id="request-settings" className="settings manual" onSubmit={async e => {
      e.preventDefault()
      if (busy) return
      sending(true)
      await send('journey/send', {requestId:id || undefined, delayMs:delay, target:target || undefined,
        failOnce, headers:Object.fromEntries(headers)})
      sending(false)
    }}>
      <label>Algorithm
        <div className="select"><select aria-label="Algorithm" value={config.algorithm}
          onChange={e => send('traffic/config', {algorithm:e.target.value})}>
          {Object.entries(algorithms).map(([key,label]) => <option key={key} value={key}>{label}</option>)}
        </select><ChevronDown/></div>
      </label>
      <label>Request ID<input className="textInput" placeholder="Auto-generated" value={id} maxLength={64}
        pattern="[a-zA-Z0-9_\-]+" title="Letters, digits, underscores and dashes" onChange={e => identify(e.target.value)}/></label>
      <label>First attempt
        <div className="select"><select aria-label="First attempt" value={target} onChange={e => changeTarget(e.target.value)}>
          <option value="">Use routing algorithm</option>
          {nodes.map(n => <option key={n.id} disabled={n.draining} value={n.id}>Test {n.id} · {n.running ? n.status : 'Stopped'}</option>)}
        </select><ChevronDown/></div>
      </label>
      <div className="delay">
        <label htmlFor="workDelay">Worker delay</label>
        <span><input aria-label="Delay in milliseconds" type="number" min="0" max="5000" value={delay}
          onChange={e => changeDelay(+e.target.value)}/> ms</span>
        <input type="range" id="workDelay" min="0" max="5000" value={delay}
          onChange={e => changeDelay(+e.target.value)}
          style={{ background: `linear-gradient(to right, var(--blue) ${delay/50}%, var(--line) ${delay/50}%)` }}/>
      </div>
      <div className="extra">
        <label><input type="checkbox" checked={failOnce} onChange={e => fail(e.target.checked)}/> Fail once</label>
        <button type="button" disabled={headers.length >= 16} onClick={() => setHeaders([...headers,['','']])}><Plus/>Header</button>
      </div>
      {headers.map((pair,i) => <div className="headerPair" key={i}>
        {pair.map((v,k) => <input className="textInput" key={k} placeholder={k ? 'Value' : 'X-Name'} value={v}
          maxLength={k ? 512 : 64} required={!k} aria-label={k ? 'Header value' : 'Header name'}
          onChange={e => setHeaders(headers.map((p,j) => i === j ? p.map((val,key) => key === k ? e.target.value : val) : p))}/>)}
        <button className="icon" type="button" title="Remove header" onClick={() => setHeaders(headers.filter((_,j) => j !== i))}><X/></button>
      </div>)}
      <DispatchDock>{config.running
        ? <button className="outline" type="button" onClick={() => send('traffic/stop')}>Stop load test</button>
        : <div className="dispatchButtons">
          <button type="submit" form="request-settings" className="primary" disabled={busy || !ready}>
            <SendHorizontal/>{busy ? 'In flight…' : 'Send 1 Request'}
          </button>
          <button type="button" className="outline" disabled={bursting || !ready}
            title="Five concurrent requests using the routing algorithm, worker delay and Fail once setting"
            onClick={async () => {
              setBursting(true)
              await send('traffic/burst?count=5&delayMs='+delay+'&failOnce='+failOnce)
              setBursting(false)
            }}><Zap/>Send Burst (5)</button>
        </div>}</DispatchDock>
    </form>
  </section>
}
