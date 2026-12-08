import fs from 'node:fs';
const output = process.argv[2];
const wait = ms => new Promise(r => setTimeout(r, ms));
let tab;
for (let i = 0; i < 40 && !tab; i++) {
  try { tab = (await (await fetch('http://127.0.0.1:49364/json/list')).json()).find(p => p.type === 'page'); } catch {}
  if (!tab) await wait(250);
}
if(!tab) throw Error('Chrome unavailable');
const ws = new WebSocket(tab.webSocketDebuggerUrl);
await new Promise((resolve, reject) => { ws.addEventListener('open', resolve); ws.addEventListener('error', reject); });
let id = 0;
const pending = new Map(), errors=[];
let external = [];
ws.addEventListener('message', event => {
  const value = JSON.parse(event.data);
  if (value.id) {
    const p = pending.get(value.id); pending.delete(value.id);
    value.error ? p?.reject(Error(value.error.message)) : p?.resolve(value.result);
  } else if (value.method === 'Runtime.exceptionThrown') errors.push(value.params.exceptionDetails.text);
  else if (value.method === 'Network.responseReceived' && /^https?:/.test(value.params.response.url) && !value.params.response.url.startsWith('http://127.0.0.1:49363/')) external.push(new URL(value.params.response.url).origin);
});
const send=(method,params={})=>new Promise((res,rej)=>{const request=++id;pending.set(request,{resolve:res,reject:rej});ws.send(JSON.stringify({id:request,method,params}));});
async function evaluate(expression) {
  const result=await send('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});
  if (result.exceptionDetails) throw Error(result.exceptionDetails.text);
  return result.result.value;
}
const check = (result, hint) => { if (!result) throw Error(hint); };
async function ready(theme,language) {
  for(let i=0;i<60;i++) {
    try { if(await evaluate("document.documentElement.dataset.theme === '"+theme+"' && document.documentElement.lang === '"+language+"' && !!document.querySelector('platform-design-fixture h1')")) return; } catch {}
    await wait(200);
  }
  throw Error('Preview navigation timed out');
}

async function geometry() {
  return evaluate(`(() => {
    const viewport = innerWidth;
    const cards = [...document.querySelectorAll('.platform-grid > section')];
    const rect = element => element.getBoundingClientRect();
    const exposed = [...document.querySelectorAll('main, main *')].filter(el =>
      el.getClientRects().length && getComputedStyle(el).visibility === 'visible');
    const outside = exposed.filter(el => rect(el).left < -.5 || rect(el).right > viewport + .5)
      .map(el => el.localName + '.' + el.className);
    const title = document.createRange();
    title.selectNodeContents(document.querySelector('h1'));
    const titleBox = title.getBoundingClientRect();
    if (titleBox.left < -.5 || titleBox.right > viewport + .5) outside.push('heading text');
    return {
      viewport, outside, main:{left:rect(document.querySelector('main')).left,right:rect(document.querySelector('main')).right},
      palette:getComputedStyle(document.body).getPropertyValue('--platform-surface').trim(),
      cards:cards.map(el => ({left:rect(el).left,right:rect(el).right,top:rect(el).top})),
      samples:cards.map(el => ({x:Math.round(rect(el).left+16),y:Math.round(rect(el).top+12)})),
    };
  })()`);
}
async function capture(name, width, height, layout) {
  // Chromium's beyond-viewport capture can shift an RTL page during rasterization.
  const shot = await send('Page.captureScreenshot',{format:'png',fromSurface:true,captureBeyondViewport:false});
  const png = Buffer.from(shot.data,'base64');
  check(png.readUInt32BE(16)===width && png.readUInt32BE(20)===height,'Unexpected screenshot dimensions');
  if(layout) {
    const pixels = await evaluate(`(async()=>{
      const bytes=Uint8Array.from(atob('${shot.data}'),ch=>ch.charCodeAt(0));
      const bitmap=await createImageBitmap(new Blob([bytes],{type:'image/png'}));
      try{
        const context=new OffscreenCanvas(bitmap.width,bitmap.height).getContext('2d');
        context.drawImage(bitmap,0,0);
        return ${JSON.stringify(layout.samples)}.map(({x,y}) =>
          '#' + Array.from(context.getImageData(x,y,1,1).data.slice(0,3),value=>value.toString(16).padStart(2,'0')).join(''));
      }finally{bitmap.close();}
    })()`);
    const surface=layout.palette.length===4?'#'+[...layout.palette.slice(1)].map(char=>char+char).join(''):layout.palette;
    check(pixels.every(pixel=>pixel===surface),'Screenshot card positions do not match layout: '+JSON.stringify({pixels,surface,layout}));
  }
  if(name) fs.writeFileSync(output+'/'+name+'.png',png);
}
async function escape() {
  for(const type of ['keyDown','keyUp']) await send('Input.dispatchKeyEvent',{type,key:'Escape',code:'Escape',windowsVirtualKeyCode:27});
}
try {
  for(const key of ['Page','Runtime','Network']) await send(key+'.enable');

  for(const width of [390,768,820,1024,1366,1920]){
    for(const lang of ['en','ar']){
      for(const theme of ['light','dark']){
        let height=860;
        await send('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:false});
        await send('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'reduce'}]});
        await send('Page.navigate',{url:'http://127.0.0.1:49363/?theme='+theme+'&lang='+lang});
        await ready(theme,lang);
        await evaluate('document.fonts.ready.then(()=>true)');
        let layout=await geometry();
        check(layout.viewport===width&&!layout.outside.length,'Clipped elements: '+JSON.stringify({width,lang,theme,layout}));
        check(new Set(layout.cards.map(card=>Math.round(card.left))).size===(width<768?1:width<1024?2:3),'Unexpected grid columns');
        const firstRow=layout.cards.filter(card=>card.top===layout.cards[0].top);
        check(firstRow.every((card,index)=>index===0||(lang==='ar'?card.right<firstRow[index-1].left:card.left>firstRow[index-1].right)),'Grid direction is incorrect');
        const padding=width>=1024?32:width>=768?24:16;
        const inlineStart=lang==='ar'?layout.main.right-layout.cards[0].right:layout.cards[0].left-layout.main.left;
        check(Math.abs(inlineStart-padding)<1,'Unexpected inline-start margin');
        const name=width===1366&&!(theme==='light'&&lang==='ar')?theme+'-'+lang:
          width===390&&lang==='ar'&&theme==='dark'?'mobile-ar':null;
        if(width===390){
          height=await evaluate('Math.max(860,Math.ceil(document.documentElement.scrollHeight))');
          await send('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:false});
          layout=await geometry();
          check(!layout.outside.length,'Clipped elements in expanded viewport');
        }
        await capture(name,width,height,layout);
        console.log(JSON.stringify({width,lang,theme,firstCard:layout.cards[0],captureVerified:true}));
        if(name==='light-en'){
          await evaluate("(()=>{const trigger=document.querySelector('.platform-button--primary');trigger.focus();trigger.click()})()");
          check(await evaluate("document.querySelector('dialog').open && document.querySelector('dialog').contains(document.activeElement)"),'Dialog focus failed');
          await capture('dialog-light',width,height);
          await escape();
          await wait(150);
          check(await evaluate("!document.querySelector('dialog').open && document.activeElement.matches('.platform-button--primary')"),'Dialog did not restore focus');
          await evaluate("(()=>{const node=document.querySelector('summary');node.click();node.parentNode.querySelector('button').focus()})()");
          await capture('dropdown-light',width,height);
          await escape();
          check(await evaluate("!document.querySelector('details').open && document.activeElement.tagName==='SUMMARY'"),'Dropdown keyboard close failed');
        }
      }
    }
  }
  const appExternal=external.filter(origin=>origin!=='http://gc.kis.v2.scr.kaspersky-labs.com');
  check(errors.length===0&&appExternal.length===0,JSON.stringify({errors,appExternal}));
  console.log('24 visual regression cases passed.');
} finally { ws.close(); }
