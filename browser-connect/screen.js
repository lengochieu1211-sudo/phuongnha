'use strict';
(() => {
const $=id=>document.getElementById(id), ui=Object.fromEntries(['stop','notice','offer','answer','incoming','apply','outgoing','copy','fingerprint','match','confirm','share','remoteVideo','preview','expand','sessionState','runtime','guidance','pairDetails','verifyDetails'].map(id=>[id,$(id)]));
const PAIR_MS=5*60*1000, SHARE_MS=30*60*1000, LIMIT=96*1024;
const enc=new TextEncoder(),dec=new TextDecoder('utf-8',{fatal:true});let session=null;
const hex=v=>[...new Uint8Array(v)].map(b=>b.toString(16).padStart(2,'0')).join('').toUpperCase();
const digest=async v=>hex(await crypto.subtle.digest('SHA-256',v));
const random=()=>hex(crypto.getRandomValues(new Uint8Array(16)));
const current=s=>!!s&&session===s&&!s.dead;
const notice=t=>ui.notice.textContent=t, runtime=t=>ui.runtime.textContent=t;
const pause=ms=>new Promise(r=>setTimeout(r,ms));
const validId=x=>typeof x==='string'&&/^[0-9A-F]{32}$/.test(x);
const validHash=x=>typeof x==='string'&&/^[0-9A-F]{64}$/.test(x);
function localAddress(a){
 if(typeof a!=='string'||a.length>255)return false;
 if(/^[a-z0-9-]+\.local\.?$/i.test(a))return true;
 if(/^(?:f[cd][0-9a-f]{2}|fe[89ab][0-9a-f]):/i.test(a)||a==='::1')return true;
 const q=a.split('.');if(q.length!==4||q.some(v=>!/^\d{1,3}$/.test(v)||Number(v)>255))return false;
 const [x,y]=q.map(Number);return x===10||x===127||x===192&&y===168||x===172&&y>=16&&y<=31||x===169&&y===254;
}
function validSdp(sdp,kind){
 if(typeof sdp!=='string'||sdp.length<50||sdp.length>60000)throw Error('Mã SDP không hợp lệ');
 const lines=sdp.split(/\r?\n/), sections=[];let part=null;
 for(const l of lines){if(l.startsWith('m=')){part=[l];sections.push(part);}else if(part)part.push(l);}
 if(sections.length!==2)throw Error('Chỉ cho phép một luồng hình và một kênh xác nhận');
 const video=sections.find(a=>a[0].startsWith('m=video ')),app=sections.find(a=>a[0].startsWith('m=application '));
 if(!video||!app||!/^m=video [1-9]\d* UDP\/TLS\/RTP\/SAVPF(?: \d+)+$/.test(video[0])||!/^m=application [1-9]\d* UDP\/DTLS\/SCTP webrtc-datachannel$/.test(app[0]))throw Error('Loại media không được hỗ trợ');
 const dir=video.filter(x=>/^a=(sendonly|recvonly|sendrecv|inactive)$/.test(x));
 if(dir.length!==1||dir[0]!== (kind==='offer'?'a=sendonly':'a=recvonly'))throw Error('Chỉ cho phép một chiều chia sẻ');
 const mids=sections.map(x=>x.find(l=>l.startsWith('a=mid:'))?.slice(6));
 const bundle=lines.filter(x=>x.startsWith('a=group:BUNDLE '));
 if(mids.some(x=>!x)||mids[0]===mids[1]||bundle.length!==1||!mids.every(x=>bundle[0].split(/\s+/).slice(1).includes(x)))throw Error('Phải ghép chung một đường truyền');
 const fingerprints=lines.filter(x=>x.startsWith('a=fingerprint:'));
 if(!fingerprints.length||fingerprints.some(x=>!/^a=fingerprint:sha-256 (?:[\dA-F]{2}:){31}[\dA-F]{2}$/i.test(x))||new Set(fingerprints.map(x=>x.toUpperCase())).size!==1)throw Error('Thiếu xác thực DTLS');
 const candidates=lines.filter(x=>x.startsWith('a=candidate:'));
 if(!candidates.length||candidates.length>64)throw Error('Không có kết nối LAN trực tiếp');
 for(const line of candidates){const v=line.split(/\s+/);if(v[7]!=='host'||!localAddress(v[4])||!['udp','tcp'].includes(v[2].toLowerCase()))throw Error('Chặn địa chỉ ngoài LAN hoặc relay');}
 return sdp;
}
function encodeCode(m){const b=enc.encode(JSON.stringify(m));let raw='';for(let i=0;i<b.length;i+=8192)raw+=String.fromCharCode(...b.slice(i,i+8192));return 'SPS1:'+btoa(raw);}
function decodeCode(raw,expected){
 if(typeof raw!=='string'||raw.length>LIMIT||!raw.startsWith('SPS1:'))throw Error('Mã chia sẻ không hợp lệ');
 const m=JSON.parse(dec.decode(Uint8Array.from(atob(raw.slice(5)),c=>c.charCodeAt(0))));
 if(!m||m.v!==1||m.kind!==expected||!validId(m.id)||!Number.isSafeInteger(m.exp)||m.exp<Date.now()||m.exp>Date.now()+PAIR_MS+15000)throw Error('Mã không đúng loại hoặc đã hết hạn');
 if(expected==='answer'&&!validHash(m.offerHash))throw Error('Thiếu mã đối chiếu');
 return {v:1,kind:expected,id:m.id,exp:m.exp,...(expected==='answer'?{offerHash:m.offerHash}:{}),sdp:validSdp(m.sdp,expected)};
}
async function candidatePair(s){
 if(!current(s)||s.pc.connectionState!=='connected')return false;
 const stats=await s.pc.getStats();let pair;
 for(const v of stats.values())if(v.type==='transport'&&v.selectedCandidatePairId)pair=stats.get(v.selectedCandidatePairId);
 if(!pair)for(const v of stats.values())if(v.type==='candidate-pair'&&v.state==='succeeded'&&v.nominated){pair=v;break;}
 const a=pair&&stats.get(pair.localCandidateId),b=pair&&stats.get(pair.remoteCandidateId);
 return !!(a&&b&&a.candidateType==='host'&&b.candidateType==='host'&&(!a.address||localAddress(a.address))&&(!b.address||localAddress(b.address)));
}
function showState(t,active=false){ui.sessionState.textContent=t;ui.sessionState.classList.toggle('active',active);}
function reset(t){
 const s=session;session=null;
 if(s){s.dead=true;clearTimeout(s.timer);clearInterval(s.guard);if(s.stream)for(const tr of s.stream.getTracks())tr.stop();if(s.remote)try{s.remote.stop();}catch{}try{s.dc?.close();}catch{}try{s.pc.close();}catch{}}
 ui.remoteVideo.pause();ui.remoteVideo.srcObject=null;ui.preview.hidden=true;ui.expand.disabled=true;
 ui.pairDetails.open=true;ui.verifyDetails.open=true;ui.stop.disabled=true;ui.offer.disabled=false;ui.answer.disabled=false;ui.apply.disabled=true;ui.incoming.value='';ui.incoming.readOnly=false;ui.outgoing.value='';ui.copy.disabled=true;ui.fingerprint.textContent='Chưa ghép';ui.match.checked=false;ui.match.disabled=true;ui.confirm.disabled=true;ui.share.disabled=true;ui.share.hidden=false;
 ui.guidance.textContent='Ghép hai thiết bị trước. Máy chia sẻ phải tự chọn màn hình/cửa sổ bằng hộp thoại của trình duyệt.';showState('Chưa kết nối');runtime('');notice(t);
}
function fail(s,e){if(current(s))reset('Dừng phiên: '+(e instanceof Error?e.message:String(e)));}
function setup(role){
 if(session)throw Error('Đang có phiên hoạt động');
 if(!isSecureContext||!crypto.subtle||!window.RTCPeerConnection)throw Error('Cần trình duyệt hỗ trợ WebRTC và ngữ cảnh an toàn HTTPS/localhost');
 if(role==='offer'&&!navigator.mediaDevices?.getDisplayMedia)throw Error('Trình duyệt này chưa hỗ trợ chia sẻ màn hình; có thể dùng để xem.');
 const pc=new RTCPeerConnection({iceServers:[],iceTransportPolicy:'all',bundlePolicy:'max-bundle'});
 const s={role,pc,dead:false,id:null,exp:Date.now()+PAIR_MS,localReady:false,peerReady:false,readySent:false,busy:false,stage:'pair',chain:Promise.resolve()};
 session=s;ui.stop.disabled=false;ui.offer.disabled=true;ui.answer.disabled=true;ui.apply.disabled=true;ui.share.hidden=role==='answer';showState(role==='offer'?'Máy chia sẻ · đang ghép':'Máy xem · đang ghép');
 s.timer=setTimeout(()=>fail(s,'Mã ghép đã hết hạn'),PAIR_MS);
 pc.onconnectionstatechange=()=>{if(!current(s))return;if(['failed','closed','disconnected'].includes(pc.connectionState))fail(s,'Mất kết nối LAN');else if(pc.connectionState==='connected')activate(s).catch(e=>fail(s,e));};
 pc.ondatachannel=e=>{if(s.role!=='answer'||s.dc||e.channel.label!=='syspulse-screen-v1'||!e.channel.ordered||e.channel.maxRetransmits!==null||e.channel.maxPacketLifeTime!==null){e.channel.close();fail(s,'Kênh không hợp lệ');return;}bind(s,e.channel);};
 pc.ontrack=e=>{if(!current(s)||s.role!=='answer'||s.remote||e.track.kind!=='video'){e.track.stop();fail(s,'Luồng media ngoài phạm vi');return;}s.remote=e.track;e.track.onended=()=>fail(s,'Luồng hình đã dừng');if(s.stage==='sharing')showRemote(s);};
 return s;
}
function bind(s,dc){s.dc=dc;dc.onopen=()=>activate(s).catch(e=>fail(s,e));dc.onerror=()=>fail(s,'Lỗi kênh xác nhận');dc.onclose=()=>fail(s,'Đối tác đã đóng phiên');dc.onmessage=e=>{s.chain=s.chain.then(()=>onMessage(s,e.data)).catch(err=>fail(s,err));};}
async function gather(s,kind){
 const end=Date.now()+15000;while(current(s)&&s.pc.iceGatheringState!=='complete'&&Date.now()<end)await pause(100);
 if(!current(s)||s.pc.iceGatheringState!=='complete')throw Error('Không thu được địa chỉ LAN');
 return validSdp(s.pc.localDescription.sdp,kind);
}
async function displayPair(s){s.fullHash=await digest(enc.encode(JSON.stringify([s.offer,s.answer])));if(!current(s))return;ui.fingerprint.textContent=s.fullHash.slice(0,16).match(/.{4}/g).join(' ');ui.match.disabled=false;ui.confirm.disabled=!ui.match.checked;notice('Đối chiếu mã xác minh 16 ký tự trên hai thiết bị.');}
async function makeOffer(){
 const s=setup('offer');try{
   s.id=random();s.transceiver=s.pc.addTransceiver('video',{direction:'sendonly'});bind(s,s.pc.createDataChannel('syspulse-screen-v1',{ordered:true}));
   await s.pc.setLocalDescription(await s.pc.createOffer());const sdp=await gather(s,'offer');
   s.offer={v:1,kind:'offer',id:s.id,exp:s.exp,sdp};ui.outgoing.value=encodeCode(s.offer);ui.copy.disabled=false;ui.apply.disabled=false;
   notice('Gửi mã này cho máy xem qua kênh tin cậy, rồi dán mã trả lời.');
 }catch(e){fail(s,e);}
}
function beginAnswer(){try{setup('answer');ui.apply.disabled=false;notice('Dán mã được tạo ở máy chia sẻ.');}catch(e){notice(e.message);}}
function checkMedia(s){const t=s.pc.getTransceivers();if(t.length!==1||t[0].receiver.track.kind!=='video'||t[0].sender.track!==null)throw Error('Luồng hình không hợp lệ');s.transceiver=t[0];}
async function apply(){
 const s=session;if(!current(s)||s.busy)return;s.busy=true;ui.apply.disabled=true;ui.incoming.readOnly=true;
 try{
   if(s.role==='answer'&&!s.answer){
     s.offer=decodeCode(ui.incoming.value.trim(),'offer');s.id=s.offer.id;s.exp=s.offer.exp;
     clearTimeout(s.timer);s.timer=setTimeout(()=>fail(s,'Mã ghép đã hết hạn'),Math.max(0,s.exp-Date.now()));
     await s.pc.setRemoteDescription({type:'offer',sdp:s.offer.sdp});checkMedia(s);s.transceiver.direction='recvonly';
     await s.pc.setLocalDescription(await s.pc.createAnswer());const sdp=await gather(s,'answer');
     s.answer={v:1,kind:'answer',id:s.id,exp:s.exp,offerHash:await digest(enc.encode(JSON.stringify(s.offer))),sdp};
     if(!current(s))return;ui.outgoing.value=encodeCode(s.answer);ui.copy.disabled=false;
   }else if(s.role==='offer'&&!s.answer){
     const a=decodeCode(ui.incoming.value.trim(),'answer');
     if(a.id!==s.id||a.exp!==s.exp||a.offerHash!==await digest(enc.encode(JSON.stringify(s.offer))))throw Error('Mã trả lời không thuộc phiên này');
     s.answer=a;await s.pc.setRemoteDescription({type:'answer',sdp:a.sdp});checkMedia(s);
   }else throw Error('Phiên đã ghép');
   await displayPair(s);
 }catch(e){fail(s,e);}finally{if(current(s))s.busy=false;}
}
function sendMsg(s,m){if(!current(s)||s.dc?.readyState!=='open')throw Error('Kênh chưa mở');s.dc.send(JSON.stringify(m));}
async function activate(s){
 if(!current(s)||!s.fullHash||!s.localReady||s.dc?.readyState!=='open'||s.pc.connectionState!=='connected')return;
 if(!(await candidatePair(s)))throw Error('Không xác minh được đường truyền trực tiếp LAN');
 if(!current(s))return;
 if(!s.readySent){s.readySent=true;sendMsg(s,{t:'ready',hash:s.fullHash});}
 if(s.peerReady&&s.stage==='pair'){
  checkMedia(s);if(s.transceiver.currentDirection!==(s.role==='offer'?'sendonly':'recvonly'))throw Error('Hướng chia sẻ sai');
  s.stage='ready';ui.incoming.value='';ui.outgoing.value='';ui.copy.disabled=true;ui.pairDetails.open=false;ui.verifyDetails.open=false;
  showState('Đã xác thực · chưa chia sẻ');notice('Kết nối trực tiếp đã xác thực trên hai thiết bị.');
  ui.share.disabled=s.role!=='offer';ui.guidance.textContent=s.role==='offer'?'Bấm chọn màn hình; trình duyệt sẽ hỏi quyền và cho chọn cửa sổ.':'Chờ máy chia sẻ chủ động chọn màn hình.';
  clearTimeout(s.timer);s.timer=setTimeout(()=>fail(s,'Phiên đã hết 30 phút'),SHARE_MS);
  s.guard=setInterval(async()=>{try{if(current(s)&&!await candidatePair(s))fail(s,'Đường truyền LAN không còn hợp lệ');}catch(e){fail(s,e);}},3000);
 }
}
async function onMessage(s,data){
 if(!current(s))return;
 if(typeof data!=='string'||data.length>512)throw Error('Lệnh ngoài phạm vi phiên chỉ xem');
 const m=JSON.parse(data);
 if(m?.t==='ready'){
  if(s.peerReady||s.stage!=='pair'||!s.fullHash||m.hash!==s.fullHash)throw Error('Xác thực phiên không khớp');
  s.peerReady=true;await activate(s);return;
 }
 if(!s.localReady||!s.peerReady||!s.readySent||s.stage==='pair'||!await candidatePair(s)||!current(s))throw Error('Phiên chưa xác thực hoặc mất kết nối LAN');
 if(m?.t==='sharing'&&s.role==='answer'&&s.stage==='ready'&&m.hash===s.fullHash){s.stage='sharing';showState('Đang xem trực tiếp',true);ui.guidance.textContent='Chỉ xem. Bấm Dừng để ngắt ngay phiên.';showRemote(s);return;}
 throw Error('Lệnh không được hỗ trợ');
}
function showRemote(s){
 if(!current(s)||s.role!=='answer'||s.stage!=='sharing'||!s.remote)return;
 ui.remoteVideo.srcObject=new MediaStream([s.remote]);ui.preview.hidden=false;ui.expand.disabled=false;
 ui.remoteVideo.play().catch(()=>runtime('Bấm video để bắt đầu xem nếu trình duyệt yêu cầu.'));
}
async function startShare(){
 const s=session;if(!current(s)||s.role!=='offer'||s.stage!=='ready'||!s.localReady||!s.peerReady||!s.readySent||s.pc.connectionState!=='connected')return;
 s.stage='choosing';ui.share.disabled=true;showState('Đang chọn cửa sổ/màn hình');
 let stream;
 try{
  // Called only inside user click: browser prompts for a display source every time.
  stream=await navigator.mediaDevices.getDisplayMedia({video:{width:{ideal:1280},height:{ideal:720},frameRate:{ideal:15,max:20}},audio:false});
  if(!current(s)||s.stage!=='choosing'){for(const t of stream.getTracks())t.stop();return;}
  s.stream=stream;
  const tracks=stream.getTracks();if(tracks.length!==1||tracks[0].kind!=='video'||tracks[0].readyState!=='live')throw Error('Chỉ cho phép một luồng hình, không âm thanh');
  if(!await candidatePair(s)||!current(s))throw Error('Kết nối LAN không hợp lệ');
  const tr=tracks[0];tr.onended=()=>fail(s,'Người chia sẻ đã dừng từ trình duyệt');
  s.stage='sharing';showState('ĐANG CHIA SẺ MÀN HÌNH',true);ui.guidance.textContent='Màn hình đang được truyền. Bấm Dừng để ngắt ngay phiên.';
  sendMsg(s,{t:'sharing',hash:s.fullHash});
  await s.transceiver.sender.replaceTrack(tr);
  if(!current(s)){tr.stop();return;}
  runtime('Chỉ hình ảnh, không âm thanh. Phiên có giới hạn 30 phút.');
 }catch(e){if(stream)for(const t of stream.getTracks())t.stop();if(current(s)){if(e?.name==='NotAllowedError'||e?.name==='AbortError'){s.stream=null;s.stage='ready';ui.share.disabled=false;showState('Đã xác thực · chưa chia sẻ');runtime('Đã hủy chọn màn hình. Không truyền dữ liệu.');}else fail(s,e);}}
}
ui.offer.onclick=()=>makeOffer().catch(e=>notice(e.message));ui.answer.onclick=beginAnswer;ui.apply.onclick=apply;
ui.copy.onclick=async()=>{try{await navigator.clipboard.writeText(ui.outgoing.value);notice('Đã sao chép mã; chia sẻ qua kênh tin cậy.');}catch{ui.outgoing.select();notice('Chọn mã rồi sao chép thủ công.');}};
ui.match.onchange=()=>{ui.confirm.disabled=!ui.match.checked||!session||session.localReady;};
ui.confirm.onclick=async()=>{const s=session;if(!current(s)||!s.fullHash||!ui.match.checked||s.localReady)return;s.localReady=true;ui.match.disabled=true;ui.confirm.disabled=true;notice('Chờ máy kia xác nhận kết nối chỉ xem.');try{await activate(s);}catch(e){fail(s,e);}};
ui.share.onclick=startShare;ui.stop.onclick=()=>reset('Đã dừng phiên. Không còn chia sẻ.');
ui.remoteVideo.onclick=()=>ui.remoteVideo.play().catch(()=>{});
ui.expand.onclick=async()=>{try{if(!ui.preview.hidden&&ui.remoteVideo.requestFullscreen)await ui.remoteVideo.requestFullscreen();}catch{runtime('Trình duyệt không hỗ trợ toàn màn hình.');}};
window.addEventListener('pagehide',()=>reset('Đã đóng phiên.'));
reset('Chia sẻ chỉ xem qua kết nối trực tiếp. Không ghi âm, không điều khiển máy.');
})();
