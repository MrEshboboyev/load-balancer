import { useLayoutEffect, useRef, useState } from 'react'
import * as THREE from 'three'
import type { Hop, Player, Worker } from './telemetry'
import { Fleet } from './Fleet'
import { flightMs, responseLeg } from './neighbors'
import { fly, fork, laneX, waypoint } from './route'

const palette=['#36dcff','#a88bff','#ffb950']
const profile = [
  [-4, 3.6], [4, 3.6], [6, 1.6], [6, -1.6],
  [4, -3.6], [-4, -3.6], [-6, -1.6], [-6, 1.6]
]

// A strip per wall. UVs measure distance along the wall and down the route.
// Extra longitudinal segments let the walls follow the bend on a retry.
function corridor(length=100, entrance=false) {
  const positions: number[] = [], uvs: number[] = [], indices: number[] = []
  profile.forEach(([x,y], i) => {
    const [ex,ey] = profile[(i+1)%profile.length]
    for (let depth = entrance ? -24 : 0; depth <= length; depth++) {
      const start = positions.length/3
      const flare=entrance ? THREE.MathUtils.smoothstep(depth,36,fork) : 0
      const w=1+flare*3.4, h=1+flare*1.4
      positions.push(x*w,y*h,-depth, ex*w,ey*h,-depth)
      uvs.push(i,depth, i+1,depth)
      if (depth < length) indices.push(start,start+1,start+2, start+1,start+3,start+2)
    }
  })
  const geometry = new THREE.BufferGeometry()
  geometry.setAttribute('position',new THREE.Float32BufferAttribute(positions,3))
  geometry.setAttribute('uv',new THREE.Float32BufferAttribute(uvs,2))
  geometry.setIndex(indices)
  return new THREE.Mesh(geometry,new THREE.ShaderMaterial({
    side:THREE.DoubleSide,
    uniforms:{ tint:{value:new THREE.Color()} },
    vertexShader:`
      varying vec2 wall;
      varying float depth;
      void main() {
        wall = uv;
        vec3 p = position;
        vec4 view = modelViewMatrix * vec4(p,1.);
        depth = -view.z;
        gl_Position = projectionMatrix * view;
      }`,
    fragmentShader:`
      varying vec2 wall;
      varying float depth;
      uniform vec3 tint;
      float grid(float v) {
        float d = abs(fract(v+.5)-.5);
        return 1.-smoothstep(0.,max(.001,fwidth(v)*1.2),d);
      }
      void main() {
        float face = floor(wall.x);
        float u = fract(wall.x), z = wall.y;
        float edge = min(u,1.-u);
        bool bevel = mod(face,2.) > .5;
        bool wide = mod(face,4.) < .5;
        float lanes = wide ? 12. : 5.;
        float beam = abs(edge - (wide ? .085 : .12));
        float section = mod(z,6.);
        float seams = max(grid(z/1.5),grid(u*lanes));
        float ribs = grid(z/6.);
        float joint = 1.-smoothstep(.04,.12,abs(section-.14));
        float panel = smoothstep(.13,.16,edge) * (1.-smoothstep(.17,.22,edge));
        vec3 blue = vec3(.055,.23,.96);
        vec3 accent = mix(blue,tint,.45);
        vec3 base = vec3(.006,.014,.048) + accent*(.018+.045*panel+.04*joint);
        base += accent*(seams*.23 + ribs*.28 + grid(wall.x)*.58);
        base += tint*.17*exp(-edge*29.);
        float lit = smoothstep(.4,.46,section)*(1.-smoothstep(4.9,5.,section));
        float rail = bevel ? abs(u-.5) : beam;
        float power = bevel ? lit : (wide ? .8 : .38);
        vec3 light = bevel ? tint : mix(blue,tint,wide ? .26 : .72);
        base += power*light*(.50*exp(-rail*26.) + 2.4*exp(-rail*150.));
        base += power*vec3(.7,.94,1.)*(1.-smoothstep(.001,.009,rail));
        float ticks = step(.56,fract(z*1.5)) * (1.-smoothstep(.018,.024,abs(edge-.28)));
        if (!wide) base += tint*(.57*ticks+.26*panel*lit);
        float mist = 1.-exp(-.00045*depth*depth);
        gl_FragColor = vec4(mix(base,vec3(.015,.04,.105)+tint*.14,mist),1.);
        #include <colorspace_fragment>
      }`
  }))
}

