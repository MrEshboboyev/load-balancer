import { test, expect, type Page } from '@playwright/test'
import type { Hop } from '../src/telemetry'

const direct = ['ClientSent','ProxyReceived','AlgorithmSelected','ForwardingToWorker',
  'WorkerResponded','ProxyCompleted','ClientReceived']
const detour = [...direct.slice(0,4),'WorkerFailed','RetryExcluded','ForwardingToWorker',...direct.slice(4)]

test('zero session, one real dispatch, stopped port detour, and exact file replay', async ({page, request}) => {
  test.setTimeout(50000)
  await request.post('/api/session/reset')
  await page.goto('/')
  await expect.poll(async () => (await (await request.get('/api/state')).json()).nodes.filter((n:any)=>n.healthy).length).toBe(3)
  const packet = page.locator('.cockpit')
  const inspector = page.locator('.inspector pre')
  const rows = page.locator('tbody tr')
  const id = 'browser-' + Date.now()
  const session = async () => (await (await request.get('/api/state')).json()).session
  const saved = async (name: string) => (await request.get('/api/logs?requestId=' + name)).json()
  await expect(page.locator('.counts')).toContainText('0 active')
  await expect(rows).toHaveCount(0)
  await expect(packet).toHaveCount(0)
  expect((await session()).totalJourneys).toBe(0)
  const input = page.getByPlaceholder('Auto-generated')
  await input.fill('invalid id')
  expect(await input.evaluate((el: HTMLInputElement) => el.checkValidity())).toBe(false)
  await input.fill(id)
  await page.getByRole('button',{name:'Send 1 Request'}).click()
  await expect(packet).toHaveCount(1)
  await expect(packet).toHaveAttribute('data-request-id',id)
  await expect(rows).toHaveCount(direct.length)
  const first = await saved(id)
  expect(first.map(h => h.kind)).toEqual(direct)
  expect(first.every(h => h.requestId === id)).toBe(true)
  expect((await session()).totalJourneys).toBe(1)
  await page.getByRole('button',{name:'Pause',exact:true}).click()
  await page.getByLabel('Playback Speed').selectOption('2')
  const paused = await inspector.textContent()
  await page.waitForTimeout(850)
  expect(await inspector.textContent()).toBe(paused)
  await page.getByLabel('Hop 1 ClientSent').click()
  await page.getByLabel('Next',{exact:true}).click()
  await expect(inspector).toHaveText(first[1].rawLine)
  await page.getByLabel('Prev',{exact:true}).click()
  await expect(inspector).toHaveText(first[0].rawLine)
  await page.getByRole('button',{name:'Play Journey'}).click()
  await expect(packet).toHaveAttribute('data-kind','ProxyReceived')
  await page.getByRole('button',{name:'Reset session'}).click()
  await expect(rows).toHaveCount(0)
  await expect(packet).toHaveCount(0)
  const stopped = id + '-retry'
  try {
    await request.post('/api/nodes/worker-1/kill')
    await expect.poll(async () => (await (await request.get('/api/state')).json()).nodes.filter((n:any)=>n.healthy).length).toBe(2)
    await input.fill(stopped)
    await page.getByLabel('First attempt').selectOption('worker-1')
    await page.getByRole('button',{name:'Send 1 Request'}).click()
    await expect(rows).toHaveCount(detour.length)
    const trace = await saved(stopped)
    expect(trace.map(h => h.kind)).toEqual(detour)
    expect(trace[4]).toMatchObject({node:'worker-1',status:502})
    expect(trace[7].node).not.toBe('worker-1')
    expect(trace[7].status).toBe(200)
    await expect(packet).toHaveAttribute('data-kind','WorkerFailed')
    await expect(packet).toHaveClass(/warning/)
    await expect(packet).toHaveAttribute('data-kind','RetryExcluded')
    await expect(inspector).toHaveText(trace[5].rawLine)
    await expect(packet).toHaveAttribute('data-kind','ForwardingToWorker')
    await expect(inspector).toHaveText(trace[6].rawLine)
    await expect(packet).toHaveAttribute('data-kind','ClientReceived')
    await page.getByRole('button',{name:'Replay Same Request'}).click()
    for (const hop of trace) {
      await expect(packet).toHaveCount(1)
      await expect(packet).toHaveAttribute('data-seq',String(hop.seq))
      await expect(inspector).toHaveText(hop.rawLine)
    }
    expect((await session()).totalJourneys).toBe(1)
    expect(await saved(stopped)).toEqual(trace)
  } finally {
    await request.post('/api/nodes/worker-1/revive')
  }
})

