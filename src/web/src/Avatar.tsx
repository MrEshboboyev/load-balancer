import { lazy, Suspense, useLayoutEffect, useRef, type ReactNode, type Ref } from 'react'
import { Clock3, MapPin, Route, ShieldAlert, Timer, Radio, ChevronsRight, Maximize, Minimize } from 'lucide-react'
import { algorithms, type Hop, type Player, type Worker } from './telemetry'
import { flightMs, responseLeg } from './neighbors'

const Tunnel = lazy(() => import('./Tunnel'))

export type Point = { x: number, y: number }
export type MapGeometry = {
  width: number, height: number, offline: string[], points: Record<string, Point>, paths: Record<string, string>
}

// Each edge is defined once, in the outbound direction. A retry returns to the
// proxy before the next forward. Its node field identifies the excluded worker.
function locationAt(trace: Hop[], i: number): string {
  const hop = trace[i]
  if (hop.kind === 'RetryExcluded') return 'proxy'
  if (hop.kind === 'ClientDisconnected' && i > 0) return locationAt(trace, i-1)
  return hop.node
}

function edgeAt(map: MapGeometry, trace: Hop[], i: number) {
  if (i <= 0) return
  const from = locationAt(trace,i-1), to = locationAt(trace,i)
  if (from === to || (from !== 'proxy' && to !== 'proxy')) return
  const leg = to === 'proxy' ? from : to
  const path = map.paths[leg]
  if (path) return { path, reverse: leg === 'client' ? to === 'client' : to === 'proxy' }
}

function action(h: Hop) {
  switch (h.kind) {
    case 'ClientSent': return h.source === 'http-edge' ? 'External request arrived at the HTTP edge.' : 'Client sent ' + h.detail
    case 'ProxyReceived': return 'Proxy received GET ' + h.detail
    case 'AlgorithmSelected': return h.detail ?? (h.algorithm && 'Selected ' + algorithms[h.algorithm])
    case 'ForwardingToWorker': return `Attempt ${h.attempt} · Forwarding ${h.detail} to ${h.node}`
    case 'WorkerFailed': return h.source === 'worker' ? `${h.node} returned HTTP ${h.status}.` : `Proxy recorded HTTP ${h.status} contacting ${h.node}.`
    case 'RetryExcluded': return `Proxy excluded ${h.node} from the retry.`
    case 'WorkerResponded': return `${h.node} returned HTTP ${h.status}.`
    case 'ProxyCompleted': return `Proxy completed with HTTP ${h.status} · ${h.detail}`
    case 'ClientReceived': return h.source === 'http-edge' ? 'Server finished writing the external response.' : 'Client read the response body.'
    default: return h.detail ?? h.kind
  }
}

export function JourneyHud({ player }: {player: Player}) {
  const {current:h, trace, index} = player
  if (!h) return null
  const algorithm = trace.slice(0,index+1).find(e => e.algorithm)?.algorithm
  const detour = (h.kind === 'WorkerFailed' || h.kind === 'RetryExcluded') && [502,503].includes(h.status)
  return <div className="hud" data-seq={h.seq} aria-label="Journey HUD">
    <div className="hudStats">
      <strong data-field="node"><MapPin/>{h.node}</strong>
      <span data-field="hop">Hop {h.hopIndex} / {trace.length}</span>
      <span data-field="elapsed" title="Since dispatch"><Clock3/>{h.elapsedMs} ms elapsed</span>
      <span data-field="latency" title="Recorded latency at this hop"><Timer/>{h.latencyMs} ms latency</span>
      <span data-field="algorithm"><Route/>{algorithm ? algorithms[algorithm] : '—'}</span>
      <b data-field="status" className={h.status >= 400 ? 'failure' : h.status ? 'success' : ''}>
        {h.status ? 'HTTP '+h.status : 'In flight'}
      </b>
    </div>
    <div className="summary">
      {detour && <ShieldAlert className="shield"/>}
      <b>{h.kind}</b><span title={action(h)}>{action(h)}</span>
    </div>
  </div>
}

