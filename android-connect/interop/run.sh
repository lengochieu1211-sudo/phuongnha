#!/usr/bin/env bash
set -euo pipefail
ROOT="$(pwd)"
PKG=com.hnl.syspulse.connect.test
RUNNER="$PKG.test/androidx.test.runner.AndroidJUnitRunner"
CLASS=com.hnl.syspulse.connect.ConnectInstrumentedTest
mkdir -p evidence
dotnet build interop/Fixture.csproj -c Release
adb install -r app/build/outputs/apk/debug/app-debug.apk
adb install -r app/build/outputs/apk/androidTest/debug/app-debug-androidTest.apk
adb shell am instrument -w -e class "$CLASS#protocolValidation,$CLASS#actualAndroidTlsLoopback,$CLASS#actualNativeUi" "$RUNNER" | tee evidence/android-tests.log
grep -q 'OK (3 tests)' evidence/android-tests.log
# host-only emulator routes; no external service needed for either transfer.
dotnet run --no-build -c Release --project interop/Fixture.csproj -- receive "$ROOT/host-ticket.txt" "$ROOT/received.bin" > evidence/pc-receive.log 2>&1 &
pid=$!
for n in $(seq 1 100); do test -s host-ticket.txt && break; sleep 0.2; done
test -s host-ticket.txt
adb shell am instrument -w -e class "$CLASS#androidToDesktop" -e ticket "$(cat host-ticket.txt)" "$RUNNER" | tee evidence/android-to-pc.log
grep -q 'OK (1 test)' evidence/android-to-pc.log
wait "$pid"
grep -q 'verified bytes PASS' evidence/pc-receive.log
adb shell am instrument -w -e class "$CLASS#desktopToAndroid" -e interopReceive yes "$RUNNER" > evidence/pc-to-android.log 2>&1 &
pid=$!
for n in $(seq 1 150); do adb shell run-as "$PKG" cat files/interop-ticket.txt > android-ticket.txt 2>/dev/null || true; test -s android-ticket.txt && break; sleep 0.2; done
test -s android-ticket.txt
PORT=$(python - <<'PY'
import json,base64
print(json.loads(base64.b64decode(open('android-ticket.txt').read().strip()[4:]))['Port'])
PY
)
HOST=$(adb forward tcp:0 tcp:"$PORT")
dotnet run --no-build -c Release --project interop/Fixture.csproj -- send "$ROOT/android-ticket.txt" "$ROOT/fixture.bin" "$HOST" | tee evidence/pc-send.log
wait "$pid"
adb forward --remove tcp:"$HOST"
grep -q 'OK (1 test)' evidence/pc-to-android.log
grep -q 'verified acknowledgment PASS' evidence/pc-send.log
rm -f host-ticket.txt android-ticket.txt received.bin fixture.bin
adb shell am start -n "$PKG/com.hnl.syspulse.connect.MainActivity"
sleep 2
adb shell cmd uimode night no
adb shell am force-stop "$PKG"; adb shell am start -n "$PKG/com.hnl.syspulse.connect.MainActivity"; sleep 2
adb exec-out screencap -p > evidence/connect-light.png
tap_send_tab(){
  adb shell uiautomator dump /sdcard/syspulse-ui.xml >/dev/null
  adb pull /sdcard/syspulse-ui.xml "$ROOT/syspulse-ui.xml" >/dev/null
  read -r X Y < <(python - <<'PY2'
import xml.etree.ElementTree as ET,re
for n in ET.parse('syspulse-ui.xml').iter('node'):
 if n.get('text')=='Gửi file' and n.get('clickable')=='true':
  a,b,c,d=map(int,re.findall(r'\d+',n.get('bounds')))
  print((a+c)//2,(b+d)//2);break
else: raise SystemExit('Send tab not found')
PY2
  )
  adb shell input tap "$X" "$Y";sleep 1
}
tap_send_tab
adb exec-out screencap -p > evidence/connect-light-send.png
adb shell cmd uimode night yes
adb shell am force-stop "$PKG"; adb shell am start -n "$PKG/com.hnl.syspulse.connect.MainActivity"; sleep 2
adb exec-out screencap -p > evidence/connect-dark.png
tap_send_tab
adb exec-out screencap -p > evidence/connect-dark-send.png
adb shell am force-stop "$PKG"