test('external HTTP is tracked and a selected request stays pinned', async ({page,request}) => {
  await request.post('/api/session/reset')
  await page.goto('/')
  await expect.poll(async () => (await (await request.get('/api/state')).json()).nodes.filter((n:any)=>n.healthy).length).toBe(3)
  const id = 'external-' + Date.now()
  const send = (name: string) => request.get('/work?inject=1&delayMs=15', {headers:{'X-Request-Id':name}})
  await send(id)
  await expect(page.locator('tr[data-request-id="'+id+'"]').first()).toBeVisible()
  await expect(page.locator('.cockpit')).toHaveAttribute('data-request-id',id)
  await page.locator('tbody tr').filter({hasText:'WorkerFailed'}).click()
  await expect(page.locator('.inspector pre')).toContainText('"status":503')
  await send(id+'-2')
  await expect(page.locator('tbody tr')).toHaveCount(detour.length*2)
  await expect(page.locator('.cockpit')).toHaveAttribute('data-request-id',id)
  await page.getByRole('button',{name:'Follow latest'}).click()
  await expect(page.locator('.cockpit')).toHaveAttribute('data-request-id',id+'-2')
})

test('WebGL portals follow saved hops and all four panels fit the viewport', async ({page,request}) => {
  const errors:string[]=[]
  page.on('pageerror',e=>errors.push(e.message))
  page.on('console',e=>{ if(e.type()==='error') errors.push(e.text()) })
  await request.post('/api/session/reset')
  await page.goto('/')
  const id='webgl-'+Date.now()
  await page.getByPlaceholder('Auto-generated').fill(id)
  await page.getByLabel('Fail once').check()
  await page.getByRole('button',{name:'Send 1 Request'}).click()
  await expect(page.locator('tbody tr')).toHaveCount(detour.length)
  const saved=await (await request.get('/api/logs?requestId='+id)).json()
  const canvas=page.locator('.visor canvas.flight')
  await expect(canvas).toBeVisible()
  expect(await canvas.evaluate((el:HTMLCanvasElement)=>el.getContext('webgl2')?.isContextLost())).toBe(false)
  await page.getByLabel('Hop 5 WorkerFailed').click()
  await expect(page.locator('.cockpit')).toHaveClass(/warning/)
  for (const hop of saved.slice(4,7)) {
    if (hop.hopIndex!==5) await page.keyboard.press('ArrowRight')
    await expect(canvas).toHaveAttribute('aria-label','3D portal to '+hop.node)
    await expect(canvas).toHaveAttribute('data-seq',String(hop.seq))
    await expect(page.locator('.inspector pre')).toHaveText(hop.rawLine)
  }
  expect(saved[4].node).not.toBe(saved[6].node)
  for (const [width,height] of [[1500,1000],[1280,720],[1024,768],[768,1024],[390,844]]) {
    await page.setViewportSize({width,height})
    const panels=page.locator('.topology,.controls,.logPanel,.inspector')
    await expect(panels).toHaveCount(4)
    for (const panel of await panels.all()) await expect(panel).toBeInViewport({ratio:.999})
    await expect(canvas).toBeInViewport({ratio:.999})
  }
  expect(errors).toEqual([])
})

