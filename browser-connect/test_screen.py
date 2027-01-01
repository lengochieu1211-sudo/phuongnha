from playwright.sync_api import sync_playwright,expect,TimeoutError as PlaywrightTimeoutError
import pathlib,threading,functools,http.server,socketserver,json,base64,os,time
root=pathlib.Path(__file__).parent;out=root/'screen-evidence';out.mkdir(exist_ok=True)
class Handler(http.server.SimpleHTTPRequestHandler):
 def log_message(self,*a):pass
srv=socketserver.TCPServer(('127.0.0.1',0),functools.partial(Handler,directory=str(root)))
threading.Thread(target=srv.serve_forever,daemon=True).start()
url=f'http://127.0.0.1:{srv.server_address[1]}/'
results=[];errors=[];external=[]
# CDP evaluates function declarations without relaxing application CSP (no unsafe-eval).
def wait_js(page, fn, timeout=15000):
 deadline=time.monotonic()+timeout/1000
 while time.monotonic()<deadline:
  if page.evaluate(fn):return
  page.wait_for_timeout(100)
 raise AssertionError('Timed out waiting for browser state: '+fn)
def check(name,fn):
 try: fn()
 except Exception:
  for label,page in [('sender',a),('viewer',c)]:
   print('DIAGNOSTIC',label,page.locator('#notice').inner_text(),page.locator('#sessionState').inner_text(),page.locator('#runtime').inner_text(),flush=True)
  print('DIAGNOSTIC capture calls',a.evaluate('window.testCaptureCalls'),'track',a.evaluate('window.testTrack?.readyState'), 'page errors',errors,flush=True)
  raise
 results.append(name);print('PASS',name,flush=True)