export function Cockpit({player, workers, viewport, toggleFullscreen, children}: {
  player:Player, workers:Worker[], viewport:Ref<HTMLElement>, toggleFullscreen:()=>void, children:ReactNode
}) {
  const {current:h,trace,index}=player
  if (!h) return null
  const previous = trace[index-1]
  const color = h.status === 504 ? 'timeout' : h.status >= 400 ? 'warning' :
    responseLeg(h) && h.status>=200 && h.status<300 ? 'success' : 'live'
  const boundary = h.source === 'http-edge'
  const retry = h.kind === 'RetryExcluded'
  const algorithm = trace.slice(0,index+1).find(e=>e.algorithm)?.algorithm
  return <section ref={viewport} className={'cockpit '+color} data-request-id={h.requestId} data-gate={h.node} data-kind={h.kind} data-seq={h.seq}>
    <div className="visor">
      <Suspense fallback={<div className="flightError">Loading 3D view…</div>}>
        <Tunnel player={player} workers={workers}/>
      </Suspense>
      {h.status >= 500 && <div className="glitch" key={h.seq}/>}
      <div className="visorTop">
        <span><Radio/>{boundary ? 'HTTP-EDGE / '+(h.kind==='ClientSent'?'INGRESS':'EGRESS') : 'PACKET COCKPIT'}</span>
        <div className="workerStrip" aria-label="Live worker health">
          {workers.map(worker=><span key={worker.id} className={'workerPill '+(worker.healthy&&!worker.draining?'online':'offline')}
            title={worker.status+' · '+worker.active+' active'}>
            <i/>{worker.id}<b>{!worker.healthy?'DOWN':worker.draining?'DRAIN':'UP'} · {worker.active}</b>
          </span>)}
        </div>
        <button className="screenToggle" title="Toggle fullscreen (F)" aria-keyshortcuts="F" onClick={toggleFullscreen}>
          <span className="enterScreen"><Maximize/>Fullscreen</span>
          <span className="exitScreen"><Minimize/>Exit Fullscreen <kbd>Esc</kbd></span>
        </button>
      </div>
      <div className="directionCue">
        {h.kind==='WorkerResponded' && <strong>↶ RESPONSE</strong>}
        {previous && previous.node!==h.node && <>FROM <b>{previous.node}</b><ChevronsRight/></>}
        {retry ? 'EXCLUDED' : previous?.node===h.node ? 'AT' : 'TO'} <b>{h.node}</b>
      </div>
      <div className="visorBottom">
        <span title={h.requestId}>CALLSIGN <b>{h.requestId}</b></span>
        <span data-field="node">GATE <b>{h.node}</b></span>
        <span>HOP <b>{h.hopIndex}/{trace.length}</b></span>
        <span data-field="elapsed">ELAPSED <b>{h.elapsedMs} ms</b></span>
      </div>
    </div>
    <div className="cockpitHud">
      <div><small>{retry ? 'REROUTING' : h.kind==='WorkerFailed' ? 'ROUTE BREACH' : 'ROUTE ACTION'}</small>
        <b title={action(h)}>{action(h)}</b></div>
      <span data-field="algorithm"><Route/>{algorithm ? algorithms[algorithm] : 'Algorithm pending'}</span>
      <span className="cockpitStatus" data-field="status">{h.status>=500 && <ShieldAlert/>}{h.status ? 'HTTP '+h.status : 'IN FLIGHT'}</span>
      <span data-field="latency">LATENCY <b>{h.latencyMs} ms</b></span>
    </div>
    {children}
  </section>
}

function Hero({hop, follow}: {hop:Hop, follow:boolean}) {
  const detour = (hop.kind === 'WorkerFailed' || hop.kind === 'RetryExcluded') && [502,503].includes(hop.status)
  return <>
    {follow && <svg className="hero" viewBox="0 0 60 60" aria-hidden="true">
      <path d="M30 3 53 16v28L30 57 7 44V16Z" fill="currentColor" stroke="white" strokeWidth="2.5" strokeLinejoin="round"/>
      <path d="M30 5 51 17 30 29 9 17Z" fill="white" opacity=".32"/>
      <path d="M30 29l21-12v26L30 55Z" fill="#081848" opacity=".25"/>
      <path d="M20 12l21 12v8" fill="none" stroke="white" strokeWidth="4" strokeLinejoin="round"/>
      <rect x="10" y="22" width="40" height="21" rx="10" fill="#101e41" stroke="white" strokeWidth="2"/>
      <g stroke="#ecffff" strokeWidth="3.6" strokeLinecap="round">
        <path d={hop.status >= 400 ? 'M20 29l4 5-4 4m20-9-4 5 4 4' : 'M22 30v6m16-6v6'}/>
      </g>
      <path d="M25 48h10" stroke="white" strokeWidth="2.5" strokeLinecap="round"/>
    </svg>}
    <span className="badge" title={hop.requestId}><b>{hop.requestId}</b><em>{hop.elapsedMs} ms</em></span>
    {detour && <strong key={hop.seq} className="detour" data-status={hop.status}>
      <ShieldAlert/>{hop.kind === 'RetryExcluded' ? 'Retry' : 'HTTP '+hop.status}
    </strong>}
  </>
}

type Motion = {
  journey: string, index: number, progress: number, backward: boolean, manual: boolean
}