test('avatar keyboard, HUD, probe filter and persisted replay make no HTTP requests', async ({page,request}) => {
  test.setTimeout(45000)
  await request.post('/api/session/reset')
  await page.goto('/')
  await expect.poll(async () => (await (await request.get('/api/state')).json()).nodes.filter((n:any)=>n.healthy).length).toBe(3)
  const id='keyboard-'+Date.now()
  await page.getByPlaceholder('Auto-generated').fill(id)
  await page.getByRole('button',{name:'Send 1 Request'}).click()
  const cockpit=page.locator('.cockpit')
  await expect(cockpit).toBeVisible()
  await expect(cockpit).toHaveAttribute('data-gate','client')
  await expect(page.getByRole('button',{name:'Cockpit POV'})).toHaveAttribute('aria-pressed','true')
  const packet=page.locator('.cockpit')
  const inspector=page.locator('.inspector pre')
  await expect(page.getByRole('heading',{name:'Request settings'})).toBeVisible()
  await expect(page.getByRole('heading',{name:/Live logs/})).toBeVisible()
  await expect(page.getByRole('heading',{name:'Journey Inspector'})).toBeVisible()
  const panelRects=await page.locator('.topology,.controls,.logPanel,.inspector').evaluateAll((els:any[])=>els.map(el=>{
    const r=el.getBoundingClientRect();return {x:r.x,y:r.y,right:r.right,bottom:r.bottom}
  }))
  for(let a=0;a<panelRects.length;a++) for(let b=a+1;b<panelRects.length;b++) {
    const one=panelRects[a],two=panelRects[b]
    expect(one.right<=two.x||two.right<=one.x||one.bottom<=two.y||two.bottom<=one.y,
      `cockpit dock panels ${a} and ${b} should not overlap`).toBe(true)
  }
  await expect(packet).toHaveAttribute('data-kind','ClientSent')
  await expect(page.locator('.cockpit [data-field=node]')).toHaveText('GATE client')
  await page.keyboard.press('ArrowRight')
  await expect(packet).toHaveAttribute('data-kind','ProxyReceived')
  await expect(page.locator('.cockpit [data-field=node]')).toHaveText('GATE proxy')
  await expect(cockpit).toHaveAttribute('data-gate','proxy')
  await expect(cockpit).toHaveAttribute('data-kind','ProxyReceived')
  await page.keyboard.press('d')
  await expect(packet).toHaveAttribute('data-kind','AlgorithmSelected')
  await page.keyboard.press('a')
  await expect(packet).toHaveAttribute('data-kind','ProxyReceived')
  await page.keyboard.press('ArrowLeft')
  await expect(packet).toHaveAttribute('data-kind','ClientSent')
  await page.keyboard.press('Space')
  await expect(packet).toHaveAttribute('data-kind','ProxyReceived')
  await page.keyboard.press('Space')
  const before=(await request.get('/api/state')).json()
  await page.keyboard.press('r')
  await expect(packet).toHaveAttribute('data-kind','ClientSent')
  await expect(inspector).toContainText(id)
  await expect(packet).toHaveAttribute('data-kind','ProxyReceived')
  await expect(packet).toHaveAttribute('data-kind','AlgorithmSelected')
  await expect(packet).toHaveAttribute('data-kind','ForwardingToWorker')
  await expect(packet).toHaveAttribute('data-kind','WorkerResponded')
  await expect(packet).toHaveAttribute('data-kind','ProxyCompleted')
  await expect(packet).toHaveAttribute('data-kind','ClientReceived')
  await expect(page.locator('.position')).toHaveText('Hop 7 / 7')
  await page.keyboard.press('ArrowRight')
  await expect(packet).toHaveAttribute('data-kind','ClientReceived')
  await page.keyboard.press('ArrowLeft')
  await expect(page.locator('.position')).toHaveText('Hop 6 / 7')
  await page.keyboard.press('r')
  await expect(packet).toHaveAttribute('data-kind','ClientSent')
  await expect(page.locator('.position')).toHaveText('Hop 1 / 7')
  await page.keyboard.press('Space')
  await expect(packet).toHaveAttribute('data-kind','ClientSent')
  await page.keyboard.press('Space')
  await expect(packet).toHaveAttribute('data-kind','ProxyReceived')
  expect((await (await request.get('/api/state')).json()).session.totalJourneys)
    .toBe((await before).session.totalJourneys)
  await page.getByLabel('Log filter').selectOption('Probes')
  await expect(page.locator('tbody tr').first()).toContainText('Probe')
  await expect(page.locator('tbody tr').first()).toContainText('200')
  expect(await page.locator('tbody tr').count()).toBeGreaterThanOrEqual(3)
  await page.getByRole('button',{name:'Topology Map'}).click()
  await expect(page.locator('.board')).toBeVisible()
  await page.getByRole('button',{name:'Cockpit POV'}).click()
  await expect(cockpit).toBeVisible()
})

