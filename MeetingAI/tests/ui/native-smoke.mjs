// Windows CI only: a freshly launched EXE with WebView2 debugging enabled
// by the runner. No real user data, keys, or outbound AI calls.
import fs from 'node:fs/promises';
import assert from 'node:assert/strict';
const port = Number(process.env.MEETINGAI_WEBVIEW_DEBUG_PORT || 9222);
const dir = process.argv[2] || 'dist/native-evidence';
await fs.mkdir(dir, {recursive:true});
const delay = ms => new Promise(r=>setTimeout(r,ms));
let target;
for(let i=0;i<90;i++){
  try {
    const list=await (await fetch(`http://127.0.0.1:${port}/json/list`)).json();
    target=list.find(x=>x.type==='page' && /^http:\/\/127\.0\.0\.1:\d+\//.test(x.url));
    if(target) break;
  } catch {}
  await delay(1000);
}
assert(target,'Actual WebView2 page was not available');
const ws = new WebSocket(target.webSocketDebuggerUrl);
await new Promise((res,rej)=>{ws.addEventListener('open',res,{once:true});ws.addEventListener('error',rej,{once:true});});
let next=0, pending=new Map();
ws.addEventListener('message',event=>{
 const msg=JSON.parse(event.data); if(!msg.id||!pending.has(msg.id))return;
 const {res,rej}=pending.get(msg.id);pending.delete(msg.id);msg.error?rej(Error(msg.error.message)):res(msg.result);
});
function cdp(method,params={}){
 return new Promise((res,rej)=>{const id=++next;pending.set(id,{res,rej});ws.send(JSON.stringify({id,method,params}));});
}
async function evaluate(expression){
 const r=await cdp('Runtime.evaluate',{expression,awaitPromise:true,returnByValue:true});
 if(r.exceptionDetails)throw Error(r.exceptionDetails.exception?.description||r.exceptionDetails.text);
 return r.result.value;
}
async function until(expression,label){
 for(let i=0;i<80;i++){if(await evaluate(expression))return;await delay(250);}
 throw Error('Timed out: '+label);
}
async function screenshot(name){
 const result=await cdp('Page.captureScreenshot',{format:'png',captureBeyondViewport:false});
 await fs.writeFile(`${dir}/${name}.png`,Buffer.from(result.data,'base64'));
}
try {
 await until("!!sessionStorage.getItem('meetingai.session') && document.querySelector('#quickSttLanguage')?.value === 'auto' && !document.querySelector('#viewStudio').classList.contains('hidden')",'boot');
 const check=await evaluate(`(async()=>{const t=sessionStorage.getItem('meetingai.session');const a=await fetch('/api/bootstrap',{headers:{'X-MeetingAI-Session':t}});const b=await a.json();return {ok:a.ok,provider:b.settings?.activeLlmProvider,language:b.settings?.sttLanguage,templates:b.templates?.map(t=>t.id)};})()`);
 assert.equal(check.ok,true);assert.equal(check.provider,'OfflineBuiltIn');assert.ok(check.templates.includes('construction'));
 await screenshot('01-studio');
 // Actual text creation through the UI.
 await evaluate(`(()=>{document.querySelector('#pasteTextBtn').click();document.querySelector('#pasteTitleInput').value='Kiểm thử cuộc họp công trường';document.querySelector('#pasteTranscriptInput').value='[00:01] Minh: Cần kiểm tra bản vẽ trước ngày 30/12.\\n[00:10] Minh: Chưa thống nhất phương án A.\\n[00:20] Lan: Tôi sẽ gửi bản vẽ ngày mai.';document.querySelector('#confirmPasteOfflineBtn').click();return true;})()`);
 await until("document.querySelector('#summaryRendered')?.innerText.includes('Chưa chỉ định')",'offline minutes');
 await evaluate("document.querySelector('[data-tab=transcript]').click(); true");
 await until("document.querySelectorAll('.segment-row').length===3",'live transcript');
 await evaluate("document.querySelector('.segment-review-controls button').click(); true");
 await until("document.querySelector('#speakerModal').open",'speaker popup');
 await screenshot('02-speaker-dialog');
 await evaluate("document.querySelector('#speakerNameInput').value='Anh Minh';document.querySelector('#speakerForm').requestSubmit();true");
 await until("document.querySelector('.segment-review-controls .muted')?.textContent.includes('Anh Minh')",'rename committed');
 await evaluate("document.querySelector('.segment-review-controls button:nth-of-type(2)').click();true");
 await until("document.querySelector('.segment-review-controls button:nth-of-type(2)')?.textContent==='Bỏ đánh dấu'",'review flag committed');
 await screenshot('03-transcript-review');
 await evaluate("document.querySelector('#themeToggleBtn').click();true");
 await until("document.documentElement.dataset.theme==='light'",'light theme');
 await screenshot('04-light');
 const final=await evaluate(`(async()=>{const t=sessionStorage.getItem('meetingai.session');const a=await fetch('/api/bootstrap',{headers:{'X-MeetingAI-Session':t}}).then(r=>r.json());const m=a.meetings.find(x=>x.title==='Kiểm thử cuộc họp công trường');const bytes=new Uint8Array(await fetch('/api/meetings/'+m.id+'/export?format=docx',{headers:{'X-MeetingAI-Session':t}}).then(r=>r.arrayBuffer()));return {speaker:m.segments[0].speaker,review:m.segments[0].needsReview,stale:m.summaryNeedsReview,bytes:bytes.length,zip:bytes[0]===80&&bytes[1]===75};})()`);
 assert.equal(final.speaker,'Anh Minh');assert.equal(final.review,true);assert.equal(final.stale,true);assert.ok(final.zip&&final.bytes>500);
 await fs.writeFile(`${dir}/native-smoke.json`,JSON.stringify({status:'PASS',actualWebView2:true,provider:check.provider, ...final},null,2));
 console.log('Native EXE WebView2 UI smoke PASS: create text, local summary, speaker edit, review status, theme, DOCX.');
} finally {ws.close();}
