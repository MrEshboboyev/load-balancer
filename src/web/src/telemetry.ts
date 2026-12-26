import { useEffect, useRef, useState } from 'react'
import { hopMs, terminal, useHopTimer, useNeighbors } from './neighbors'

export const algorithms = {
  RoundRobin: 'Round Robin', WeightedRoundRobin: 'Weighted Round Robin',
  LeastConnections: 'Least Connections', IpHash: 'IP Hash'
}
export type Config = {
  algorithm: keyof typeof algorithms
  rps: number
  delayMs: number
  errorPercent: number
  running: boolean
}
export type Worker = {
  id: string
  port: number
  status: string
  healthy: boolean
  draining: boolean
  running: boolean
  weight: number
  active: number
  routed: number
}
export type Sample = { total: number, rps: number, latency: number, errors: number }
export type Session = {
  sessionId: string, sessionStartSeq: number, activeJourneys: number, totalJourneys: number, retries: number
}
export type Snapshot = {
  config: Config, nodes: Worker[], samples: Sample[], probeMs: number,
  healthyAfter: number, unhealthyAfter: number, session: Session
}
export type Hop = {
  seq: number, requestId: string, time: string, kind: string, source: string,
  node: string, status: number, latencyMs: number, algorithm?: keyof typeof algorithms,
  detail?: string, connections?: Record<string, number>, attempt?: number,
  sessionId: string, journeyId: string, hopIndex: number, elapsedMs: number, rawLine: string
}
export type Probe = { kind:'Probe', source:'monitor', status:number, latencyMs:number, seq:number, time:string, node:string }
type Frame = { events: (Hop | Probe)[], state: Snapshot, gap: boolean, replay?: {ticket: number, hops: Hop[]} }
export type Send = (path: string, body?: object) => Promise<void>
export const timestamp = (e: {time: string}) => {
  const date = new Date(e.time)
  return date.toTimeString().slice(0, 8) + '.' + String(date.getMilliseconds()).padStart(3, '0')
}

async function logs(query: string): Promise<Hop[]> {
  const res = await fetch('/api/logs?' + query, { cache: 'no-store' })
  if (!res.ok) throw new Error('Could not load log history.')
  return res.json()
}

function merge(previous: Hop[], batch: Hop[]) {
  const unique = new Map(previous.map(e => [e.seq, e]))
  for (const e of batch) unique.set(e.seq, e)
  return [...unique.values()].sort((a,b) => a.seq - b.seq).slice(-2000)
}

