import { MathUtils, Vector3 } from 'three'
import type { Hop } from './telemetry'

export const fork=66
export const laneX=(lane:number)=>lane<0 ? 0 : (lane-1)*13
const branchWeight=(depth:number)=>MathUtils.smoothstep(depth,42,fork)

// One physical junction. Sample the same curve in either direction so
// even an outside lane stays inside its tube up to the mouth of the fork.
export function fly(out:Vector3,from:Vector3,to:Vector3,t:number) {
  out.lerpVectors(from,to,t)
  const start=branchWeight(-from.z), end=branchWeight(-to.z)
  if (Math.abs(end-start)>.01) {
    const bend=(branchWeight(-out.z)-start)/(end-start)
    out.x=MathUtils.lerp(from.x,to.x,bend)
  }
}

export function waypoint(to:Vector3,hop:Hop,lane:number) {
  const x=laneX(lane)
  switch (hop.kind) {
    case 'ClientSent':
    case 'ClientReceived': return to.set(0,0,0)
    case 'ProxyReceived':
    case 'ProxyCompleted': return to.set(0,0,-24)
    case 'AlgorithmSelected': return to.set(0,0,-42)
    case 'ForwardingToWorker': return to.set(x*branchWeight(48),0,-48)
    case 'WorkerFailed': return to.set(x*branchWeight(51),0,-51)
    case 'RetryExcluded': return to.set(0,0,-43)
    case 'WorkerResponded': return to.set(x,0,-74)
  }
  // A disconnect does not imply delivery to the client.
  return to
}