// The luminous rim and its halo share a bevelled portal in world space.
function portal() {
  const positions: number[] = [], uvs: number[] = [], indices: number[] = []
  profile.forEach(([x,y],i) => {
    const [ex,ey] = profile[(i+1)%profile.length]
    const start = positions.length/3
    for (const scale of [.7,1.23]) {
      positions.push(x*scale,y*scale,0, ex*scale,ey*scale,0)
      uvs.push(0,scale,1,scale)
    }
    indices.push(start,start+1,start+2,start+1,start+3,start+2)
  })
  const geometry = new THREE.BufferGeometry()
  geometry.setAttribute('position',new THREE.Float32BufferAttribute(positions,3))
  geometry.setAttribute('uv',new THREE.Float32BufferAttribute(uvs,2))
  geometry.setIndex(indices)
  return new THREE.Mesh(geometry,new THREE.ShaderMaterial({
    side:THREE.DoubleSide, transparent:true, depthWrite:false, blending:THREE.AdditiveBlending,
    uniforms:{tint:{value:new THREE.Color()}},
    vertexShader:`
      varying vec2 rim;
      void main(){
        rim=uv;
        gl_Position=projectionMatrix*modelViewMatrix*vec4(position,1.);
      }`,
    fragmentShader:`
      varying vec2 rim;
      uniform vec3 tint;
      void main(){
        float d=abs(rim.y-.94);
        float twin=abs(rim.y-.876);
        float corner=step(.36,abs(rim.x-.5));
        float core=1.-smoothstep(.008,.016,d);
        float glow=exp(-d*19.)+.36*exp(-twin*60.);
        float trim=(1.-smoothstep(.002,.009,twin))*(.35+corner);
        gl_FragColor=vec4(tint*(glow+trim+core)+vec3(core*.82),1.);
        #include <colorspace_fragment>
      }`
  }))
}

function particles() {
  const vertices: number[] = []
  // Fixed scenery so revisiting a hop does not shuffle the particles.
  for (let i=0;i<660;i++) {
    const a=i*2.39996, r=.36+.61*((i*73)%103)/103
    const x=5.6*r*Math.cos(a), y=3.45*r*Math.sin(a), z=-((i*41.37)%83)
    vertices.push(x,y,z)
  }
  const geometry=new THREE.BufferGeometry()
  geometry.setAttribute('position',new THREE.Float32BufferAttribute(vertices,3))
  return new THREE.Points(geometry,new THREE.PointsMaterial({
    size:1.6,sizeAttenuation:false,
    transparent:true, opacity:.72, blending:THREE.AdditiveBlending, depthWrite:false
  }))
}

// Separate worker conduits start where the shared chamber ends. The rails
// are curves in world space, extending from the proxy throat to each tube.
function branch(index:number) {
  const x=laneX(index)
  const wall=corridor(24), rim=portal()
  wall.material.uniforms.tint.value.set(palette[index])
  wall.position.set(x,0,-fork)
  rim.position.copy(wall.position)
  const rails=[-1,1].flatMap(side=>{
    const path=new THREE.CatmullRomCurve3([
      new THREE.Vector3(x*.18+side*.76,-3.42,-36),
      new THREE.Vector3(x*.29+side*1.3,-4.7,-47),
      new THREE.Vector3(x*.80+side*2.4,-5.1,-58),
      new THREE.Vector3(x+side*3.3,-3.5,-fork)
    ])
    return [.06,.16,.3].map((radius,i)=>new THREE.Mesh(new THREE.TubeGeometry(path,48,radius,6,false),
      new THREE.MeshBasicMaterial({color:palette[index],transparent:true,depthWrite:false,
        blending:THREE.AdditiveBlending,opacity:[1,.21,.065][i]})))
  })
  return {wall,rim,rails,x}
}

