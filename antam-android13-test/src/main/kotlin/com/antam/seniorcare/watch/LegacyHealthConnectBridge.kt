package com.antam.seniorcare.watch

import android.app.Activity
import android.content.Context
import android.content.Intent
import android.net.Uri
import androidx.health.connect.client.HealthConnectClient
import androidx.health.connect.client.permission.HealthPermission
import androidx.health.connect.client.records.*
import androidx.health.connect.client.records.Record
import androidx.health.connect.client.request.AggregateRequest
import androidx.health.connect.client.request.ReadRecordsRequest
import androidx.health.connect.client.time.TimeRangeFilter
import com.antam.seniorcare.model.HealthReading
import kotlinx.coroutines.*
import java.time.Duration
import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId
import kotlin.math.roundToInt
import kotlin.reflect.KClass

/**
 * Android 9–13 provider adapter. Health Connect IPC is local and foreground-only
 * in this TEST. Origin is the writer package, never inferred device model.
 */
object LegacyHealthConnectBridge {
    const val PROVIDER = "com.google.android.apps.healthdata"
    private val recordTypes: List<KClass<out Record>> = listOf(
        HeartRateRecord::class, OxygenSaturationRecord::class, StepsRecord::class,
        SleepSessionRecord::class, BloodPressureRecord::class,
        RespiratoryRateRecord::class, TotalCaloriesBurnedRecord::class
    )
    val readPermissions: Set<String> get() = recordTypes.map { HealthPermission.getReadPermission(it) }.toSet()
    @JvmStatic fun sdkStatus(context: Context): Int =
        runCatching { HealthConnectClient.getSdkStatus(context, PROVIDER) }
            .getOrDefault(HealthConnectClient.SDK_UNAVAILABLE)

    @JvmStatic fun available(context: Context): Boolean =
        sdkStatus(context) == HealthConnectClient.SDK_AVAILABLE

    @JvmStatic fun statusMessage(context: Context): String = when (sdkStatus(context)) {
        HealthConnectClient.SDK_AVAILABLE -> "Có Health Connect. Cần cấp quyền đọc và có bản ghi thực tế."
        HealthConnectClient.SDK_UNAVAILABLE_PROVIDER_UPDATE_REQUIRED -> "Chưa có Health Connect phù hợp. Cài hoặc cập nhật từ Google Play."
        else -> "Health Connect chưa được hỗ trợ trên thiết bị/hồ sơ hiện tại."
    }

