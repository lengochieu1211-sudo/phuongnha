'use strict';
(() => {
const $=id=>document.getElementById(id), ui=Object.fromEntries(['stop','notice','offer','answer','incoming','apply','outgoing','copy','fingerprint','match','confirm','file','send','receive-panel','receive-label','accept','decline','progress','download','file-status'].map(id=>[id,$(id)]));
const MAX=32*1024*1024, CHUNK=16*1024, LIMIT=64*1024, SESSION_MS=5*60*1000;
const enc=new TextEncoder(), dec=new TextDecoder('utf-8',{fatal:true});
let session=null;
const hex=v=>[...new Uint8Array(v)].map(b=>b.toString(16).padStart(2,'0')).join('').toUpperCase();
const digest=async v=>hex(await crypto.subtle.digest('SHA-256',v));
const random=()=>hex(crypto.getRandomValues(new Uint8Array(16)));
const current=s=>session===s&&!s.dead;
const notice=t=>ui.notice.textContent=t;
const status=t=>ui['file-status'].textContent=t;
const pause=ms=>new Promise(r=>setTimeout(r,ms));
const validId=x=>typeof x==='string'&&/^[0-9A-F]{32}$/.test(x);
const validHash=x=>typeof x==='string'&&/^[0-9A-F]{64}$/.test(x);
const goodName=x=>typeof x==='string'&&x.length>0&&x.length<=180&&x.trim()===x&&!/[\u0000-\u001f\u007f-\u009f\p{Cf}\/\\:*?"<>|]/u.test(x)&&!/[. ]$/.test(x)&&!(/^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)/i.test(x));
function localAddress(a){
 if(typeof a!=='string'||a.length>255)return false;
 if(/^[a-z0-9-]+\.local\.?$/i.test(a))return true;
 if(/^(?:f[cd][0-9a-f]{2}|fe[89ab][0-9a-f]):/i.test(a)||a==='::1')return true;
 const q=a.split('.');if(q.length!==4||q.some(v=>!/^\d{1,3}$/.test(v)||Number(v)>255))return false;
 const [x,y]=q.map(Number);
 return x===10||x===127||x===192&&y===168||x===172&&y>=16&&y<=31||x===169&&y===254;
}
function validSdp(sdp){
 if(typeof sdp!=='string'||sdp.length<50||sdp.length>40000)throw Error('Mã SDP không hợp lệ');
 const lines=sdp.split(/\r?\n/);const media=lines.filter(x=>x.startsWith('m='));
 if(media.length!==1||!/^m=application \d+ UDP\/DTLS\/SCTP webrtc-datachannel$/.test(media[0]))throw Error('Chỉ cho phép kênh dữ liệu');
 const fingerprints=lines.filter(x=>x.startsWith('a=fingerprint:'));
 if(fingerprints.length!==1||!/^a=fingerprint:sha-256 (?:[\dA-F]{2}:){31}[\dA-F]{2}$/i.test(fingerprints[0]))throw Error('Thiếu xác thực DTLS');
 const candidates=lines.filter(x=>x.startsWith('a=candidate:'));
 if(!candidates.length||candidates.length>64)throw Error('Không có kết nối LAN trực tiếp');
 for(const line of candidates){const v=line.split(/\s+/);if(v[7]!=='host'||!localAddress(v[4])||!['udp','tcp'].includes(v[2].toLowerCase()))throw Error('Chặn địa chỉ ngoài LAN hoặc relay');}
 return sdp;
}
function encodeCode(m){const b=enc.encode(JSON.stringify(m));return 'SPW1:'+btoa(String.fromCharCode(...b));}
function decodeCode(raw,expected){
 if(typeof raw!=='string'||raw.length>LIMIT||!raw.startsWith('SPW1:'))throw Error('Mã kết nối không hợp lệ');
 const m=JSON.parse(dec.decode(Uint8Array.from(atob(raw.slice(5)),c=>c.charCodeAt(0))));
 if(!m||m.v!==1||m.kind!==expected||!validId(m.id)||!Number.isSafeInteger(m.exp)||m.exp<Date.now()||m.exp>Date.now()+SESSION_MS+15000)throw Error('Mã không đúng loại hoặc đã hết hạn');
 if(expected==='answer'&&!validHash(m.offerHash))throw Error('Thiếu mã đối chiếu');
 return {v:1,kind:expected,id:m.id,exp:m.exp,...(expected==='answer'?{offerHash:m.offerHash}:{}),sdp:validSdp(m.sdp)};
}
async function candidatePair(s){
 if(!current(s)||s.pc.connectionState!=='connected')return false;
 const stats=await s.pc.getStats();let pair;
 for(const v of stats.values())if(v.type==='transport'&&v.selectedCandidatePairId)pair=stats.get(v.selectedCandidatePairId);
 if(!pair)for(const v of stats.values())if(v.type==='candidate-pair'&&v.state==='succeeded'&&v.nominated){pair=v;break;}
 const a=pair&&stats.get(pair.localCandidateId),b=pair&&stats.get(pair.remoteCandidateId);
 return !!(a&&b&&a.candidateType==='host'&&b.candidateType==='host'&&(!a.address||localAddress(a.address))&&(!b.address||localAddress(b.address)));
}
function reset(t){
 const s=session;session=null;
 if(s){s.dead=true;clearTimeout(s.timer);clearTimeout(s.transferTimer);if(s.url)URL.revokeObjectURL(s.url);try{s.dc?.close();}catch{}try{s.pc.close();}catch{}}
 $('pairDetails').open=true;$('verifyDetails').open=true;$('fileName').textContent='Chọn ảnh / file';ui.stop.disabled=true;ui.offer.disabled=false;ui.answer.disabled=false;ui.apply.disabled=true;ui.incoming.value='';ui.incoming.readOnly=false;ui.outgoing.value='';ui.copy.disabled=true;ui.fingerprint.textContent='Chưa ghép';ui.match.checked=false;ui.match.disabled=true;ui.confirm.disabled=true;ui.file.disabled=true;ui.file.value='';ui.send.disabled=true;ui['receive-panel'].hidden=true;ui.progress.value=0;ui.download.disabled=true;status('');notice(t);
}
function fail(s,e){if(current(s))reset('Dừng phiên: '+(e instanceof Error?e.message:String(e)));}
function setup(role){
 if(session)throw Error('Đang có phiên hoạt động');
 if(!isSecureContext||!crypto.subtle||!window.RTCPeerConnection)throw Error('Cần trình duyệt hỗ trợ WebRTC và ngữ cảnh an toàn HTTPS/localhost');
 const pc=new RTCPeerConnection({iceServers:[],iceTransportPolicy:'all',bundlePolicy:'max-bundle'});
 const s={role,pc,dead:false,id:null,exp:Date.now()+SESSION_MS,localReady:false,peerReady:false,readySent:false,busy:false,done:false,stage:'pair',chain:Promise.resolve()};
 session=s;ui.stop.disabled=false;ui.offer.disabled=true;ui.answer.disabled=true;ui.apply.disabled=true;
 s.timer=setTimeout(()=>fail(s,'Mã hoặc phiên đã hết hạn'),SESSION_MS);
 pc.onconnectionstatechange=()=>{if(!current(s))return;if(['failed','closed','disconnected'].includes(pc.connectionState))fail(s,'Mất kết nối LAN');else if(pc.connectionState==='connected')activate(s).catch(e=>fail(s,e));};
 pc.ondatachannel=e=>{if(s.role!=='answer'||s.dc||e.channel.label!=='syspulse-file-v1'||!e.channel.ordered||e.channel.maxRetransmits!==null||e.channel.maxPacketLifeTime!==null){e.channel.close();fail(s,'Kênh không hợp lệ');return;}bind(s,e.channel);};
 return s;
}
function bind(s,dc){
 s.dc=dc;dc.binaryType='arraybuffer';dc.bufferedAmountLowThreshold=65536;
 dc.onopen=()=>activate(s).catch(e=>fail(s,e));dc.onerror=()=>fail(s,'Lỗi kênh dữ liệu');dc.onclose=()=>{if(current(s)&&s.stage==='declined')reset('Đã từ chối nhận file.');else fail(s,'Kênh đã đóng');};
 dc.onmessage=e=>{s.chain=s.chain.then(()=>onMessage(s,e.data)).catch(err=>fail(s,err));};
}
async function gather(s){
 const end=Date.now()+15000;
 while(current(s)&&s.pc.iceGatheringState!=='complete'&&Date.now()<end)await pause(100);
 if(!current(s)||s.pc.iceGatheringState!=='complete')throw Error('Không thu được địa chỉ LAN');
 return validSdp(s.pc.localDescription.sdp);
}
async function displayPair(s){
 const str=JSON.stringify([s.offer,s.answer]);
 s.fullHash=await digest(enc.encode(str));if(!current(s))return;
 ui.fingerprint.textContent=s.fullHash.slice(0,16).match(/.{4}/g).join(' ');
 ui.match.disabled=false;ui.confirm.disabled=!ui.match.checked;
 notice('Đối chiếu mã xác minh 16 ký tự trên hai thiết bị.');
}
async function makeOffer(){
 const s=setup('offer');try{
   s.id=random();bind(s,s.pc.createDataChannel('syspulse-file-v1',{ordered:true}));
   await s.pc.setLocalDescription(await s.pc.createOffer());const sdp=await gather(s);
   s.offer={v:1,kind:'offer',id:s.id,exp:s.exp,sdp};
   ui.outgoing.value=encodeCode(s.offer);ui.copy.disabled=false;ui.apply.disabled=false;
   notice('Gửi mã này cho máy bên kia qua kênh tin cậy, rồi dán mã trả lời.');
 }catch(e){fail(s,e);}
}
async function beginAnswer(){
 try{const s=setup('answer');ui.apply.disabled=false;notice('Dán mã kết nối được tạo ở máy bên kia.');}catch(e){notice(e.message);}
}
async function apply(){
 const s=session;if(!current(s)||s.busy)return;s.busy=true;ui.apply.disabled=true;ui.incoming.readOnly=true;
 try{
   if(s.role==='answer'&&!s.answer){
     s.offer=decodeCode(ui.incoming.value.trim(),'offer');s.id=s.offer.id;s.exp=s.offer.exp;
     clearTimeout(s.timer);s.timer=setTimeout(()=>fail(s,'Mã hoặc phiên đã hết hạn'),Math.max(0,s.exp-Date.now()));
     await s.pc.setRemoteDescription({type:'offer',sdp:s.offer.sdp});
     await s.pc.setLocalDescription(await s.pc.createAnswer());const sdp=await gather(s);
     s.answer={v:1,kind:'answer',id:s.id,exp:s.exp,offerHash:await digest(enc.encode(JSON.stringify(s.offer))),sdp};
     if(!current(s))return;ui.outgoing.value=encodeCode(s.answer);ui.copy.disabled=false;
   }else if(s.role==='offer'&&!s.answer){
     const a=decodeCode(ui.incoming.value.trim(),'answer');
     if(a.id!==s.id||a.exp!==s.exp||a.offerHash!==await digest(enc.encode(JSON.stringify(s.offer))))throw Error('Mã trả lời không thuộc phiên này');
     s.answer=a;await s.pc.setRemoteDescription({type:'answer',sdp:a.sdp});
   }else throw Error('Phiên đã ghép');
   await displayPair(s);
 }catch(e){fail(s,e);}finally{if(current(s))s.busy=false;}
}
function sendMsg(s,obj){if(!current(s)||s.dc?.readyState!=='open')throw Error('Kênh chưa mở');const raw=JSON.stringify(obj);if(raw.length>4096)throw Error('Khung tin quá dài');s.dc.send(raw);}
async function activate(s){
 if(!current(s)||!s.fullHash||!s.localReady||s.dc?.readyState!=='open'||s.pc.connectionState!=='connected')return;
 if(!(await candidatePair(s)))throw Error('Không xác minh được đường truyền trực tiếp LAN');
 if(!current(s))return;
 if(!s.readySent){s.readySent=true;sendMsg(s,{t:'ready',hash:s.fullHash});}
 if(s.peerReady&&!s.done&&s.stage==='pair'){s.stage='idle';ui.incoming.value='';ui.outgoing.value='';ui.copy.disabled=true;$('pairDetails').open=false;$('verifyDetails').open=false;ui.file.disabled=false;ui.send.disabled=false;notice('Đã xác thực hai thiết bị · kết nối trực tiếp.');}
}
async function ensureReady(s){if(!s.localReady||!s.peerReady||!s.readySent||s.stage==='pair'||!await candidatePair(s)||!current(s))throw Error('Phiên chưa xác thực hoặc mất kết nối LAN');}
function transferTimeout(s){clearTimeout(s.transferTimer);s.transferTimer=setTimeout(()=>fail(s,'Không có phản hồi truyền file'),60000);}
async function onMessage(s,data){
 if(!current(s))return;
 if(typeof data==='string'){
   if(data.length>4096)throw Error('Khung tin quá dài');const m=JSON.parse(data);
   if(!m||typeof m.t!=='string')throw Error('Khung tin sai');
   if(m.t==='ready'){
     if(s.peerReady||s.stage!=='pair'||!s.fullHash||m.hash!==s.fullHash)throw Error('Xác thực phiên không khớp');
     s.peerReady=true;await activate(s);return;
   }
   await ensureReady(s);
   if(m.t==='offer'){
     if(s.stage!=='idle'||s.done||!validId(m.id)||!goodName(m.name)||!Number.isSafeInteger(m.size)||m.size<0||m.size>MAX||!validHash(m.sha))throw Error('Đề nghị file không hợp lệ');
     s.incoming={id:m.id,name:m.name,size:m.size,sha:m.sha,total:0,chunks:[]};s.stage='incoming';ui.send.disabled=true;ui.file.disabled=true;
     ui['receive-label'].textContent=m.name+' · '+m.size.toLocaleString('vi-VN')+' byte';ui['receive-panel'].hidden=false;transferTimeout(s);status('Chờ anh xác nhận nhận file.');
   }else if(m.t==='accept'){
     if(s.stage!=='offered'||m.id!==s.out.id)throw Error('Phản hồi không thuộc file');
     s.stage='sending';transferTimeout(s);sendBytes(s).catch(e=>fail(s,e));
   }else if(m.t==='decline'){
     if(s.stage!=='offered'||m.id!==s.out.id)throw Error('Phản hồi không thuộc file');
     reset('Máy nhận đã từ chối. Tạo phiên mới nếu cần.');
   }else if(m.t==='finish'){
     const f=s.incoming;
     if(s.stage!=='receiving'||!f||m.id!==f.id||f.total!==f.size)throw Error('Thiếu dữ liệu hoặc sai kích thước');
     s.stage='checking';const blob=new Blob(f.chunks);const hash=await digest(await blob.arrayBuffer());
     if(!current(s))return;if(hash!==f.sha)throw Error('SHA-256 không khớp; không lưu file');
     s.done=true;s.stage='done';clearTimeout(s.transferTimer);f.chunks=[];s.url=URL.createObjectURL(blob);ui.download.disabled=false;ui.progress.value=100;
     sendMsg(s,{t:'verified',id:f.id,sha:hash});status('Đã kiểm tra SHA-256. Bấm Tải file để lưu.');
   }else if(m.t==='verified'){
     if(s.stage!=='awaitVerified'||m.id!==s.out.id||m.sha!==s.out.sha)throw Error('Xác minh file không đúng');
     s.done=true;s.stage='done';s.out.bytes=null;clearTimeout(s.transferTimer);ui.progress.value=100;status('Đã gửi và bên nhận xác minh đúng SHA-256.');
   }else throw Error('Lệnh không được hỗ trợ');
 }else{
   await ensureReady(s);const f=s.incoming;
   if(s.stage!=='receiving'||!(data instanceof ArrayBuffer)||!f||data.byteLength<1||data.byteLength>CHUNK||f.total+data.byteLength>f.size)throw Error('Dữ liệu ngoài phiên hoặc quá giới hạn');
   f.chunks.push(data);f.total+=data.byteLength;ui.progress.value=f.size?100*f.total/f.size:100;transferTimeout(s);
 }
}
async function offerFile(s){
 if(!current(s)||s.stage!=='idle'||s.done)return;
 await ensureReady(s);const file=ui.file.files[0];
 if(!file||!goodName(file.name)||file.size>MAX){status('Chọn file tên hợp lệ, tối đa 32 MiB.');return;}
 s.stage='hashing';ui.send.disabled=true;ui.file.disabled=true;status('Đang kiểm tra SHA-256...');
 const bytes=await file.arrayBuffer(),sha=await digest(bytes);
 if(!current(s))return;await ensureReady(s);
 s.out={id:random(),name:file.name,size:bytes.byteLength,sha,bytes};s.stage='offered';
 sendMsg(s,{t:'offer',id:s.out.id,name:s.out.name,size:s.out.size,sha});status('Chờ máy nhận xác nhận.');transferTimeout(s);
}
async function sendBytes(s){
 const f=s.out;let p=0;
 while(p<f.size){
   if(!current(s)||s.stage!=='sending')return;
   const deadline=Date.now()+15000;
   while(s.dc.bufferedAmount>262144){if(!current(s))return;if(Date.now()>deadline)throw Error('Mạng chậm hoặc bị ngắt');await pause(25);}
   const end=Math.min(f.size,p+CHUNK);s.dc.send(f.bytes.slice(p,end));p=end;ui.progress.value=100*p/f.size;transferTimeout(s);
 }
 if(!current(s))return;s.stage='awaitVerified';sendMsg(s,{t:'finish',id:f.id});transferTimeout(s);status('Đang chờ máy nhận xác minh SHA-256.');
}
ui.offer.onclick=()=>makeOffer().catch(e=>notice(e.message));ui.answer.onclick=beginAnswer;ui.apply.onclick=apply;
ui.copy.onclick=async()=>{try{await navigator.clipboard.writeText(ui.outgoing.value);notice('Đã sao chép mã; chia sẻ qua kênh tin cậy.');}catch{ui.outgoing.select();notice('Chọn mã rồi sao chép thủ công.');}};
ui.match.onchange=()=>{ui.confirm.disabled=!ui.match.checked||!session||session.localReady;};
ui.confirm.onclick=async()=>{const s=session;if(!current(s)||!s.fullHash||!ui.match.checked||s.localReady)return;s.localReady=true;ui.match.disabled=true;ui.confirm.disabled=true;notice('Chờ xác nhận trên máy bên kia và kiểm tra đường truyền.');try{await activate(s);}catch(e){fail(s,e);}};
ui.file.onchange=()=>{$('fileName').textContent=ui.file.files[0]?.name||'Chọn ảnh / file';};ui.send.onclick=()=>{const s=session;offerFile(s).catch(e=>fail(s,e));};
ui.accept.onclick=()=>{const s=session;if(!current(s)||s.stage!=='incoming')return;ui['receive-panel'].hidden=true;s.stage='receiving';try{sendMsg(s,{t:'accept',id:s.incoming.id});transferTimeout(s);}catch(e){fail(s,e);}};
ui.decline.onclick=()=>{const s=session;if(!current(s)||s.stage!=='incoming')return;try{sendMsg(s,{t:'decline',id:s.incoming.id});ui['receive-panel'].hidden=true;s.stage='declined';status('Đã từ chối nhận.');clearTimeout(s.transferTimer);}catch(e){fail(s,e);}};
ui.download.onclick=()=>{const s=session;if(!current(s)||!s.done||!s.url||!s.incoming)return;const a=document.createElement('a');a.href=s.url;a.download=s.incoming.name;a.click();status('Đã yêu cầu trình duyệt tải file đã xác minh.');};
ui.stop.onclick=()=>reset('Đã dừng phiên.');window.addEventListener('pagehide',()=>reset('Đã đóng phiên.'));
reset('Mở trang TEST tin cậy trên cả hai thiết bị cùng mạng. Không qua máy chủ trung chuyển.');
})();
