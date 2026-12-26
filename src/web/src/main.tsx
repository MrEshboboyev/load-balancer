import { useEffect, useRef, useState, type ReactNode } from 'react'
import { createRoot } from 'react-dom/client'
import { BookOpen, Gauge, Moon, RotateCcw, Sun, X } from 'lucide-react'
import '@fontsource-variable/manrope/index.css'
import '@fontsource/ibm-plex-mono/latin-400.css'
import './style.css'
import { useTelemetry } from './telemetry'
import { Controls, Metrics, RequestPanel } from './Dashboard'
import { Topology } from './Topology'
import { LogDrawer, Inspector } from './Logs'

function Modal({ title, close, children }: { title: string, close: () => void, children: ReactNode }) {
  const dialog = useRef<HTMLDialogElement>(null)
  useEffect(() => { dialog.current?.showModal() }, [])
  return <dialog ref={dialog} onCancel={close} onClick={e => { if (e.target === e.currentTarget) close() }}>
    <article>
      <div className="panelHead"><h2>{title}</h2><button className="icon" onClick={close} title="Close"><X/></button></div>
      <div className="modalBody">{children}</div>
    </article>
  </dialog>
}

function App() {
  const [dark, setDark] = useState(localStorage.theme === 'dark')
  const [guide, showGuide] = useState(false)
  const [loadTest, showLoadTest] = useState(false)
  const [nodeId, inspect] = useState('')
  const { state, rows, probes, online, send, error, setError, current, player, openTrace } = useTelemetry()
  const worker = state?.nodes.find(n => n.id === nodeId)
  useEffect(() => {
    document.documentElement.dataset.theme = dark ? 'dark' : 'light'
    localStorage.theme = dark ? 'dark' : 'light'
  }, [dark])

  return <>
    <header><div className="shell">
      <div className="brand"><img src="/relay.svg" alt=""/>Relay</div>
      <h1>Load Balancing Visualizer</h1>
      <div className="inline">
        <span className={'connection' + (online ? '' : ' disconnected')}><i className="dot"/>{online ? 'Connected' : 'Reconnecting'}</span>
        <button className="guide" title="Load test" onClick={() => showLoadTest(true)}><Gauge/><span>Load test</span></button>
        <button onClick={() => showGuide(true)} className="guide" title="Guide"><BookOpen/><span>Guide</span></button>
        <button onClick={() => setDark(!dark)} className="icon" title={dark ? 'Light theme' : 'Dark theme'}>{dark ? <Sun/> : <Moon/>}</button>
      </div>
    </div></header>
    {error && <div role="alert">{error}<button className="icon" onClick={() => setError('')} title="Dismiss"><X/></button></div>}
    {!state ? <p className="empty">Connecting to the Relay proxy…</p> : <main className="shell">
      <div className="session">
        <div className="counts">
          <span><b>{state.session.activeJourneys}</b> active</span>
          <span><b>{state.session.totalJourneys}</b> {state.session.totalJourneys === 1 ? 'journey' : 'journeys'}</span>
          <span><b>{state.session.retries}</b> {state.session.retries === 1 ? 'retry' : 'retries'}</span>
        </div>
        <button className="outline small" onClick={() => send('session/reset')}><RotateCcw/>Reset session</button>
      </div>
      <div className="workspace">
        <Topology state={state} player={player} send={send} onWorker={node => inspect(node.id)}/>
        <RequestPanel state={state} send={send} online={online}/>
      </div>
      <div className="details">
        <LogDrawer key={state.session.sessionId} rows={rows} probes={probes} current={current} openTrace={openTrace}/>
        <Inspector current={current}/>
      </div>
    </main>}
    {worker && <Modal title={worker.id} close={() => inspect('')}>
      <p>{worker.status} on port {worker.port}. {worker.routed} requests routed, {worker.active} active. Routing weight {worker.weight}.</p>
      <p>Draining excludes this worker from new selections and lets active requests finish. Resume restores routing once healthy.</p>
      <button className="primary" onClick={() => {
        send('nodes/' + worker.id + (worker.draining ? '/resume' : '/drain'))
        inspect('')
      }}>{worker.draining ? 'Resume routing' : 'Drain worker'}</button>
    </Modal>}
    {loadTest && state && <Modal title="Load test" close={() => showLoadTest(false)}>
      <p>Start a separate continuous traffic stream or send a burst of ten requests. The diagram follows the latest request. Stop traffic to return to manual dispatch.</p>
      <Controls config={state.config} send={send}/>
      <Metrics samples={state.samples}/>
    </Modal>}
    {guide && <Modal title="Using Relay" close={() => showGuide(false)}>
      <h3>Send one HTTP request</h3>
      <p>Choose an algorithm, then select Send 1 Request. Use a unique request ID or let Relay generate one. Custom headers must start with X-. Use test values only.</p>
      <h3>See a retry</h3>
      <p>Fail once returns a real 503 on the first attempt. To test a stopped worker, use its power button and select it under First attempt. This explicitly tests the closed port. Normal routing skips unhealthy workers. Select a worker's name to drain it.</p>
      <h3>Follow the packet</h3>
      <p>Cockpit POV flies through each recorded gate. The visor shows elapsed time since dispatch and the latency at this hop. Worker health and active counts are live, even during replay. Select Topology Map to see the route or manage workers.</p>
      <p>Use ← / A and → / D to step, Space to play or pause and R to replay the saved trace. Press F for fullscreen and Esc to return. Speed changes playback for every packet. The recorded latency stays the same.</p>
      <p>Shortcuts stay off in text fields and dialogs. Select Probes in Live logs to inspect health checks.</p>
      <p>For external HTTP requests, http-edge marks the request arriving and the server completing its response. Relay cannot observe the remote application reading the response.</p>
      <h3>Start fresh</h3>
      <p>Reset session clears the view for connected dashboards and stops load testing. Saved logs remain searchable by full request ID.</p>
    </Modal>}
  </>
}

createRoot(document.getElementById('root')!).render(<App/>)
