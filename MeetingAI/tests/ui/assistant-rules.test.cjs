const assert = require('node:assert/strict');
// Exercise the exact browser global regardless of the repository's Node module mode.
const fs = require('node:fs');
const vm = require('node:vm');
const path = require('node:path');
const sandbox = {};
vm.runInNewContext(fs.readFileSync(path.resolve(__dirname, '../../src/MeetingAI.App/wwwroot/assistant-rules.js'), 'utf8'), sandbox);
const r = sandbox.MeetingAssistantRules;
assert.equal(typeof r.fromError, 'function');
let passed=0;
function check(name,fn){fn();console.log('PASS',name);passed++}
check('401 never echoes credential',()=>{const tip=r.fromError('HTTP 401 Incorrect API key SECRET');assert.equal(tip.key,'auth');assert(!JSON.stringify(tip).includes('SECRET'))});
check('403 and quota',()=>{assert.equal(r.fromError('HTTP 403').key,'denied');assert.equal(r.fromError('HTTP 429').key,'quota')});
check('model missing, disk, mic, network and invalid audio',()=>{assert.equal(r.fromError('Chưa tải model Whisper').key,'model');assert.equal(r.fromError('Ổ đĩa sắp đầy').key,'disk');assert.equal(r.fromError('Thiết bị Micro bị ngắt').key,'device');assert.equal(r.fromError('Mất kết nối').key,'network');assert.equal(r.fromError('File âm thanh không hợp lệ').key,'audio')});
check('unknown error no speculation',()=>assert.equal(r.fromError('Unexpected arbitrary text'),null));
check('quiet waits 20 recorded seconds, recovers on signal',()=>{const s={isRecording:true,elapsedSeconds:10,systemLevel:0,micLevel:0};const a=r.observeRecording(s,null);assert.equal(a.tip,null);assert.equal(a.silentFrom,10);assert.equal(r.observeRecording({...s,elapsedSeconds:29.9},10).tip,null);assert.equal(r.observeRecording({...s,elapsedSeconds:30},10).tip.key,'quiet');assert.equal(r.observeRecording({...s,micLevel:0.3,elapsedSeconds:31},10).silentFrom,null)});
check('pause and mode-specific source',()=>{assert.equal(r.observeRecording({isRecording:true,isPaused:true,elapsedSeconds:100},0).silentFrom,null);assert.equal(r.observeRecording({isRecording:true,mode:'MicOnly',systemLevel:1,micLevel:0,elapsedSeconds:30},0).tip.key,'quiet');assert.equal(r.observeRecording({isRecording:true,mode:'Both',systemLevel:1,micLevel:0,elapsedSeconds:30},0).tip,null)});
check('actual fault higher priority than silence',()=>assert.equal(r.observeRecording({isRecording:true,hasRecordingFault:true,warningMessage:'Disk full'},0).tip.key,'fault'));
check('caption error is independent',()=>assert.equal(r.observeRecording({isRecording:true,liveCaption:{state:'error',message:'unknown'}},0).tip.key,'caption'));
check('master off, no alerts, dedupe',()=>{const t=r.tips.model,last=new Map();assert(!r.shouldNotify(t,false,true,0,last));assert(!r.shouldNotify(t,true,false,0,last));assert(r.shouldNotify(t,true,true,0,last));last.set(t.key,0);assert(!r.shouldNotify(t,true,true,119999,last));assert(r.shouldNotify(t,true,true,120000,last));});
check('only local Vietnamese voice',()=>{const remote={lang:'vi-VN',localService:false},en={lang:'en-US',localService:true},vi={lang:'vi-VN',localService:true};assert.equal(r.localVietnameseVoice([remote,en]),null);assert.equal(r.localVietnameseVoice([remote,en,vi]),vi)});
check('one silent source independently after evidence while opposite source is active',()=>{
  const base={isRecording:true,mode:'Both',systemSourceActive:true,micSourceActive:true,systemLevel:0.3,micLevel:0};
  let o=r.observeSources({...base,elapsedSeconds:0});
  o=r.observeSources({...base,elapsedSeconds:5},o);
  o=r.observeSources({...base,elapsedSeconds:20,systemLevel:0},o);
  assert.equal(o.tip,null);
  o=r.observeSources({...base,elapsedSeconds:46},o);
  assert.equal(o.tip.key,'micQuiet');
  assert.equal(r.observeSources({...base,micLevel:0.3,elapsedSeconds:47},o).tip,null);
  const reverse={...base,systemLevel:0,micLevel:.3};
  let rr=r.observeSources({...reverse,elapsedSeconds:0});
  rr=r.observeSources({...reverse,elapsedSeconds:8},rr);
  rr=r.observeSources({...reverse,elapsedSeconds:46},rr);
  assert.equal(rr.tip.key,'systemQuiet');
});
check('natural silence and known endpoint failure distinct',()=>{
  const idle={isRecording:true,mode:'Both',systemSourceActive:true,micSourceActive:true,systemLevel:0,micLevel:0};
  let o=r.observeSources({...idle,elapsedSeconds:0});
  o=r.observeSources({...idle,elapsedSeconds:90},o);
  assert.equal(o.tip,null);
  assert.equal(r.sourceState(idle,'mic'),'quiet');
  assert.equal(r.sourceState({...idle,micSourceActive:false},'mic'),'failed');
  assert.equal(r.sourceState({...idle,mode:'SystemOnly'},'mic'),'disabled');
});
check('audio check isolates time windows without treating other input as pass',()=>{
  const b={isRecording:true,isAudioCheck:true,mode:'Both',systemSourceActive:true,micSourceActive:true};
  let s=r.stepAudioCheck({...b,elapsedSeconds:4,systemLevel:0,micLevel:.5});
  assert.equal(s.systemSeen,false);assert.equal(s.micSeen,false);
  s=r.stepAudioCheck({...b,elapsedSeconds:7,systemLevel:.5,micLevel:0},s);
  assert(s.systemSeen);assert(!s.micSeen);
  s=r.stepAudioCheck({...b,elapsedSeconds:15,systemLevel:.5,micLevel:0},s);
  assert(!s.micSeen);
  s=r.stepAudioCheck({...b,elapsedSeconds:17,systemLevel:0,micLevel:.5},s);
  assert(s.micSeen);
  s=r.stepAudioCheck({...b,elapsedSeconds:21,systemLevel:.5,micLevel:.5},s);
  assert.equal(s.phase,'complete');
});
console.log(passed+'/13 assistant rules PASS');
