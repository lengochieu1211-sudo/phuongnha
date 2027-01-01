from playwright.sync_api import sync_playwright,expect
import pathlib,threading,functools,http.server,socketserver,hashlib,tempfile,json,base64,time,os
root=pathlib.Path(__file__).parent
out=root/'evidence';out.mkdir(exist_ok=True)
class Handler(http.server.SimpleHTTPRequestHandler):
 def log_message(self,*a): pass
srv=socketserver.TCPServer(('127.0.0.1',0),functools.partial(Handler,directory=str(root)))
threading.Thread(target=srv.serve_forever,daemon=True).start()
url=f'http://127.0.0.1:{srv.server_address[1]}/'
results=[]; errors=[]; external=[]
def check(name,fn):
 fn();results.append(name);print('PASS',name,flush=True)
with sync_playwright() as p:
 b=p.chromium.launch(executable_path=os.environ.get('PLAYWRIGHT_CHROMIUM_EXECUTABLE'),headless=True)
 ca=b.new_context(viewport={'width':390,'height':844},color_scheme='light',accept_downloads=True)
 cb=b.new_context(viewport={'width':390,'height':844},color_scheme='dark',accept_downloads=True)
 a=ca.new_page();c=cb.new_page()
 for page in [a,c]:
  page.on('pageerror',lambda e: errors.append(str(e)))
  page.on('request',lambda r: external.append(r.url) if not r.url.startswith(url) else None)
  page.goto(url)
 def pair():
  a.locator('#offer').click();expect(a.locator('#outgoing')).not_to_have_value('',timeout=22000)
  offer=a.locator('#outgoing').input_value()
  c.locator('#answer').click();c.locator('#incoming').fill(offer);c.locator('#apply').click()
  expect(c.locator('#outgoing')).not_to_have_value('',timeout=22000)
  a.locator('#incoming').fill(c.locator('#outgoing').input_value());a.locator('#apply').click()
  expect(a.locator('#fingerprint')).not_to_have_text('Chưa ghép',timeout=22000)
  expect(c.locator('#fingerprint')).to_have_text(a.locator('#fingerprint').inner_text())
  expect(a.locator('#send')).to_be_disabled();expect(c.locator('#send')).to_be_disabled()
  a.locator('#match').check();a.locator('#confirm').click()
  expect(a.locator('#send')).to_be_disabled();expect(c.locator('#send')).to_be_disabled()
  c.locator('#match').check();c.locator('#confirm').click()
  expect(a.locator('#send')).to_be_enabled(timeout=22000);expect(c.locator('#send')).to_be_enabled(timeout=22000)
 def stop():
  for page in [a,c]:
   if page.locator('#stop').is_enabled():page.locator('#stop').click()
  for page in [a,c]:expect(page.locator('#offer')).to_be_enabled()
 check('initial secure context and no early send',lambda: (expect(a.locator('#send')).to_be_disabled(),expect(c.locator('#send')).to_be_disabled()))
 check('real WebRTC direct host-only pairing with bilateral verification',pair)
 a.screenshot(path=str(out/'web-light-paired.png'),full_page=True);c.screenshot(path=str(out/'web-dark-paired.png'),full_page=True)
 def transfer(sender,receiver,raw,name):
  sender.locator('#file').set_input_files({'name':name,'mimeType':'application/octet-stream','buffer':raw})
  sender.locator('#send').click();expect(receiver.locator('#receive-panel')).to_be_visible(timeout=15000)
  expect(receiver.locator('#download')).to_be_disabled()
  receiver.locator('#accept').click()
  expect(receiver.locator('#download')).to_be_enabled(timeout=20000)
  expect(sender.locator('#file-status')).to_contain_text('xác minh đúng SHA-256',timeout=20000)
  with receiver.expect_download() as d:receiver.locator('#download').click()
  data=pathlib.Path(d.value.path()).read_bytes()
  assert data==raw and hashlib.sha256(data).digest()==hashlib.sha256(raw).digest()
 check('file A to B: explicit approval, SHA and exact download',lambda:transfer(a,c,b'\x00ABC '*25000,'fixture.bin'))
 stop();pair()
 check('file B to A: exact downloaded bytes',lambda:transfer(c,a,b'Vietnamese text\n'*2000,'fixture2.txt'))
 stop();pair()
 def reject():
  a.locator('#file').set_input_files({'name':'deny.bin','mimeType':'application/octet-stream','buffer':b'deny'})
  a.locator('#send').click();expect(c.locator('#receive-panel')).to_be_visible();c.locator('#decline').click()
  expect(a.locator('#notice')).to_contain_text('từ chối');expect(c.locator('#download')).to_be_disabled()
 check('receiver declines without transfer',reject)
 stop();pair()
 def oversized():
  a.locator('#file').set_input_files({'name':'huge.bin','mimeType':'application/octet-stream','buffer':bytes(32*1024*1024+1)})
  a.locator('#send').click();expect(a.locator('#file-status')).to_contain_text('tối đa 32 MiB');expect(c.locator('#receive-panel')).to_be_hidden()
 check('oversized file rejected before offer',oversized)
 stop()
 def bad_code():
  a.locator('#offer').click();expect(a.locator('#outgoing')).not_to_have_value('',timeout=22000)
  raw=a.locator('#outgoing').input_value();data=json.loads(base64.b64decode(raw[5:]))
  data['sdp']=data['sdp'].replace(' typ host',' typ relay')
  c.locator('#answer').click();c.locator('#incoming').fill('SPW1:'+base64.b64encode(json.dumps(data).encode()).decode());c.locator('#apply').click()
  expect(c.locator('#notice')).to_contain_text('relay');expect(c.locator('#send')).to_be_disabled()
 check('SDP relay candidate rejected',bad_code)
 stop()
 assert not errors,errors
 assert not external,external
 results.append('zero external network requests / JS page errors')
 (out/'results.json').write_text(json.dumps({'pass':results,'external':external,'errors':errors},indent=2))
 print('ALL PASS',len(results),flush=True)
 b.close()
srv.shutdown()