    @JvmStatic fun showPermissions(activity: Activity) {
        when (sdkStatus(activity)) {
            HealthConnectClient.SDK_AVAILABLE -> activity.startActivity(Intent(activity, LegacyHealthPermissionActivity::class.java))
            HealthConnectClient.SDK_UNAVAILABLE_PROVIDER_UPDATE_REQUIRED -> android.app.AlertDialog.Builder(activity)
                .setTitle("Cài hoặc cập nhật Health Connect")
                .setMessage("Mở Google Play để cài Health Connect của Google. Sau đó trở lại An Tâm và bấm cấp quyền.")
                .setNegativeButton("Hủy", null)
                .setPositiveButton("Google Play") { _, _ ->
                    try {
                        activity.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse("market://details?id=$PROVIDER")).setPackage("com.android.vending"))
                    } catch (_: Exception) {
                        try { activity.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse("https://play.google.com/store/apps/details?id=$PROVIDER"))) }
                        catch (_: Exception) { android.widget.Toast.makeText(activity, "Không mở được Google Play", android.widget.Toast.LENGTH_LONG).show() }
                    }
                }.show()
            else -> android.widget.Toast.makeText(activity, statusMessage(activity), android.widget.Toast.LENGTH_LONG).show()
        }
    }

    @JvmStatic fun syncLatest(context: Context, callback: HealthConnectReader.Callback): Runnable {
        val job = SupervisorJob()
        val scope = CoroutineScope(Dispatchers.IO + job)
        scope.launch {
            try {
                if (!available(context)) {
                    callback.onError(statusMessage(context)); return@launch
                }
                val client = HealthConnectClient.getOrCreate(context, PROVIDER)
                val permissions = withTimeout(5000L) { client.permissionController.getGrantedPermissions() }
                val now = Instant.now()
                val start24 = now.minus(Duration.ofHours(24))
                val start7 = now.minus(Duration.ofDays(7))
                val startDay = LocalDate.now().atStartOfDay(ZoneId.systemDefault()).toInstant()
                    .let { if (it.isBefore(now)) it else now.minusMillis(1) }
                val range24 = TimeRangeFilter.between(start24, now)
                val range7 = TimeRangeFilter.between(start7, now)
                val today = TimeRangeFilter.between(startDay, now)
                val reading = HealthReading()
                val results = HealthConnectDiagnostics()
                suspend fun metric(idx: Int, block: suspend () -> String?) {
                    val permission = HealthPermission.getReadPermission(recordTypes[idx])
                    if (permission !in permissions) {
                        results.complete(idx,false,"Chưa cấp quyền"); return
                    }
                    try {
                        val origin = withTimeout(5000L) { block() }
                        results.complete(idx, origin != null, origin ?: "Không có dữ liệu hợp lệ trong khoảng đọc")
                    } catch (e: TimeoutCancellationException) {
                        // A per-metric timeout is not a whole-attempt cancel.
                        currentCoroutineContext().ensureActive()
                        results.complete(idx,false,"Hết thời gian chờ")
                    } catch (e: CancellationException) { throw e }
                    catch (_: SecurityException) { results.complete(idx,false,"Quyền bị thu hồi hoặc ứng dụng không ở tiền cảnh") }
                    catch (_: Exception) { results.complete(idx,false,"Không đọc được chỉ số từ Health Connect") }
                }
                fun origin(r: Record) = r.metadata.dataOrigin.packageName
                fun validTime(t: Instant, start: Instant) = !t.isBefore(start) && !t.isAfter(now)
                metric(0) {
                    val raw = client.readRecords(ReadRecordsRequest(HeartRateRecord::class, range24, ascendingOrder=false, pageSize=50)).records
                    val latest = raw.flatMap { r -> r.samples.map { s -> r to s } }
                        .filter { (_, s) -> validTime(s.time,start24) && s.beatsPerMinute in 1..Int.MAX_VALUE.toLong() }
                        .maxByOrNull { (_, s) -> s.time }
                    if (latest == null) null else {
                        reading.heartRate = latest.second.beatsPerMinute.toInt()
                        reading.heartRateMeasuredAt = latest.second.time.toEpochMilli()
                        origin(latest.first)
                    }
                }
                metric(1) {
                    val r = client.readRecords(ReadRecordsRequest(OxygenSaturationRecord::class, range24, ascendingOrder=false,pageSize=20)).records
                        .filter { validTime(it.time,start24) && it.percentage.value.isFinite() && it.percentage.value > 0.0 && it.percentage.value <= 100.0 }.maxByOrNull { it.time }
                    if (r == null) null else {
                        reading.spo2 = r.percentage.value.roundToInt(); reading.spo2MeasuredAt = r.time.toEpochMilli(); origin(r)
                    }
                }
                metric(2) {
                    val a = client.aggregate(AggregateRequest(setOf(StepsRecord.COUNT_TOTAL),today))
                    val n = a[StepsRecord.COUNT_TOTAL]
                    if(n == null || n < 0) null else { reading.steps=n.coerceAtMost(Int.MAX_VALUE.toLong()).toInt(); a.dataOrigins.map { it.packageName }.toSortedSet().joinToString(", ") }
                }
                metric(3) {
                    val a = client.aggregate(AggregateRequest(setOf(SleepSessionRecord.SLEEP_DURATION_TOTAL),range24))
                    val ms = a[SleepSessionRecord.SLEEP_DURATION_TOTAL]?.toMillis()
                    if(ms==null || ms<=0) null else { reading.sleepHours=(ms/360000.0).roundToInt()/10.0; a.dataOrigins.map { it.packageName }.toSortedSet().joinToString(", ") }
                }
                metric(4) {
                    val r=client.readRecords(ReadRecordsRequest(BloodPressureRecord::class,range7,ascendingOrder=false,pageSize=10)).records
                        .filter { validTime(it.time,start7) && it.systolic.inMillimetersOfMercury.isFinite() && it.diastolic.inMillimetersOfMercury.isFinite()
                           && it.systolic.inMillimetersOfMercury>0 && it.diastolic.inMillimetersOfMercury>0 }.maxByOrNull { it.time }
                    if(r==null) null else { reading.systolicBp=r.systolic.inMillimetersOfMercury.roundToInt();reading.diastolicBp=r.diastolic.inMillimetersOfMercury.roundToInt();reading.bloodPressureMeasuredAt=r.time.toEpochMilli();origin(r) }
                }
                metric(5) {
                    val r=client.readRecords(ReadRecordsRequest(RespiratoryRateRecord::class,range24,ascendingOrder=false,pageSize=10)).records
                        .filter { validTime(it.time,start24) && it.rate.isFinite() && it.rate>0 }.maxByOrNull { it.time }
                    if(r==null) null else { reading.respiratoryRate=r.rate.roundToInt();origin(r) }
                }
                metric(6) {
                    val a=client.aggregate(AggregateRequest(setOf(TotalCaloriesBurnedRecord.ENERGY_TOTAL),today))
                    val kcal=a[TotalCaloriesBurnedRecord.ENERGY_TOTAL]?.inKilocalories
                    if(kcal==null || !kcal.isFinite() || kcal<0) null else { reading.caloriesBurned=kcal.roundToInt();a.dataOrigins.map { it.packageName }.toSortedSet().joinToString(", ") }
                }
                fun note(label:String, time:Long):String=if(time<=0) "" else " • $label "+java.text.SimpleDateFormat("HH:mm dd/MM",java.util.Locale.getDefault()).format(java.util.Date(time))
                reading.source=results.sourceSummary()+note("Tim",reading.heartRateMeasuredAt)+note("SpO2",reading.spo2MeasuredAt)+note("HA",reading.bloodPressureMeasuredAt)
                currentCoroutineContext().ensureActive()
                callback.onSuccess(reading,results.successCount(),results.report())
            } catch (_: TimeoutCancellationException) { callback.onError("Health Connect chưa phản hồi; hãy thử lại.") }
              catch (e: CancellationException) { throw e }
              catch (_: SecurityException) { callback.onError("Không có quyền truy cập Health Connect.") }
              catch (_: Exception) { callback.onError("Không thể đọc Health Connect; kiểm tra quyền và ứng dụng.") }
            finally { job.cancel() }
        }
        return Runnable { job.cancel() }
    }
}