test('burst keeps the hero, projects real peers into logged lanes and switches POV without redispatch', async ({page,request})=>{
  await request.post('/api/session/reset')
  await page.goto('/')
  await expect.poll(async()=> (await (await request.get('/api/state')).json()).nodes.every(n=>n.healthy)).toBe(true)
  const cockpit=page.locator('.cockpit')
  const tags=page.locator('.flightTag')
  const hero='pilot-'+Date.now()
  await page.getByPlaceholder('Auto-generated').fill(hero)
  await page.getByLabel('First attempt').selectOption('worker-2')
  await page.getByRole('button',{name:'Send 1 Request'}).click()
  await page.getByLabel('Hop 7 ClientReceived').click()
  await page.getByRole('button',{name:'Send Burst (5)'}).click()
  await expect(page.locator('tbody tr')).toHaveCount(42)
  await page.getByLabel('Hop 4 ForwardingToWorker').click()
  await expect(cockpit).toHaveAttribute('data-request-id',hero)
  await expect(tags).toHaveCount(5)
  const saved=async (id:string)=>(await request.get('/api/logs?requestId='+id)).json()
  const ids=await tags.evaluateAll(els=>els.map(el=>el.getAttribute('data-request-id')!))
  expect(new Set(ids).size).toBe(5)
  const traces=await Promise.all(ids.map(saved))
  const forwards=traces.map(trace=>trace[3])
  expect(new Set(forwards.map(h=>h.node))).toEqual(new Set(['worker-1','worker-2','worker-3']))
  expect(Math.max(...traces.map(t=>t[0].seq))).toBeLessThan(Math.min(...traces.map(t=>t[4].seq)))
  for (const h of forwards) {
    const orb=page.locator('.flightTag[data-seq="'+h.seq+'"]')
    await expect(orb).toBeInViewport()
    await expect(orb).toHaveAttribute('data-request-id',h.requestId)
    await expect(orb).toHaveAttribute('data-node',h.node)
    const gate=page.locator('.laneSign').filter({hasText:h.node})
    // Compare the projected mesh centre with the actual worker portal, independently of the tag text.
    await expect.poll(async()=>{
      const a=await orb.boundingBox(), b=await gate.boundingBox()
      return a && b ? Math.abs(a.x+a.width/2-b.x-b.width/2) : Infinity
    }).toBeLessThan(55)
  }
  const target=forwards.find(h=>h.node==='worker-3')
  await page.getByRole('button',{name:'Ride '+target.requestId+' at worker-3'}).click()
  await expect(cockpit).toHaveAttribute('data-seq',String(target.seq))
  await expect(page.locator('.inspector pre')).toHaveText(target.rawLine)
  await expect(page.locator('.flightTag[data-request-id="'+target.requestId+'"]')).toHaveCount(0)
  const another=forwards.find(h=>h.node==='worker-1')
  await page.locator('tr[data-seq="'+another.seq+'"]').click()
  await expect(cockpit).toHaveAttribute('data-request-id',another.requestId)
  const network:string[]=[]
  await page.getByLabel('Playback Speed').selectOption('2')
  page.on('request',r=>network.push(r.url()))
  await page.keyboard.press('r')
  await expect(cockpit).toHaveAttribute('data-kind','ClientSent')
  await expect(cockpit).toHaveAttribute('data-seq',String(another.seq))
  expect(network).toEqual([])
  expect((await (await request.get('/api/state')).json()).session.totalJourneys).toBe(6)
})

