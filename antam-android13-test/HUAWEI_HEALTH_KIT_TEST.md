# Huawei Health Kit – optional foreground read-only TEST

Base: public Android13 source branch antam/android13-hc-test-20261227 at commit
10826020848b68755904c3b4c5012c1080ddcff5. Do not upload to main or publish
registered builds publicly. Standard `assembleDebug` and Health Connect/BLE stay independent.
The optional Huawei variant is a separate package:
`com.antam.seniorcare.safe.hcpublictest.huawei`.

## Compile-only (no credentials, cannot authenticate)
```sh
gradle -PhuaweiHealthKit=true assembleHuaweiDebug
```
Dependency locks/verification must be generated and independently reviewed for the
optional variant (do not relax existing verification). SDK official Android basic
artifact `com.huawei.hms:health:6.11.0.300`.
Direct Maven AAR SHA-256:
279b462125b8ef15a6457f1928a4f6105ab46a384a3fb70cffe5d60954c3efc2.
POM SHA-256:
ed1e942d52f14df488d3ceb5fb16fcb5195e9b9c6b97d16a3b46c1f3d9c44187.
Official account SDK transitively requested: hwid 6.4.0.301, AAR SHA256
46a5740d3c810bbc7417a7bc1eb8e94fe787decd2e7ec98e22f866a1f2acc48a.

## Registered private build
After Huawei developer approval, register the exact Android application ID above,
add SHA-256 certificate fingerprint for a stable, privately controlled signing key,
and request/obtain Health Kit read scopes. Confirm the account's country/region
supports this product and HMS Core/Huawei Health work on the phone.
Supply only to a private trusted build environment:
ANTAM_HUAWEI_APP_ID (numeric), ANTAM_HUAWEI_KEYSTORE (file path),
ANTAM_HUAWEI_STORE_PASSWORD, ANTAM_HUAWEI_KEY_ALIAS, ANTAM_HUAWEI_KEY_PASSWORD.
Never put these environment values or a signing key on a public repository.
If real App ID is supplied, all stable signing settings are mandatory.
Do not use ephemeral debug signing with the registered app.
If the official console provides configuration files, keep them private and apply
only as required by the registered SDK application, not the public source.
Read-only scopes: basic heart rate and step count. SpO₂ is off by default; after
Huawei explicitly approves that scope, build privately with
`-PhuaweiSpo2Approved=true` and the registered configuration.

## Test checklist (requires a real Android 13 phone after approval)
1. Sync Watch Fit 4 Pro with Huawei Health; update HMS Core/Health; verify device pairing.
2. Open An Tâm → Đồng hồ → Huawei Health Kit → Cấp quyền Huawei Health.
3. Allow none/one/both. No accepted scope = Read disabled; partial only queries
   accepted scope. Enter Read; SDK link must be confirmed before any metric read.
4. Verify latest returned samples have actual provider time within last 24h;
   missing/stale/future/conflicting data must not become a number. Verify actual
   zero steps is distinct from absence, no double sum of aggregates.
5. Confirm no background polling, alarm routing, history/storage or messages;
   leaving screen resets grants and values, no stale callback may update closed UI.
6. Check account revocation, declined link, HMS unavailable, API errors, timeout,
   rotation/back while reading, reinstall, airplane mode, and scope approval.
7. Compare with Huawei Health manually; provider origin is not proof of Fit 4 Pro.
No actual phone, Huawei account, approval, or health records were accessed during
source preparation. No real-device proof or APK release.

## Official source references
- SDK integration: https://developer.huawei.com/consumer/en/doc/hmscore-guides/integrating-sdk-0000001050069724/
- Permissions: https://developer.huawei.com/consumer/en/doc/hmscore-guides/add-permissions-0000001050069726/
- Data controller: https://developer.huawei.com/consumer/en/doc/HMSCore-References/datacontroller-0000001050089472
- Scopes: https://developer.huawei.com/consumer/en/doc/HMSCore-References/scopes-0000001050092713/
- Value methods and generic signatures additionally verified from vendor AAR class tables.