function createScene(canvas:HTMLCanvasElement) {
  const renderer=new THREE.WebGLRenderer({canvas,antialias:true})
  const scene=new THREE.Scene()
  scene.background=new THREE.Color('#07162f')
  scene.fog=new THREE.FogExp2(0x102450,.038)
  const camera=new THREE.PerspectiveCamera(57,1,.08,145)
  const walls=corridor(fork,true), gate=portal(), sparks=particles()
  const proxy=portal(), client=portal()
  proxy.position.z=-24
  client.position.z=9
  // A recessed bulkhead fills the gaps between the actual worker openings.
  const backing=new THREE.GridHelper(60,48,0x29528c,0x143564)
  backing.rotation.x=Math.PI/2
  backing.position.z=-fork-.2
  backing.material.transparent=true
  backing.material.opacity=.42
  const branches=palette.map((_,i)=>branch(i))
  const fleet=new Fleet(scene)
  for (const b of branches) scene.add(b.wall,b.rim,...b.rails)
  scene.add(walls,proxy,client,backing,gate,sparks)
  const reduced=window.matchMedia('(prefers-reduced-motion: reduce)')
  const from=new THREE.Vector3(), to=new THREE.Vector3(), projected=new THREE.Vector3()
  const initialRotation=new THREE.Euler()
  let yaw=0, arriving=false, rewinding=false
  let raf=0, previousTime=0, last:Hop|undefined, progress=1, running=false, manual=false
  let bank=0, speed=.5, lane=-1, ids:string[]=[]
  let signs:HTMLDivElement[]=[]
  let sign:HTMLDivElement
  let tint='#55deff'
  let peers:Hop[]=[]

  function position(el:HTMLDivElement,point:THREE.Vector3,visible:boolean) {
    projected.copy(point).project(camera)
    el.hidden=!visible || projected.z<0 || projected.z>1 || Math.abs(projected.x)>.89
    if (el.hidden) return
    el.style.left=(50+50*projected.x)+'%'
    el.style.top=(50-50*projected.y)+'%'
  }

  function render(dt:number) {
    // Arrive inside the worker before looking back. Stepping to the
    // preceding request hop reverses the sweep before leaving the tube.
    const t=THREE.MathUtils.smootherstep(progress,rewinding ? .46 : 0,arriving ? .54 : 1)
    const turn=THREE.MathUtils.smootherstep(progress,arriving ? .48 : 0,rewinding ? .52 : 1)
    const wave=Math.sin(Math.PI*t)
    fly(camera.position,from,to,t)
    const steer=(to.x-from.x)*-.023*wave
    const heading=THREE.MathUtils.lerp(initialRotation.y,yaw,turn)
    camera.rotation.set(0,heading+steer*Math.cos(heading),
      initialRotation.z*(1-progress)+bank*wave+.1*Math.sin(Math.PI*turn)*Math.sin(heading),'YXZ')
    camera.updateMatrixWorld()
    const depth=-camera.position.z
    const returning=responseLeg(last!)
    const split=!returning && depth>=37 && depth<58
    const target=last!.kind==='ClientReceived' ? client :
      last!.kind==='ProxyCompleted' || last!.kind==='ProxyReceived' ? proxy : gate
    gate.visible=depth>58 || (!returning && depth<37)
    gate.position.set(depth>58 ? laneX(lane) : 0,0,depth>58 ? -81 : depth<16 ? -12 : -36)
    position(sign,target.position,!split && target.visible && target.position.distanceTo(camera.position)>5)
    for (const [i,b] of branches.entries()) {
      const active=lane===i
      b.rim.material.uniforms.tint.value.set(active && (returning || last!.status>=400) ? tint : palette[i])
      b.wall.material.uniforms.tint.value.set(active && !split ? tint : palette[i])
      position(signs[i],b.rim.position,split)
    }
    sparks.position.copy(camera.position)
    sparks.rotation.y=heading
    sparks.translateZ(wave*4)
    const moving=fleet.draw(camera,ids,palette,dt,reduced.matches)
    renderer.render(scene,camera)
    return moving
  }

  function frame(now:number) {
    const dt=Math.max(0,now-previousTime)*speed
    previousTime=now
    progress=Math.min(1,progress+dt/flightMs)
    const moving=render(dt)
    if (progress<1 || moving) raf=requestAnimationFrame(frame)
    else { raf=0; manual=false }
  }
  function animate() {
    if (raf) cancelAnimationFrame(raf)
    raf=0
    const moving=render(0)
    if ((progress<1 || moving) && (running || manual)) {
      previousTime=performance.now()
      raf=requestAnimationFrame(frame)
    }
  }

  function select(player:Player,workers:Worker[],color:string,labels:HTMLDivElement[],title:HTMLDivElement,
    tags:Map<string,HTMLButtonElement>) {
    const {current:hop,trace,index,playing,neighbors}=player
    if (!hop) return
    const changed=last?.journeyId!==hop.journeyId || last?.seq!==hop.seq
    if (!changed && running===playing && speed===player.speed && peers===neighbors) return
    const stepping=changed && !playing
    running=playing
    speed=player.speed
    peers=neighbors
    ids=workers.map(w=>w.id)
    signs=labels
    sign=title
    fleet.sync(neighbors,tags)
    if (changed) {
      const adjacent=last?.journeyId===hop.journeyId && Math.abs(hop.hopIndex-last.hopIndex)===1
      tint=color
      gate.material.uniforms.tint.value.set(tint)
      walls.material.uniforms.tint.value.set(tint)
      proxy.material.uniforms.tint.value.set(tint)
      client.material.uniforms.tint.value.set(tint)
      sparks.material.color.set(tint)
      const worker=trace.slice(0,index+1).filter(e=>e.kind==='ForwardingToWorker').at(-1)
      lane=ids.indexOf(worker?.node ?? '')
      from.copy(camera.position)
      initialRotation.copy(camera.rotation)
      waypoint(to.copy(from),hop,lane)
      arriving=hop.kind==='WorkerResponded' && last?.kind==='ForwardingToWorker'
      rewinding=last?.kind==='WorkerResponded' && hop.kind==='ForwardingToWorker'
      if (hop.kind!=='ClientDisconnected') yaw=responseLeg(hop) ? Math.PI : 0
      bank=hop.status>=500 ? .23 : trace[index-1]?.kind==='RetryExcluded' ? -.32 :
        THREE.MathUtils.clamp((from.x-to.x)*.026,-.19,.19)
      manual=stepping
      progress=adjacent && !reduced.matches ? 0 : 1
      last=hop
    }
    if (running) manual=false
    animate()
  }
  function resize() {
    const width=canvas.clientWidth, height=canvas.clientHeight
    if (!width || !height) return
    renderer.setPixelRatio(Math.min(window.devicePixelRatio,2))
    renderer.setSize(width,height,false)
    camera.aspect=width/height
    camera.fov=Math.max(57,THREE.MathUtils.radToDeg(2*Math.atan(1.52/camera.aspect)))
    camera.updateProjectionMatrix()
    if (last) render(0)
  }
  const observer=new ResizeObserver(resize)
  observer.observe(canvas)
  document.addEventListener('fullscreenchange',resize)
  window.addEventListener('resize',resize)
  resize()
  return {select,dispose() {
    observer.disconnect()
    document.removeEventListener('fullscreenchange',resize)
    window.removeEventListener('resize',resize)
    cancelAnimationFrame(raf)
    fleet.dispose()
    for (const object of [walls,proxy,client,backing,gate,sparks,...branches.flatMap(b=>[b.wall,b.rim,...b.rails])]) {
      object.geometry.dispose()
      object.material.dispose()
    }
    renderer.dispose()
  }}
}