test('cold burst shows four siblings failing and switching to their own retry lanes', async ({page,request})=>{
  await request.post('/api/session/reset')
  await page.goto('/')
  await page.getByLabel('Fail once').check()
  await page.getByRole('button',{name:'Send Burst (5)'}).click()
  await expect(page.locator('tbody tr')).toHaveCount(50)
  await page.getByLabel('Hop 5 WorkerFailed').click()
  const peers=page.locator('.flightTag')
  await expect(peers).toHaveCount(4)
  const ids=await peers.evaluateAll(els=>els.map(el=>el.getAttribute('data-request-id')!))
  const traces=await Promise.all(ids.map(async id=>(await request.get('/api/logs?requestId='+id)).json()))
  for (const trace of traces) {
    expect(trace[4].status).toBe(503)
    await expect(page.locator('.flightTag[data-seq="'+trace[4].seq+'"]')).toContainText('503')
  }
  await page.keyboard.press('ArrowRight')
  await expect(page.locator('.cockpit')).toHaveAttribute('data-kind','RetryExcluded')
  await page.keyboard.press('ArrowRight')
  for (const trace of traces) {
    expect(trace[6].node).not.toBe(trace[4].node)
    expect(trace[7].status).toBe(200)
    await expect(page.locator('.flightTag[data-seq="'+trace[6].seq+'"]')).toHaveAttribute('data-node',trace[6].node)
  }
  await page.getByRole('button',{name:'Reset session'}).click()
  await expect(peers).toHaveCount(0)
})

test('visual speeds change dwell without changing saved latency or restarting the trace', async ({page,request})=>{
  test.setTimeout(40000)
  await request.post('/api/session/reset')
  await page.goto('/')
  const id='speed-'+Date.now()
  await page.getByPlaceholder('Auto-generated').fill(id)
  await page.getByRole('button',{name:'Send 1 Request'}).click()
  await page.getByLabel('Hop 7 ClientReceived').waitFor()
  const saved=async()=> (await request.get('/api/logs?requestId='+id)).json()
  const trace=await saved()
  const speed=page.getByLabel('Playback Speed')
  await expect(speed).toHaveValue('0.5')
  const cockpit=page.locator('.cockpit')
  const times:number[]=[]
  for (const rate of [.25,.5,1,2]) {
    // Leave the current hop first. Pausing on an already playing first
    // hop preserves the elapsed fraction, so it cannot time a full dwell.
    await page.getByLabel('Hop 7 ClientReceived').click()
    await page.getByLabel('Hop 1 ClientSent').click()
    await speed.selectOption(String(rate))
    const elapsed=await cockpit.evaluate(el=>new Promise<number>(resolve=>{
      const start=performance.now()
      const observer=new MutationObserver(()=>{
        if (el.getAttribute('data-kind')==='ProxyReceived') {
          observer.disconnect()
          resolve(performance.now()-start)
        }
      })
      observer.observe(el,{attributes:true,attributeFilter:['data-kind']})
      el.querySelector<HTMLButtonElement>('.play')!.click()
    }))
    times.push(Math.round(elapsed))
    expect(elapsed).toBeGreaterThan(1125/rate-90)
    expect(elapsed).toBeLessThan(1125/rate+600)
    await expect(cockpit.locator('[data-field=latency]')).toHaveText('LATENCY '+trace[1].latencyMs+' ms')
    await expect(page.locator('.inspector pre')).toHaveText(trace[1].rawLine)
  }
  console.log('Hop dwell in ms at 0.25x / 0.5x / 1x / 2x:',times)
  expect(await saved()).toEqual(trace)
})

