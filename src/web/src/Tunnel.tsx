import { useLayoutEffect, useRef, useState } from 'react'
import * as THREE from 'three'
import type { Hop } from './telemetry'

const spacing = 24
const gateDistance = 12
const profile = [
  [-4, 3.6], [4, 3.6], [6, 1.6], [6, -1.6],
  [4, -3.6], [-4, -3.6], [-6, -1.6], [-6, 1.6]
]

// A strip per wall. UVs measure distance along the wall and down the route.
// Extra longitudinal segments let the walls follow the bend on a retry.
function corridor() {
  const positions: number[] = [], uvs: number[] = [], indices: number[] = []
  profile.forEach(([x,y], i) => {
    const [ex,ey] = profile[(i+1)%profile.length]
    for (let depth = -4; depth <= 100; depth++) {
      const start = positions.length/3
      positions.push(x,y,-depth, ex,ey,-depth)
      uvs.push(i,depth, i+1,depth)
      if (depth < 100) indices.push(start,start+1,start+2, start+1,start+3,start+2)
    }
  })
  const geometry = new THREE.BufferGeometry()
  geometry.setAttribute('position',new THREE.Float32BufferAttribute(positions,3))
  geometry.setAttribute('uv',new THREE.Float32BufferAttribute(uvs,2))
  geometry.setIndex(indices)
  return new THREE.Mesh(geometry,new THREE.ShaderMaterial({
    side:THREE.DoubleSide,
    uniforms:{ tint:{value:new THREE.Color()}, turn:{value:0} },
    vertexShader:`
      varying vec2 wall;
      varying float depth;
      uniform float turn;
      void main() {
        wall = uv;
        vec3 p = position;
        p.x += turn * smoothstep(7.,24.,-p.z);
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
        float mist = 1.-exp(-.0011*depth*depth);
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

function speedLines() {
  const vertices: number[] = []
  // Fixed scenery so revisiting a hop does not shuffle the particles.
  for (let i=0;i<660;i++) {
    const a=i*2.39996, r=.36+.61*((i*73)%103)/103
    const x=5.6*r*Math.cos(a), y=3.45*r*Math.sin(a), z=-((i*41.37)%83)
    vertices.push(x,y,z, x,y,z-.04-.34*(i%11)/11)
  }
  const geometry=new THREE.BufferGeometry()
  geometry.setAttribute('position',new THREE.Float32BufferAttribute(vertices,3))
  return new THREE.LineSegments(geometry,new THREE.LineBasicMaterial({
    transparent:true, opacity:.72, blending:THREE.AdditiveBlending, depthWrite:false
  }))
}

function createScene(canvas:HTMLCanvasElement) {
  const renderer=new THREE.WebGLRenderer({canvas,antialias:true,alpha:false})
  const scene=new THREE.Scene()
  const horizon=new THREE.Color()
  scene.background=horizon
  scene.fog=new THREE.FogExp2(0x102450,.038)
  const camera=new THREE.PerspectiveCamera(57,1,.08,105)
  const walls=corridor(), gate=portal(), departing=portal(), sparks=speedLines()
  const placard=document.createElement('canvas')
  placard.width=768
  placard.height=256
  const ink=placard.getContext('2d')!
  const texture=new THREE.CanvasTexture(placard)
  texture.colorSpace=THREE.SRGBColorSpace
  texture.minFilter=THREE.LinearFilter
  texture.generateMipmaps=false
  const sign=new THREE.Mesh(new THREE.PlaneGeometry(7.8,2.6),
    new THREE.MeshBasicMaterial({map:texture,transparent:true,fog:false,depthWrite:false}))
  sign.renderOrder=2
  scene.add(walls,gate,departing,sign,sparks)
  const reduced=window.matchMedia('(prefers-reduced-motion: reduce)')
  let raf=0, last:Hop|undefined, progress=1, running=false, manual=false
  let started=0, duration=600, origin=0, direction=0, turn=0, bank=0

  function render() {
    const t=progress*progress*(3-2*progress)
    const travel=direction<0 ? 1-t : direction*t
    const distance=travel*spacing
    const shift=(z:number)=>turn*THREE.MathUtils.smoothstep(z,7,24)
    const wave=Math.sin(Math.PI*t)
    const offset=shift(distance)
    camera.position.set(offset,.12*wave,-origin-distance)
    camera.lookAt(shift(distance+6),0,camera.position.z-8)
    camera.rotateZ(bank*wave)
    walls.position.set(0,0,-origin)
    walls.material.uniforms.turn.value=turn
    const target=gateDistance+(direction>0 ? spacing : 0)
    gate.position.set(shift(target),0,-origin-target)
    sign.position.copy(gate.position)
    departing.visible=direction!==0 && progress<1
    const previous=gateDistance+(direction<0 ? spacing : 0)
    departing.position.set(shift(previous),0,-origin-previous)
    sparks.position.set(offset,0,-origin+distance*.45)
    renderer.render(scene,camera)
  }
  function frame(now:number) {
    progress=Math.min(1,Math.max(0,(now-started)/duration))
    render()
    if (progress<1) raf=requestAnimationFrame(frame)
  }
  function play(playing:boolean) {
    cancelAnimationFrame(raf)
    running=playing
    if (progress<1 && (running||manual)) {
      started=performance.now()-progress*duration
      raf=requestAnimationFrame(frame)
    }
  }
  function select(hop:Hop, prior:Hop|undefined, tint:string, playing:boolean) {
    if (last?.seq===hop.seq && last.journeyId===hop.journeyId) {
      if (playing!==running) play(playing)
      return
    }
    const delta=last?.journeyId===hop.journeyId ? hop.hopIndex-last.hopIndex : 0
    // Never fly through missing hops or between two different requests.
    direction=Math.abs(delta)===1 && !reduced.matches ? delta : 0
    origin=(hop.hopIndex-1-Math.max(direction,0))*spacing
    const reroute=hop.kind==='ForwardingToWorker' && prior?.kind==='RetryExcluded'
    turn=reroute && direction===1 ? 8 : 0
    bank=reroute ? -.36 : hop.status>=500 ? .25 : 0
    manual=!playing
    duration=manual ? 450 : 640
    progress=direction ? 0 : 1
    departing.material.uniforms.tint.value.copy(gate.material.uniforms.tint.value)
    gate.material.uniforms.tint.value.set(tint)
    walls.material.uniforms.tint.value.set(tint)
    horizon.set(tint).multiplyScalar(.14).add(new THREE.Color(.015,.04,.105))
    sparks.material.color.set(tint)
    ink.clearRect(0,0,768,256)
    ink.fillStyle='#030e22ed'
    ink.fillRect(44,10,680,236)
    ink.textAlign='center'
    ink.fillStyle=tint
    ink.font='bold 34px monospace'
    ink.fillText('G A T E   /   '+String(hop.hopIndex).padStart(2,'0'),384,60)
    ink.fillStyle='white'
    ink.font='bold 105px monospace'
    ink.fillText(hop.node,384,164,640)
    ink.fillStyle=tint
    ink.font='bold 40px monospace'
    ink.fillText(hop.kind,384,220,630)
    texture.needsUpdate=true
    last=hop
    render()
    play(playing)
  }
  function resize() {
    const width=canvas.clientWidth, height=canvas.clientHeight
    if (!width || !height) return
    renderer.setPixelRatio(Math.min(window.devicePixelRatio,2))
    renderer.setSize(width,height,false)
    camera.aspect=width/height
    camera.updateProjectionMatrix()
    sign.scale.setScalar(THREE.MathUtils.clamp(340/height,1,1.35))
    if (last) render()
  }
  const observer=new ResizeObserver(resize)
  observer.observe(canvas)
  resize()
  return {select,dispose() {
    observer.disconnect()
    cancelAnimationFrame(raf)
    for (const object of [walls,gate,departing,sparks,sign]) {
      object.geometry.dispose()
      object.material.dispose()
    }
    texture.dispose()
    renderer.dispose()
  }}
}

export default function Tunnel({hop,prior,playing}: {hop:Hop,prior?:Hop,playing:boolean}) {
  const canvas=useRef<HTMLCanvasElement>(null)
  const scene=useRef<ReturnType<typeof createScene> | null>(null)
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
    scene.current?.select(hop,prior,tint,playing)
  },[hop,prior,playing])
  return <>
    <canvas ref={canvas} className="flight" aria-label={'3D portal to '+hop.node} data-seq={hop.seq}/>
    {unavailable && <p className="flightError">WebGL unavailable. Select Topology Map to view this journey.</p>}
  </>
}
