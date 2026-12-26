import * as THREE from 'three'
import type { Hop } from './telemetry'
import { flightMs, responseLeg, terminal } from './neighbors'
import { fly, fork, laneX, waypoint } from './route'

type Craft = {
  hop: Hop, tag: HTMLButtonElement, orb: THREE.Mesh<THREE.CapsuleGeometry,THREE.ShaderMaterial>,
  from: THREE.Vector3, progress: number, switching: boolean, arriving: boolean
}

const glow = new THREE.Color('#b5edff')

// A packet in another branch is visible from the shared chamber if the
// sightline passes through its opening. Never project a tag through a wall.
function blocked(a:THREE.Vector3,b:THREE.Vector3) {
  const inside=a.z<b.z ? a : b
  if (inside.z>=-fork) return false
  const outside=inside===a ? b : a
  const center=Math.round(inside.x/13)*13
  if (outside.z<=-fork) return Math.abs(outside.x-center)>6
  const t=(-fork-inside.z)/(outside.z-inside.z)
  return Math.abs(THREE.MathUtils.lerp(inside.x,outside.x,t)-center)>6
}

// Labels use projected mesh positions so the HTML buttons and WebGL orbs
// have one hit target. A repeated public request ID can have many journeys.
export class Fleet {
  private craft=new Map<string,Craft>()
  private capsule=new THREE.CapsuleGeometry(.82,.68,8,24)
  private projected=new THREE.Vector3()
  private destination=new THREE.Vector3()
  constructor(private scene:THREE.Scene) {}

  private spawn(hop:Hop,tag:HTMLButtonElement):Craft {
    const orb=new THREE.Mesh(this.capsule,new THREE.ShaderMaterial({
      transparent:true,depthWrite:false,
      uniforms:{tint:{value:glow.clone()},fade:{value:1}},
      vertexShader:`
        varying vec3 n;
        void main(){
          n=normalMatrix*normal;
          gl_Position=projectionMatrix*modelViewMatrix*vec4(position,1.);
        }`,
      fragmentShader:`
        varying vec3 n;
        uniform vec3 tint;
        uniform float fade;
        void main(){
          float edge=pow(1.-abs(n.z),1.25);
          float shine=pow(max(0.,dot(normalize(n),normalize(vec3(-.3,.5,1.)))),12.);
          gl_FragColor=vec4(tint*(.35+edge*3.+shine)+vec3(shine*.96+edge*.5),fade);
          #include <colorspace_fragment>
        }`
    }))
    orb.rotation.z=Math.PI/2
    orb.name=hop.journeyId
    this.scene.add(orb)
    return {hop,orb,tag,progress:1,switching:false,arriving:false,from:new THREE.Vector3()}
  }

  sync(hops:Hop[],tags:Map<string,HTMLButtonElement>) {
    for (const [id,craft] of this.craft) {
      if (!tags.has(id)) {
        this.scene.remove(craft.orb)
        craft.orb.material.dispose()
        this.craft.delete(id)
      }
    }
    for (const hop of hops) {
      const tag=tags.get(hop.journeyId)!
      let craft=this.craft.get(hop.journeyId)
      if (!craft) {
        craft=this.spawn(hop,tag)
        this.craft.set(hop.journeyId,craft)
      } else if (craft.hop.seq!==hop.seq) {
        craft.from.copy(craft.orb.position)
        craft.arriving=craft.hop.kind==='ForwardingToWorker'
        craft.switching=craft.hop.kind==='RetryExcluded' && hop.kind==='ForwardingToWorker'
        craft.progress=Math.abs(craft.hop.hopIndex-hop.hopIndex)===1 ? 0 : 1
        craft.hop=hop
      }
    }
  }