test('native fullscreen resizes WebGL and preserves active playback and request settings',async ({page,request})=>{
  await request.post('/api/session/reset')
  await page.goto('/')
  await page.getByLabel('Delay in milliseconds').fill('123')
  await page.getByRole('button',{name:'Send 1 Request'}).click()
  await page.getByLabel('Hop 4 ForwardingToWorker').click()
  const cockpit=page.locator('.cockpit')
  const checkSize=async (fullscreen:boolean)=>{
    await expect.poll(()=>page.locator('canvas.flight').evaluate((canvas:HTMLCanvasElement,expected)=>{
      const box=canvas.getBoundingClientRect()
      const ratio=Math.min(window.devicePixelRatio,2)
      const gl=canvas.getContext('webgl2')!
      return (document.fullscreenElement===canvas.closest('.cockpit'))===expected &&
        Math.abs(gl.drawingBufferWidth-box.width*ratio)<2 &&
        Math.abs(gl.drawingBufferHeight-box.height*ratio)<2 &&
        (expected ? box.width===innerWidth && box.height===innerHeight : box.width<innerWidth && box.height<innerHeight)
    },fullscreen)).toBe(true)
  }
  await checkSize(false)
  await page.getByRole('button',{name:'Fullscreen',exact:true}).click()
  await checkSize(true)
  await expect(cockpit.locator('.position')).toHaveText('Hop 4 / 7')
  await cockpit.getByLabel('Playback Speed').selectOption('1')
  await cockpit.getByRole('button',{name:'Play Journey'}).click()
  await expect(cockpit).toHaveAttribute('data-kind','WorkerResponded')
  await cockpit.getByRole('button',{name:'Pause',exact:true}).click()
  await cockpit.getByRole('button',{name:'Send 1 Request'}).click()
  await expect(cockpit).toHaveAttribute('data-kind','ClientSent')
  await expect(page.locator('.inspector pre')).toContainText('delayMs=123')
  await cockpit.getByRole('button',{name:'Send Burst (5)'}).click()
  await expect.poll(()=>cockpit.locator('.flightTag').count()).toBeGreaterThanOrEqual(5)
  await expect.poll(async()=> (await (await request.get('/api/state')).json()).session.totalJourneys).toBe(7)
  await cockpit.getByRole('button',{name:/Exit Fullscreen/}).click()
  await checkSize(false)
  await page.setViewportSize({width:1440,height:900})
  await checkSize(false)
  await page.keyboard.press('f')
  await checkSize(true)
  await page.keyboard.press('Escape')
  await checkSize(false)
  await expect(page.locator('.controls .dispatchButtons')).toBeVisible()
})

test('burst and retry animate projected capsules with no sibling line draw calls', async ({page,request})=>{
  test.setTimeout(45000)
  await page.addInitScript(()=>{
    // Record actual WebGL primitives, including draws during lane changes.
    const gl=WebGL2RenderingContext.prototype
    const calls=new Set<string>()
    Object.assign(window,{lineCalls:calls})
    const record=(mode:number,count:number)=>{
      if (mode===gl.LINES || mode===gl.LINE_STRIP || mode===gl.LINE_LOOP) calls.add(mode+':'+count)
    }
    const arrays=gl.drawArrays, elements=gl.drawElements
    gl.drawArrays=function(mode,first,count){record(mode,count);arrays.call(this,mode,first,count)}
    gl.drawElements=function(mode,count,type,offset){record(mode,count);elements.call(this,mode,count,type,offset)}
  })
  await request.post('/api/session/reset')
  await page.goto('/')
  await page.getByLabel('Fail once').check()
  await page.getByRole('button',{name:'Send Burst (5)'}).click()
  await page.getByLabel('Hop 3 AlgorithmSelected').click()
  await page.locator('canvas.flight').waitFor()
  const tags=page.locator('.flightTag')
  await expect(tags).toHaveCount(4)
  const positions=()=>tags.evaluateAll(els=>els.map(el=>el.getBoundingClientRect().x))
  const move=async()=>{
    const before=await positions()
    await page.keyboard.press('ArrowRight')
    await page.waitForTimeout(950)
    const middle=await positions()
    await page.waitForTimeout(1250)
    const end=await positions()
    expect(middle.some((x,i)=>Math.abs(x-before[i])>10 && Math.abs(x-end[i])>10)).toBe(true)
    for (const tag of await tags.all()) {
      const id=await tag.getAttribute('data-request-id')
      const trace=await (await request.get('/api/logs?requestId='+id)).json()
      const seq=await tag.getAttribute('data-seq')
      const hop=trace.find(h=>String(h.seq)===seq)
      const gate=page.locator('.laneSign').filter({hasText:hop.node})
      const a=(await tag.boundingBox())!, b=(await gate.boundingBox())!
      expect(Math.abs(a.x+a.width/2-b.x-b.width/2)).toBeLessThan(55)
    }
  }
  await move()
  await page.getByLabel('Hop 6 RetryExcluded').click()
  await page.waitForTimeout(2150)
  await move()
  await page.getByRole('button',{name:'Reset session'}).click()
  await expect(tags).toHaveCount(0)
  // Only the fixed 48-division architectural grid uses GL_LINES.
  expect(await page.evaluate(()=>Array.from((window as any).lineCalls))).toEqual(['1:196'])
})

