import { useEffect, useMemo, useRef, useState } from 'react'
import type { Hop } from './telemetry'

export const terminal = (h: Hop) => h.kind==='ClientReceived' || h.kind==='ClientDisconnected'
export const responseLeg = (h: Hop) =>
  h.kind==='WorkerResponded' || h.kind==='ProxyCompleted' || h.kind==='ClientReceived'
// Virtual milliseconds at 1×. Arrival of the next real hop is still required.
export const hopMs = 1125
export const flightMs = 1000

// Carry fractional progress through pause and speed changes. A late WebSocket
// event can provide a deadline after we have already spent time on this hop.
export function useHopTimer(seq:number|undefined, active:boolean, speed:number, deadline:number, advance:()=>void) {
  const elapsed=useRef(0)
  const callback=useRef(advance)
  useEffect(()=>{ callback.current=advance })
  useEffect(()=>{ elapsed.current=0 },[seq])
  useEffect(()=>{
    if (!active) return
    const started=performance.now()
    const timer=Number.isFinite(deadline)
      ? window.setTimeout(()=>callback.current(),Math.max(0,deadline-elapsed.current)/speed)
      : undefined
    return ()=>{
      clearTimeout(timer)
      elapsed.current+=(performance.now()-started)*speed
    }
  },[seq,active,speed,deadline])
}

function timeline(hops: Hop[]) {
  return hops.map((hop,i)=>({hop,end:(i+1)*hopMs}))
}

// Time-stretch each real trace just as the hero player does. Only the display
// clock is shared: different attempts, worker delays and outcomes stay distinct.
export function useNeighbors(rows: Hop[], trace: Hop[], index: number, playing: boolean, speed:number,
  burst?:{prefix:string,hero:string}) {
  const hero=trace[index]
  const start=trace[0]
  const tracks=useMemo(()=>{
    if (!start) return []
    const member=(h:Hop)=>burst && h.requestId.startsWith(burst.prefix+'-')
    const synchronized=burst && (burst.hero===start.journeyId || member(start))
    const epoch=synchronized ? rows.find(member)?.time : start.time
    if (!epoch) return []
    const groups=new Map<string,Hop[]>()
    for (const row of rows) {
      if (row.sessionId!==start.sessionId || row.journeyId===start.journeyId) continue
      if (row.kind==='ClientSent') groups.set(row.journeyId,[])
      groups.get(row.journeyId)?.push(row)
    }
    return [...groups.values()].map(hops=>{
      const paired=synchronized && (hops[0].journeyId===burst.hero || member(hops[0]))
      const skew=paired ? 0 : Date.parse(hops[0].time)-Date.parse(epoch)
      // Requests reaching the gateway together use the same visual beat.
      return {offset: Math.abs(skew)<150 ? 0 : skew, entries:timeline(hops)}
    })
  },[rows,start,burst])
  const anchor=index*hopMs
  const [clock,setClock]=useState({seq:hero?.seq,elapsed:0})
  const elapsed=clock.seq===hero?.seq ? clock.elapsed : 0
  const {neighbors,wait}=useMemo(()=>{
    const neighbors:Hop[]=[]
    let wait=Infinity
    for (const {offset,entries} of tracks) {
      const time=anchor+elapsed-offset
      if (time<0) {
        wait=Math.min(wait,-time)
        continue
      }
      const entry=entries.find(e=>time<e.end) ?? entries.at(-1)!
      if (terminal(entry.hop) && time>=entry.end) continue
      neighbors.push(entry.hop)
      if (entry.end>time) wait=Math.min(wait,entry.end-time)
    }
    return {neighbors,wait}
  },[tracks,anchor,elapsed])
  const seq=hero?.seq
  const advance=hero && (playing || terminal(hero))
  useHopTimer(seq,!!advance,speed,elapsed+wait,()=>setClock({seq,elapsed:elapsed+wait}))
  return neighbors
}