export function AvatarMap({map, player, follow, children}: {
  map: MapGeometry, player: Player, follow:boolean, children: ReactNode
}) {
  const {width, height, points, paths} = map
  const {trace, current, index, playing, speed} = player
  const svg = useRef<SVGSVGElement>(null)
  const scenery = useRef<HTMLDivElement>(null)
  const marker = useRef<HTMLDivElement>(null)
  const trail = useRef<SVGPathElement>(null)
  const motion = useRef<Motion | null>(null)
  const camera = useRef({left:0, top:0, zoom:1})

  useLayoutEffect(() => {
    if (!width || !height) return
    const viewport = svg.current!, layer = scenery.current!, path = trail.current!
    const avatar = marker.current
    const reduced = window.matchMedia('(prefers-reduced-motion: reduce)').matches
    const last = motion.current
    const sameJourney = current && last?.journey === current.journeyId
    if (!current) motion.current = null
    else if (!sameJourney || last.index !== index) {
      const adjacent = sameJourney && Math.abs(last.index - index) === 1
      motion.current = {journey:current.journeyId, index, progress:adjacent && !reduced ? 0 : 1,
        backward:!!adjacent && index < last.index, manual:!playing}
    }
    const move = motion.current
    const edge = move && edgeAt(map,trace,index + (move.backward ? 1 : 0))
    const target = current ? points[locationAt(trace,index)] : undefined
    path.setAttribute('d', edge?.path ?? '')
    const length = edge ? path.getTotalLength() : 0
    if (move && !length) move.progress = 1
    let previous = performance.now(), frame = 0

    function paint(now: number) {
      const delta = Math.max(0, now - previous)
      previous = now
      let point = target
      const moving = move && move.progress < 1 && (playing || move.manual)
      if (edge && move) {
        if (moving) move.progress = Math.min(1, move.progress + delta * speed / flightMs)
        const t = move.progress ** 2 * (3 - 2 * move.progress)
        const reverse = edge.reverse !== move.backward
        point = path.getPointAtLength(length * (reverse ? 1-t : t))
        path.style.strokeDashoffset = String((reverse ? -1 : 1) * (1-t))
        path.style.opacity = move.backward && move.progress === 1 ? '0' : '1'
      }
      // All layers use the same world coordinates. Only the camera and the
      // in-between pixels are interpolated, never the route or its measurements.
      const focus = follow && point
      const zoom = focus ? 1.48 : 1
      const left = focus ? focus.x - width/(2*zoom) : 0
      const top = focus ? focus.y - height/(2*zoom) : 0
      const cam = camera.current
      const ease = reduced || !point ? 1 : 1 - Math.exp(-delta/70)
      cam.left += (left - cam.left)*ease
      cam.top += (top - cam.top)*ease
      cam.zoom += (zoom - cam.zoom)*ease
      const settling = Math.abs(left-cam.left) + Math.abs(top-cam.top) + width*Math.abs(zoom-cam.zoom) > .1
      if (!settling) Object.assign(cam, {left,top,zoom})
      viewport.setAttribute('viewBox', [cam.left,cam.top,width/cam.zoom,height/cam.zoom].join(' '))
      layer.style.transform = `translate(${-cam.left*cam.zoom}px,${-cam.top*cam.zoom}px) scale(${cam.zoom})`
      if (avatar && point) {
        const x = (point.x - cam.left)*cam.zoom, y = (point.y - cam.top)*cam.zoom
        avatar.style.transform = `translate(${x}px,${y}px)`
        avatar.style.setProperty('--badge-offset', Math.max(0,Math.min(119,width*.35)-x)+'px')
      }
      if (moving || settling) frame = requestAnimationFrame(paint)
    }
    paint(previous)
    return () => cancelAnimationFrame(frame)
  }, [current, index, follow, playing, speed, trace, map, points, width, height])

  const color = current && current.status >= 400 ? 'failed' : current?.status ? 'response' : ''
  return <>
    <svg className="wires" ref={svg} width="100%" height="100%" aria-hidden="true">
      {Object.entries(paths).map(([node,d]) => <path key={node} d={d} className={map.offline.includes(node) ? 'offline' : ''}/>)}
      {trace.slice(0,index).map((h,i) => {
        const edge = edgeAt(map, trace, i)
        return edge && <path key={h.seq} className="traceLine" data-hop={h.hopIndex} d={edge.path}/>
      })}
      <path ref={trail} className={'ribbon '+color} pathLength={1} strokeDasharray="1 1"/>
    </svg>
    <div ref={scenery} className="landmarks">{children}</div>
    {current && <div ref={marker} className={'packet '+color+(follow?' avatar':'')}
      data-request-id={current.requestId} data-event={current.kind} data-seq={current.seq}>
      <Hero hop={current} follow={follow}/>
    </div>}
  </>
}