type SceneFrame={seq:number,x:number,z:number,facing:number,peers:{id:string,x:number,z:number,visible:boolean}[]}
async function observeFlight(page:Page) {
  // Inspect the actual Three.js scene after rendering, independently of the HUD.
  await page.addInitScript(()=>{
    const hooks=new EventTarget()
    const frames:unknown[]=[]
    Object.assign(window,{__THREE_DEVTOOLS__:hooks,framesSeen:frames})
    hooks.addEventListener('observe',event=>{
      const scene=(event as CustomEvent).detail
      if (!scene.isScene) return
      scene.onAfterRender=(_:unknown,world:any,camera:any)=>{
        const cockpit=document.querySelector<HTMLElement>('.cockpit')!
        frames.push({seq:Number(cockpit.dataset.seq),x:camera.position.x,z:camera.position.z,
          facing:-camera.matrixWorld.elements[10],
          peers:world.children.filter((o:any)=>o.geometry?.type==='CapsuleGeometry')
            .map((o:any)=>({id:o.name,x:o.position.x,z:o.position.z,visible:o.visible}))})
      }
    })
  })
  return ():Promise<SceneFrame[]>=>page.evaluate(()=>(window as any).framesSeen)
}

test('round trip turns the camera and returns each real capsule through the same proxy', async ({page,request})=>{
  const rendered=await observeFlight(page)
  await request.post('/api/session/reset')
  await page.goto('/')
  await page.getByRole('button',{name:'Send Burst (5)'}).click()
  await expect(page.locator('tbody tr')).toHaveCount(35)
  const cockpit=page.locator('.cockpit')
  const id=await cockpit.getAttribute('data-request-id')
  const logs:Hop[]=await (await request.get('/api/logs?requestId='+id)).json()
  const others=await page.locator('.flightTag').evaluateAll(tags=>tags.map(tag=>tag.getAttribute('data-request-id')))
  expect(others).toHaveLength(4)
  const peers:Hop[][]=await Promise.all(others.map(async other=>(await request.get('/api/logs?requestId='+other)).json()))
  await page.getByLabel('Hop 1 ClientSent').click()
  await page.getByLabel('Playback Speed').selectOption('1')
  for (const hop of logs.slice(1)) {
    await page.keyboard.press('ArrowRight')
    await expect(cockpit).toHaveAttribute('data-seq',String(hop.seq))
    if (hop.kind==='WorkerResponded') {
      await expect(cockpit).toHaveClass(/success/)
      await expect(cockpit.locator('.directionCue')).toContainText('RESPONSE')
    }
    await page.waitForTimeout(1100)
  }
  const frames=await rendered()
  const at=logs.map(h=>frames.filter(f=>f.seq===h.seq).at(-1)!)
  console.log('Rendered [x, z, forwardZ]',at.map(f=>[f.x,f.z,f.facing].map(v=>Math.round(v))))
  const [start,proxy,,split,worker,back,home]=at
  expect(split.z).toBeLessThan(proxy.z)
  expect(worker.z).toBeLessThan(split.z)
  expect(split.facing).toBeCloseTo(-1)
  expect(worker.facing).toBeCloseTo(1)
  expect(frames.some(f=>f.seq===logs[4].seq && Math.abs(f.facing)<.75 && f.z < -66)).toBe(true)
  expect(back.z).toBeCloseTo(proxy.z)
  expect(home.z).toBeCloseTo(start.z)
  expect(home.facing).toBeCloseTo(1)
  const laneX=(node:string)=>(Number(node.slice(-1))-2)*13
  expect(worker.x).toBeCloseTo(laneX(logs[4].node))
  for (const trace of peers) {
    expect(trace.map(h=>h.kind)).toEqual(direct)
    // Terminal packets are disposed after fading. Read their final rendered
    // positions before the scene removes the meshes.
    const positions=logs.map(hop=>frames.filter(f=>f.seq===hop.seq)
      .flatMap(f=>f.peers).filter(p=>p.id===trace[0].journeyId).at(-1)!)
    expect(Math.abs(positions[4].x-laneX(trace[4].node))).toBeLessThan(6)
    expect(positions[4].z).toBeLessThan(-66)
    expect(positions[3].z).toBeLessThan(positions[1].z)
    expect(positions[5].z).toBeGreaterThan(positions[4].z)
    expect(positions[5].z).toBeGreaterThanOrEqual(proxy.z)
    expect(positions[5].visible).toBe(true)
    expect(positions[6].z).toBeGreaterThanOrEqual(start.z)
    expect(positions[6].visible).toBe(false)
  }
  await expect(page.locator('.flightTitle')).toContainText('client')
})