export default function Tunnel({player,workers}:{player:Player,workers:Worker[]}) {
  const hop=player.current!
  const canvas=useRef<HTMLCanvasElement>(null)
  const scene=useRef<ReturnType<typeof createScene> | null>(null)
  const signs=useRef<HTMLDivElement[]>([])
  const title=useRef<HTMLDivElement>(null)
  const tags=useRef(new Map<string,HTMLButtonElement>())
  const [unavailable,setUnavailable]=useState(false)
  useLayoutEffect(()=>{
    const surface=canvas.current!
    function lost() { setUnavailable(true) }
    try { scene.current=createScene(surface) }
    catch(error) { console.error(error); lost() }
    surface.addEventListener('webglcontextlost',lost)
    return ()=>{
      surface.removeEventListener('webglcontextlost',lost)
      scene.current?.dispose()
      scene.current=null
    }
  },[])
  useLayoutEffect(()=>{
    const tint=getComputedStyle(canvas.current!).getPropertyValue('--cockpit').trim()
    scene.current?.select(player,workers,tint,signs.current,title.current!,tags.current)
  },[player,workers])
  return <>
    <canvas ref={canvas} className="flight" aria-label={'3D portal to '+hop.node} data-seq={hop.seq}/>
    <div ref={title} className="flightTitle" hidden><small>GATE / {hop.hopIndex}</small><b>{hop.node}</b>{hop.kind}</div>
    {workers.map((worker,i)=><div key={worker.id} hidden ref={el=>{if(el) signs.current[i]=el}}
      className="laneSign" data-selected={worker.id===hop.node} style={{color:palette[i]}}>
      {worker.id}{worker.id===hop.node && <small>{hop.kind==='RetryExcluded'?'EXCLUDED':'POV'}</small>}
    </div>)}
    {player.neighbors.map(h=><button key={h.journeyId} className="flightTag"
      ref={el=>{if(el) tags.current.set(h.journeyId,el);else tags.current.delete(h.journeyId)}}
      data-node={h.node} data-seq={h.seq} data-request-id={h.requestId} data-journey-id={h.journeyId}
      aria-label={'Ride '+h.requestId+' at '+h.node} title={h.requestId+' · '+h.kind+' · '+h.node}
      onClick={()=>player.openTrace(h.requestId,h)}>
      <span><b>{h.requestId}</b><em>{h.status || 'In flight'}</em></span>
    </button>)}
    {unavailable && <p className="flightError">WebGL unavailable. Select Topology Map to view this journey.</p>}
  </>
}