export function useTelemetry() {
  const [state, setState] = useState<Snapshot>()
  const [rows, setRows] = useState<Hop[]>([])
  const [probes, setProbes] = useState<Probe[]>([])
  const [trace, setTrace] = useState<Hop[]>([])
  const [pinned, setPinned] = useState(false)
  const [index, step] = useState(0)
  const [playing, play] = useState(false)
  const [speed, setSpeed] = useState(.5)
  const [burst,setBurst] = useState<{prefix:string,hero:string}>()
  const [online, setOnline] = useState(false)
  const [error, setError] = useState('')
  const pin = useRef(false)
  const riding = useRef(false)
  const requested = useRef('')
  const generation = useRef(0)
  const stream = useRef<WebSocket | null>(null)
  const current = trace[index]
  const next = trace[index+1]
  const neighbors = useNeighbors(rows, trace, index, playing, speed, burst)

  function follow() {
    generation.current++
    pin.current = false
    riding.current = false
    requested.current = ''
    setPinned(false)
  }

  useEffect(() => {
    let disposed = false, reconnect: number, socket: WebSocket, session = ''
    function connect() {
      let initial = true
      socket = new WebSocket((location.protocol === 'https:' ? 'wss://' : 'ws://') + location.host + '/api/events')
      stream.current = socket
      socket.onclose = () => {
        if (disposed) return
        setOnline(false)
        reconnect = window.setTimeout(connect, 1200)
      }
      socket.onmessage = ev => {
        const frame: Frame = JSON.parse(ev.data)
        const { sessionId, sessionStartSeq } = frame.state.session
        const reset = session !== sessionId
        if (reset) {
          session = sessionId
          follow()
          setRows([])
          setProbes([])
          setBurst(undefined)
          setTrace([])
          step(0)
          play(false)
        }
        setState(frame.state)
        setOnline(true)
        if (frame.replay?.ticket === generation.current) {
          const saved = frame.replay.hops
          if (!saved.length || saved.some((h,i) => h.hopIndex !== i + 1)) {
            setError('The saved journey is incomplete or has expired.')
          } else {
            pin.current = true
            setPinned(true)
            setTrace(saved)
            step(0)
            play(true)
          }
        }
        if (initial || frame.gap) {
          // A historical tail can populate the drawer, but cannot dispatch a packet.
          initial = false
          logs('session=true&limit=2000').then(tail => {
            if (disposed || sessionId !== session) return
            const entries = tail.filter(h => h.sessionId === session)
            setRows(previous => merge(previous, entries))
            setTrace(previous => previous.length
              ? merge(previous, entries.filter(e => e.journeyId === previous[0].journeyId)) : previous)
          }).catch(e => setError(e.message))
        }
        const checks = frame.events.filter((e): e is Probe => e.kind === 'Probe' && e.source === 'monitor')
        if (checks.length) setProbes(previous => [...previous, ...checks].slice(-150))
        const batch = frame.events.filter((h): h is Hop => 'hopIndex' in h && h.sessionId === session && h.seq > sessionStartSeq)
        if (!batch.length) return
        setRows(previous => (previous.at(-1)?.seq ?? 0) >= batch[0].seq
          ? merge(previous,batch) : [...previous, ...batch].slice(-2000))
        const incoming = batch.find(h => h.kind==='ClientSent' &&
          (!requested.current || h.requestId===requested.current))
        if (incoming && !pin.current && !riding.current) {
          riding.current = true
          requested.current = ''
          setTrace(batch.filter(h => h.journeyId === incoming.journeyId))
          step(0)
          play(true)
        } else {
          setTrace(previous => {
            const more = batch.filter(h => h.journeyId === previous[0]?.journeyId)
            return more.length ? merge(previous, more) : previous
          })
        }
      }
    }
    connect()
    return () => { disposed = true; clearTimeout(reconnect); socket.close() }
  }, [])

  useHopTimer(current?.seq,playing,speed,next || (current && terminal(current)) ? hopMs : Infinity,()=>{
    if (next) step(index + 1)
    else if (current && terminal(current)) {
      riding.current = false
      play(false)
    }
  })

  function replay() {
    if (!current) return
    if (stream.current?.readyState !== WebSocket.OPEN) return setError('Reconnect to load the saved journey.')
    stream.current.send(JSON.stringify({ type:'replay', ticket:++generation.current,
      requestId:current.requestId, journeyId:current.journeyId }))
  }

  async function openTrace(requestId: string, selected?: Hop) {
    const ticket = ++generation.current
    try {
      const saved = await logs('limit=2000&requestId=' + encodeURIComponent(requestId)
        + (selected ? '&journeyId=' + selected.journeyId : ''))
      if (ticket !== generation.current) return
      const id = selected?.journeyId ?? saved.filter(h => h.hopIndex).at(-1)?.journeyId
      const history = saved.filter(e => e.hopIndex && e.journeyId === id)
      if (!history.length) return setError('No saved journey found for this ID.')
      if (history[0].hopIndex !== 1) return setError('The beginning of this journey has expired.')
      pin.current = true
      setPinned(true)
      setTrace(previous => previous[0]?.journeyId === id && previous.length > history.length
        ? merge(history,previous) : history)
      step(selected ? history.findIndex(e => e.seq === selected.seq) : 0)
      play(false)
    } catch { setError('Could not read the saved journey.') }
  }

  const send: Send = async (path, body) => {
    if (path === 'journey/send') {
      follow()
      requested.current = (body as {requestId?:string})?.requestId || crypto.randomUUID()
      body = {...body,requestId:requested.current}
    }
    if (path.startsWith('traffic/burst?count=5&') && current) {
      // Run the five new neighbors alongside the chosen trace. Rewinding
      // the hero changes only playback and never repeats its HTTP call.
      const prefix=crypto.randomUUID().slice(0,8)
      path+='&batchId='+prefix
      setBurst({prefix,hero:current.journeyId})
      riding.current=true
      step(0)
      play(true)
    }
    try {
      const response = await fetch('/api/' + path, { method: 'POST',
        ...(body && { headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) }) })
      if (!response.ok) {
        if (path==='journey/send') requested.current=''
        const info = await response.json().catch(() => null)
        setError(typeof info === 'string' ? info : 'Control failed. Check the request and try again.')
      }
    } catch {
      if (path==='journey/send') requested.current=''
      setError('Connection lost. Check the server and try again.')
    }
  }
  function jump(i: number) {
    riding.current = true
    play(false)
    step(i)
  }
  function toggle() {
    riding.current = true
    if (!playing && !next && current && ['ClientReceived','ClientDisconnected'].includes(current.kind)) step(0)
    play(!playing)
  }
  function latest() {
    const last = rows.filter(h => h.kind === 'ClientSent').at(-1)
    follow()
    riding.current = !!last
    setTrace(rows.filter(h => h.journeyId === last?.journeyId))
    step(0)
    play(!!last)
  }
  return {state, rows, probes, online, send, error, setError, openTrace, current,
    player: {current, trace, index, playing, speed, setSpeed, toggle, jump, pinned, latest, replay, neighbors, openTrace}}
}
export type Player = ReturnType<typeof useTelemetry>['player']
