package com.antam.seniorcare.watch

import android.os.Bundle
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.health.connect.client.PermissionController

/** Internal foreground activity used only after the user opens permission control. */
class LegacyHealthPermissionActivity : ComponentActivity() {
    private val request = registerForActivityResult(
        PermissionController.createRequestPermissionResultContract(LegacyHealthConnectBridge.PROVIDER)
    ) { granted ->
        Toast.makeText(this,
            "Đã cấp ${granted.intersect(LegacyHealthConnectBridge.readPermissions).size}/${LegacyHealthConnectBridge.readPermissions.size} quyền đọc. Có thể đồng bộ những chỉ số đã cấp.",
            Toast.LENGTH_LONG).show()
        finish()
    }
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if (!LegacyHealthConnectBridge.available(this)) {
            Toast.makeText(this, LegacyHealthConnectBridge.statusMessage(this), Toast.LENGTH_LONG).show()
            finish();return
        }
        if (savedInstanceState == null) {
            try { request.launch(LegacyHealthConnectBridge.readPermissions) }
            catch (_: Exception) {
                Toast.makeText(this, "Không mở được quyền Health Connect", Toast.LENGTH_LONG).show();finish()
            }
        }
    }
}