  draw(camera:THREE.PerspectiveCamera, lanes:string[], colors:string[], dt:number, reduced:boolean) {
    const counts=new Map<number,number>()
    const totals=new Map<string,number>()
    for (const {hop} of this.craft.values()) totals.set(hop.node,(totals.get(hop.node)??0)+1)
    let moving=false, index=0
    const span=Math.min(2*Math.tan(THREE.MathUtils.degToRad(camera.fov/2)),1.28)
    for (const craft of this.craft.values()) {
      const {hop,orb,tag,from,switching}=craft
      const lane=lanes.indexOf(hop.node)
      const slot=counts.get(lane)??0
      counts.set(lane,slot+1)
      const tint=hop.status===504 ? '#ff9259' : hop.status>=400 ? '#ff544d' :
        responseLeg(hop) && hop.status>=200 && hop.status<300 ? '#56ffd2' : colors[lane]??'#85dcff'
      const t=craft.progress=reduced ? 1 : Math.min(1,craft.progress+dt/flightMs)
      moving ||= t<1
      // World-space formation, independent of which hop the viewer is on.
      // Leave room ahead of the hero on both legs, including after the U-turn.
      const dest=waypoint(this.destination.copy(from),hop,lane)
      const column=Math.floor(slot/2)
      const stagger=(column%2 ? -1 : 1)*Math.ceil(column/2)
      if (hop.kind==='WorkerResponded') {
        dest.set(laneX(lane)+(slot%2 ? 1 : -1)*(2.15+(stagger%3)*1.65),slot%2 ? -1 : 1,-fork-1.5)
      } else if (lane>=0 && hop.kind!=='RetryExcluded') {
        // Approach the mouth from the common centerline. In a crowded
        // lane, spread pairs symmetrically so parallax from an outside
        // lane doesn't put the third packet beyond its own portal.
        const lead=(fork+dest.z)*.84
        const pairs=Math.ceil((totals.get(hop.node)??1)/2)
        const spread=pairs===1 ? 0 : 2*column/(pairs-1)-1
        dest.x=laneX(lane)*.84+spread*lead*span*.14
        dest.y=(slot%2 ? -1 : 1)*lead*span*(.135+.043*spread)
        dest.z-=lead
      } else if (hop.kind!=='ClientDisconnected') {
        dest.z+=responseLeg(hop) ? 6 : -6
        dest.x=(index%2 ? 1 : -1)*(2.1+2.4*(Math.floor(index/4)%2))
        dest.y=(Math.floor(index/2)%2 ? -1 : 1)*.95
      }
      const turn=hop.kind==='WorkerResponded' && craft.arriving
      const ease=THREE.MathUtils.smootherstep(t,0,turn ? .54 : 1)
      fly(orb.position,from,dest,ease)
      if (turn) {
        // Cross the worker threshold, then turn back out through that same gate.
        const sweep=THREE.MathUtils.smootherstep(t,.54,1)
        orb.position.z-=9*ease*(1-sweep)
      }
      if (switching) orb.position.y+=Math.sin(Math.PI*ease)*1.7
      orb.rotation.z=Math.PI/2+(switching ? Math.sign(dest.x-from.x)*.58*Math.sin(2*Math.PI*ease) : 0)
      const view=this.projected.copy(orb.position).applyMatrix4(camera.matrixWorldInverse)
      const distance=-view.z
      const screen=view.applyMatrix4(camera.projectionMatrix)
      const fade=(terminal(hop) ? 1-THREE.MathUtils.smoothstep(t,.6,1) : 1)*
        THREE.MathUtils.smoothstep(distance,.5,3)
      orb.visible=fade>0 && !blocked(camera.position,orb.position) && Math.abs(screen.x)<.98 && Math.abs(screen.y)<.98
      orb.material.uniforms.fade.value=fade
      tag.hidden=!orb.visible
      tag.style.opacity=String(fade)
      const pulse=hop.status>=500 ? 1+.3*Math.sin(t*Math.PI*5) : 1
      orb.scale.setScalar(Math.max(0,distance)*span*.026*pulse)
      orb.material.uniforms.tint.value.set(tint)
      tag.style.left=(50+50*screen.x)+'%'
      tag.style.top=(50-50*screen.y)+'%'
      tag.style.setProperty('--tag-shift',String(THREE.MathUtils.smoothstep(screen.y,-.12,.12)))
      tag.style.setProperty('--signal',tint)
      index++
    }
    return moving
  }

  dispose() {
    this.sync([],new Map())
    this.capsule.dispose()
  }
}
