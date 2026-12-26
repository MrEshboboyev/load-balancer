import { useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react'
import { Crosshair, Map as MapIcon, Activity, Network, Pause, Play, Power, RotateCcw, ChevronLeft, ChevronRight } from 'lucide-react'
import { Laptop, Balancer, Server } from './Hardware'
import { algorithms, type Player, type Send, type Snapshot, type Worker } from './telemetry'

import { AvatarMap, Cockpit, JourneyHud, type MapGeometry } from './Avatar'

function branch(x: number, y: number, end: number, dest: number) {
  if (y === dest) return `M${x} ${y} H${end}`
  const bend = (end + x) / 2
  const radius = Math.min(22, Math.abs(end - x) / 3, Math.abs(dest - y) / 3)
  const dy = Math.sign(dest - y) * radius
  return `M${x} ${y} H${bend-radius} Q${bend} ${y} ${bend} ${y+dy} V${dest-dy} Q${bend} ${dest} ${bend+radius} ${dest} H${end}`
}

type Props = {
  state: Snapshot, player: Player, send: Send, onWorker: (worker: Worker) => void
}

function useGameKeys(player: Player, toggleFullscreen:()=>void) {
  useEffect(() => {
    function press(event: KeyboardEvent) {
      if (!player.current || event.defaultPrevented || event.isComposing ||
        event.ctrlKey || event.altKey || event.metaKey || document.querySelector('dialog[open]')) return
      const field = event.target
      if (field instanceof HTMLElement && (field.isContentEditable || field.closest('input,textarea,select'))) return
      const key = event.key.toLowerCase()
      const { index, trace, jump, toggle, replay } = player
      switch (key) {
        case 'arrowright': case 'd': if (index+1 < trace.length) jump(index+1); break
        case 'arrowleft': case 'a': if (index > 0) jump(index-1); break
        case ' ': if (!event.repeat) toggle(); break
        case 'r': if (!event.repeat) replay(); break
        case 'f': if (!event.repeat) toggleFullscreen(); break
        case 'escape': if (document.fullscreenElement) toggleFullscreen(); else return; break
        default: return
      }
      event.preventDefault()
    }
    window.addEventListener('keydown',press)
    return () => window.removeEventListener('keydown',press)
  }, [player,toggleFullscreen])
}

function Playback({player}: {player: Player}) {
  const { trace, current, index, playing, toggle, jump, replay } = player
  return <div className="playback">
    <button className="icon" title="Previous hop (← or A)" aria-keyshortcuts="ArrowLeft A" aria-label="Prev" disabled={!index} onClick={() => jump(index-1)}><ChevronLeft/></button>
    <button className="play small" title="Play or pause (Space)" aria-keyshortcuts="Space" disabled={!current} onClick={toggle}>
      {playing ? <><Pause/>Pause</> : <><Play/>Play Journey</>}
    </button>
    <button className="icon" title="Next hop (→ or D)" aria-keyshortcuts="ArrowRight D" aria-label="Next" disabled={index+1 >= trace.length} onClick={() => jump(index+1)}><ChevronRight/></button>
    <label className="speed"><span>Speed</span>
      <select aria-label="Playback Speed" value={player.speed} onChange={e=>{
        player.setSpeed(Number(e.target.value))
        e.currentTarget.blur()
      }}>
        {[.25,.5,1,2].map(speed=><option key={speed} value={speed}>{speed}×</option>)}
      </select>
    </label>
    <div className="ticks">
      {trace.map((hop,i) => <button key={hop.seq} title={hop.kind} aria-label={'Hop '+hop.hopIndex+' '+hop.kind}
        className={(i <= index ? 'seen ' : '')+(i === index ? 'here ' : '')+(hop.status >= 400 ? 'fault' : '')}
        onClick={() => jump(i)}/>)}
    </div>
    <span className="position">Hop {current?.hopIndex ?? 0} / {trace.length}</span>
    <button className="outline small" title="Replay (R)" aria-keyshortcuts="R" onClick={replay} disabled={!current}><RotateCcw/>Replay Same Request</button>
    <div className="fullscreenDispatch"/>
  </div>
}

export function Topology({ state, player, send, onWorker }: Props) {
  const [cockpit, setCockpit] = useState(true)
  const viewport=useRef<HTMLElement>(null)
  const [screenError,setScreenError]=useState(false)
  async function toggleFullscreen() {
    const el=viewport.current
    if (!el) return
    setScreenError(false)
    try {
      if (document.fullscreenElement===el) await document.exitFullscreen()
      else await el.requestFullscreen()
    } catch { setScreenError(true) }
  }
  useGameKeys(player,toggleFullscreen)
  const inFlightView = cockpit && !!player.current
  const board = useRef<HTMLDivElement>(null)
  const [{ width, height }, size] = useState({ width: 0, height: 0 })
  useLayoutEffect(() => {
    if (inFlightView) return
    const observer = new ResizeObserver(([rect]) => size(rect.contentRect))
    observer.observe(board.current!)
    return () => observer.disconnect()
  }, [inFlightView])
  const {nodes, config} = state
  const ready = nodes.filter(n => n.healthy && !n.draining).length
  const {current, trace, index, pinned} = player
  const offline = nodes.filter(n => !n.healthy || n.draining).map(n => n.id).join(',')
  const ids = nodes.map(n => n.id).join(',')
  const map = useMemo<MapGeometry>(() => {
    const cy = height/2, client = width*.125, proxy = width*.423
    const end = width*.96 - Math.min(252, width < 610 ? width*.365 : Math.max(196,width*.285))
    const points: MapGeometry['points'] = { client:{x:client,y:cy}, proxy:{x:proxy,y:cy} }
    const paths: MapGeometry['paths'] = { client:branch(client,cy,proxy,cy) }
    ids.split(',').forEach((id,i) => {
      const y = height*(.183 + .317*i)
      points[id] = {x:end,y}
      paths[id] = branch(proxy,cy,end,y)
    })
    return {width,height,points,paths,offline:offline.split(',')}
  }, [width,height,offline,ids])
  const recorded = trace.slice(0,index+1).find(h => h.algorithm)?.algorithm
  const algorithm = current ? recorded : config.algorithm
  return <section className="panel topology">
    <div className="panelHead">
      <h2><Network/>Packet journey</h2>
      <div className="inline">
        {pinned && <button className="tag" onClick={player.latest}>Follow latest</button>}
        <div className="cameraMode" role="group" aria-label="Avatar Mode">
          <button aria-pressed={cockpit} onClick={() => setCockpit(true)}><Crosshair/>Cockpit POV</button>
          <button aria-pressed={!cockpit} onClick={() => setCockpit(false)}><MapIcon/>Topology Map</button>
        </div>
      </div>
    </div>
    {inFlightView ? <Cockpit player={player} workers={nodes} viewport={viewport} toggleFullscreen={toggleFullscreen}>
      {screenError && <div role="alert">Fullscreen unavailable. Check your browser permissions.</div>}
      <Playback player={player}/>
    </Cockpit> : <div className="board" ref={board}>
      <AvatarMap map={map} player={player} follow>
        <div className="machine client">
          <Laptop/>
          <div><b>Client</b><span>HTTP requests</span></div>
        </div>
        <div className="machine proxy">
          <Balancer/>
          <div><b>Load balancer</b><span>{algorithm ? algorithms[algorithm] : '—'}</span></div>
        </div>
        {nodes.map((n, i) => <div key={n.id} className={'node ' + n.status}
          style={{ top: map.points[n.id].y, left: map.points[n.id].x, right: '4%' }}>
          <button className="nodeInfo" onClick={() => onWorker(n)} title={'Inspect ' + n.id}>
            <Server active={n.healthy && !n.draining}/>
            <span>
              <b>Worker {i + 1}<span className="port">:{n.port}</span></b>
              <small><i className="dot"/>{n.status}</small>
              <small className="active">{n.active} active{algorithm === 'WeightedRoundRobin' && ' · ×' + n.weight}</small>
            </span>
          </button>
          <button className="icon power" title={(n.running ? 'Kill ' : 'Revive ') + n.id}
            onClick={() => send('nodes/' + n.id + (n.running ? '/kill' : '/revive'))}><Power/></button>
        </div>)}
      </AvatarMap>
    </div>}
    {!cockpit && current && <JourneyHud player={player}/>}
    {!cockpit && <div className="topoFoot">
      <span className="monitor" title={`Probe every ${state.probeMs} ms`}>
        <Activity/>Health monitor
        <b className={ready < nodes.length ? 'warn' : ''}>{ready}/{nodes.length} healthy</b>
      </span>
      <span className="legend"><i/>Request<i/>Response<i/>Error</span>
    </div>}
    {!inFlightView && <Playback player={player}/>}
  </section>
}