test('oncoming responses pass a retrying hero before its final 503 returns home',async ({page,request})=>{
  const rendered=await observeFlight(page)
  await request.post('/api/session/reset')
  await page.goto('/')
  await expect(page.getByRole('button',{name:'Send 1 Request'})).toBeEnabled()
  const id='failed-'+Date.now()
  const result=await request.get('/fail',{headers:{'X-Request-Id':id}})
  expect(result.status()).toBe(503)
  const logs:Hop[]=await (await request.get('/api/logs?requestId='+id)).json()
  expect(logs.map(h=>h.kind)).toEqual([...detour.slice(0,7),'WorkerFailed','ProxyCompleted','ClientReceived'])
  await page.getByLabel('Hop 10 ClientReceived').click()
  await page.getByRole('button',{name:'Send Burst (5)'}).click()
  await expect(page.locator('tbody tr')).toHaveCount(45)
  await page.getByLabel('Playback Speed').selectOption('1')
  await page.getByLabel('Hop 5 WorkerFailed').click()
  await expect(page.locator('.flightTag:visible')).toHaveCount(5)
  await page.keyboard.press('ArrowRight')
  await page.waitForTimeout(1200)
  const retry=(await rendered()).filter(f=>f.seq===logs[5].seq)
  expect(retry.at(-1)!.facing).toBeCloseTo(-1)
  expect(retry.some(f=>f.peers.some(p=>p.visible && p.z> -64 && p.z<f.z))).toBe(true)
  expect(retry.at(-1)!.peers.every(p=>!p.visible && p.z>retry.at(-1)!.z)).toBe(true)
  await page.getByLabel('Hop 8 WorkerFailed').click()
  await page.keyboard.press('ArrowRight')
  await expect(page.locator('.cockpit')).toHaveClass(/warning/)
  await expect.poll(async()=>(await rendered()).at(-1)?.facing).toBeCloseTo(1)
  await page.keyboard.press('ArrowRight')
  await expect.poll(async()=>(await rendered()).at(-1)?.z).toBeCloseTo(0)
  await expect(page.locator('.inspector pre')).toHaveText(logs[9].rawLine)
})