with sync_playwright() as p:
 b=p.chromium.launch(executable_path=os.environ.get('PLAYWRIGHT_CHROMIUM_EXECUTABLE'),headless=True)
 ca=b.new_context(viewport={'width':1024,'height':768},color_scheme='light')
 cb=b.new_context(viewport={'width':390,'height':844},color_scheme='dark')
 a=ca.new_page();c=cb.new_page()
 # Test-only synthetic moving screen. Production code always invokes browser getDisplayMedia on user click.
 a.add_init_script("""(() => {window.testCaptureCalls=0;window.testCaptureMode='normal';window.testTrack=null;window.testPending=null;
 function fixture(){const canvas=document.createElement('canvas');canvas.width=640;canvas.height=360;let k=0;const ctx=canvas.getContext('2d');
 function draw(){ctx.fillStyle='#075985';ctx.fillRect(0,0,640,360);ctx.fillStyle='#fff';ctx.font='bold 32px sans-serif';ctx.fillText('SysPulse Connect TEST',30,65);ctx.font='20px sans-serif';ctx.fillText('Khung hinh mo phong',30,105);ctx.fillStyle='#38bdf8';ctx.fillRect(30,160,Math.floor((++k%100)/100*530)+10,40);}
 draw();const timer=setInterval(draw,80);const stream=canvas.captureStream(12);const track=stream.getVideoTracks()[0];window.testTrack=track;window.testCanvasTimer=timer;return stream;}
 Object.defineProperty(navigator.mediaDevices,'getDisplayMedia',{configurable:true,value:()=>{window.testCaptureCalls++;if(window.testCaptureMode==='deny')return Promise.reject(new DOMException('fixture denial','NotAllowedError'));if(window.testCaptureMode==='pending')return new Promise(resolve=>{window.testPending=()=>resolve(fixture());});return Promise.resolve(fixture());}});
 window.testEnd=()=>{window.testTrack.stop();window.testTrack.dispatchEvent(new Event('ended'));clearInterval(window.testCanvasTimer);};
 })()""")
 for page in [a,c]:
  page.on('pageerror',lambda e:errors.append(str(e)))
  page.on('request',lambda r:external.append(r.url) if not r.url.startswith(url) else None)
  page.goto(url+'screen.html')
 def stop():
  for page in [a,c]:
   if page.locator('#stop').is_enabled():
    try:page.locator('#stop').click(timeout=1200)
    except PlaywrightTimeoutError:expect(page.locator('#offer')).to_be_enabled(timeout=5000)
  for page in [a,c]:expect(page.locator('#offer')).to_be_enabled(timeout=10000)
  a.evaluate('()=>{if(window.testCanvasTimer)clearInterval(window.testCanvasTimer);}')
 def pair(confirm_both=True):
  a.locator('#offer').click();expect(a.locator('#outgoing')).not_to_have_value('',timeout=18000)
  c.locator('#answer').click();c.locator('#incoming').fill(a.locator('#outgoing').input_value());c.locator('#apply').click();expect(c.locator('#outgoing')).not_to_have_value('',timeout=18000)
  a.locator('#incoming').fill(c.locator('#outgoing').input_value());a.locator('#apply').click()
  expect(a.locator('#fingerprint')).not_to_have_text('Chưa ghép',timeout=22000)
  expect(c.locator('#fingerprint')).to_have_text(a.locator('#fingerprint').inner_text())
  expect(a.locator('#share')).to_be_disabled();expect(c.locator('#preview')).to_be_hidden()
  a.locator('#match').check();a.locator('#confirm').click();expect(a.locator('#share')).to_be_disabled()
  if confirm_both:
   c.locator('#match').check();c.locator('#confirm').click();expect(a.locator('#share')).to_be_enabled(timeout=22000)
   expect(c.locator('#preview')).to_be_hidden()
 def stream():
  before=a.evaluate('window.testCaptureCalls');assert isinstance(before,int), 'Synthetic fixture did not initialize'
  pair();assert a.evaluate('window.testCaptureCalls')==before
  expect(c.locator('#share')).to_be_hidden()
  a.locator('#share').click();expect(a.locator('#sessionState')).to_contain_text('ĐANG CHIA SẺ')
  expect(c.locator('#preview')).to_be_visible(timeout=15000)
  wait_js(c,"()=>document.querySelector('#remoteVideo').readyState>=2 && document.querySelector('#remoteVideo').videoWidth>0",timeout=15000)
  assert a.evaluate('window.testCaptureCalls')==before+1
  assert c.evaluate("document.querySelector('#remoteVideo').srcObject.getAudioTracks().length")==0
  # Verify actual received frame pixel is the synthetic blue background, not just a connected state.
  wait_js(c,"""()=>{const v=document.querySelector('#remoteVideo');if(v.readyState<2)return false;const k=document.createElement('canvas');k.width=v.videoWidth;k.height=v.videoHeight;const x=k.getContext('2d');x.drawImage(v,0,0);const d=x.getImageData(10,10,1,1).data;return d[2]>d[0]+40 && d[1]>d[0]+20}""",timeout=10000)
  a.screenshot(path=str(out/'screen-sender-active.png'),full_page=True);c.screenshot(path=str(out/'screen-viewer-active.png'),full_page=True)
 check('No capture before bilateral consent; actual video over host-only WebRTC, no audio',stream)
 def end():
  a.locator('#stop').click();expect(c.locator('#preview')).to_be_hidden(timeout=10000);assert a.evaluate('window.testTrack.readyState')=='ended'
  assert c.evaluate("document.querySelector('#remoteVideo').srcObject===null")
 check('Sender stop terminates capture and viewer',end)
 stop()
 def deny():
  a.evaluate("window.testCaptureMode='deny'");pair();a.locator('#share').click();expect(a.locator('#runtime')).to_contain_text('Đã hủy');expect(c.locator('#preview')).to_be_hidden();expect(a.locator('#share')).to_be_enabled()
 check('Native picker denial stays unshared',deny);stop()
 def viewer_stop():
  a.evaluate("window.testCaptureMode='normal'");pair();a.locator('#share').click();expect(c.locator('#preview')).to_be_visible(timeout=15000)
  c.locator('#stop').click();expect(a.locator('#offer')).to_be_enabled(timeout=10000);assert a.evaluate('window.testTrack.readyState')=='ended'
 check('Viewer revoke stops sender track',viewer_stop);stop()
 def pending():
  a.evaluate("window.testCaptureMode='pending'");pair();a.locator('#share').click();expect(a.locator('#sessionState')).to_contain_text('Đang chọn');a.locator('#stop').click();a.evaluate('()=>{window.testPending()}');wait_js(a,"()=>window.testTrack?.readyState==='ended'");expect(c.locator('#preview')).to_be_hidden()
 check('Stop while picker pending; late stream stopped before use',pending);stop()
 def ended():
  a.evaluate("window.testCaptureMode='normal'");pair();a.locator('#share').click();expect(c.locator('#preview')).to_be_visible(timeout=15000);a.evaluate('()=>window.testEnd()');expect(c.locator('#preview')).to_be_hidden(timeout=10000);assert a.evaluate('window.testTrack.readyState')=='ended'
 check('Track ended closes session',ended);stop()
 def unmatched():
  before=a.evaluate('window.testCaptureCalls');pair(False);expect(a.locator('#share')).to_be_disabled();c.locator('#stop').click();expect(a.locator('#offer')).to_be_enabled(timeout=10000);assert a.evaluate('window.testCaptureCalls')==before
 check('No capture if peer never confirms',unmatched);stop()
 assert not errors,errors;assert not external,external
 results.append('zero external HTTP requests and JS page errors')
 (out/'results.json').write_text(json.dumps({'pass':results,'external':external,'errors':errors,'capture':'synthetic canvas only, actual WebRTC video, native OS picker not tested'},indent=2))
 print('ALL PASS',len(results),flush=True)
 b.close()
srv.shutdown()
