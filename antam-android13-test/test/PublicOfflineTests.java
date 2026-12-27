import org.junit.Test;
public final class PublicOfflineTests {
    @Test public void core() { CoreLogicTests.main(new String[0]); }
    @Test public void messaging() { MessagingSafetyTests.main(new String[0]); }
    @Test public void auditSafety() { AuditSafetyTests.main(new String[0]); }
    @Test public void bleAdvertisement() { BleAdvertisementTests.main(new String[0]); }
    @Test public void healthConnectDiagnostics() { HealthConnectDiagnosticsTests.main(new String[0]); }
}
