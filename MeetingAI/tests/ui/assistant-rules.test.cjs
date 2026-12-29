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
console.log(passed+'/10 assistant rules PASS');
