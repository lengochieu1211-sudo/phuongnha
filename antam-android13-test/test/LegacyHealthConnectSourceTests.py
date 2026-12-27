"""Static source/candidate invariants only; not AndroidX compile or device test."""
from pathlib import Path
from zipfile import ZipFile
import xml.etree.ElementTree as ET
import re, sys
root=Path(__file__).resolve().parent.parent
def read(p): return (root/p).read_text()
manifest=ET.parse(root/'src/main/AndroidManifest.xml').getroot()
ns='{http://schemas.android.com/apk/res/android}'
permissions={x.attrib[ns+'name'] for x in manifest.findall('uses-permission')}
bridge=read('src/main/kotlin/com/antam/seniorcare/watch/LegacyHealthConnectBridge.kt')
reader=read('src/main/java/com/antam/seniorcare/watch/HealthConnectReader.java')
settings=read('build.gradle.kts')
cases={
 'stable AndroidX 1.1.0': 'androidx.health.connect:connect-client:1.1.0' in settings,
 'actual legacy SDK status': 'HealthConnectClient.getSdkStatus' in bridge and 'SDK_UNAVAILABLE_PROVIDER_UPDATE_REQUIRED' in bridge,
 'actual legacy provider read': 'HealthConnectClient.getOrCreate' in bridge and bridge.count('client.readRecords(')==4 and bridge.count('client.aggregate(')==3,
 'all seven metrics': all(f'metric({i})' in bridge for i in range(7)),
 'permission gating': 'getGrantedPermissions()' in bridge and 'permission !in permissions' in bridge,
 'read-only scopes': all('WRITE_' not in x for x in permissions) and 'getReadPermission' in bridge,
 'no direct phone/SMS permissions': not any(x in permissions for x in ['android.permission.SEND_SMS','android.permission.CALL_PHONE','android.permission.READ_PHONE_STATE']),
 'legacy permission activity not exported': any(a.attrib.get(ns+'name','').endswith('LegacyHealthPermissionActivity') and a.attrib.get(ns+'exported')=='false' for a in manifest.findall('./application/activity')),
 'official permission contract': 'createRequestPermissionResultContract' in read('src/main/kotlin/com/antam/seniorcare/watch/LegacyHealthPermissionActivity.kt'),
 'native branch intact': 'Build.VERSION.SDK_INT >= 34) HealthConnectApi34Impl.syncLatest' in reader,
 'legacy foreground only': 'if (android.os.Build.VERSION.SDK_INT < 34) return' in read('src/main/java/com/antam/seniorcare/service/HealthMonitorService.java') and '!foregroundOwner' in reader,
 'timeout and cancel': 'withTimeout(5000L)' in bridge and 'attemptCancel.getAndSet(null)' in reader,
 'source origin metadata': 'metadata.dataOrigin.packageName' in bridge and 'a.dataOrigins' in bridge and 'results.sourceSummary()' in bridge,
 'no fabricated measurements or outbound transport': 'insertRecords(' not in bridge and 'https://' not in bridge.replace('https://play.google.com/store/apps/details?id=$PROVIDER',''),
 'Safe only selected': "return false;" in read("src/main/java/com/antam/seniorcare/alert/DirectSmsHelper.java") and "Intent.ACTION_DIAL" in read("src/main/java/com/antam/seniorcare/alert/DirectSmsHelper.java") and "import android.telephony" not in read("src/main/java/com/antam/seniorcare/alert/DirectSmsHelper.java"),
 'target/identity preserved': 'applicationId = "com.antam.seniorcare.safe.hcpublictest"' in settings and 'versionCode = 9' in settings and 'minSdk = 28' in settings and 'targetSdk = 34' in settings
}
if len(sys.argv)>1:
    with ZipFile(sys.argv[1]) as z:
        for name in ['src/main/java/com/antam/seniorcare/watch/HealthConnectApi34Impl.java','src/main/java/com/antam/seniorcare/watch/BleWatchManager.java']:
            cases['exact baseline unchanged '+name.split('/')[-1]]=(root/name).read_bytes()==z.read('SeniorCareWatch/'+name)
for name, ok in cases.items(): print(('PASS' if ok else 'FAIL')+' '+name)
assert all(cases.values())
print(f'{sum(cases.values())}/{len(cases)} static candidate checks PASS')
