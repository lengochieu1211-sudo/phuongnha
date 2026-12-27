import com.antam.seniorcare.watch.HealthConnectDiagnostics;
public final class HealthConnectDiagnosticsTests {
    private static int n;
    private static void check(boolean b) {if(!b) throw new AssertionError("failed case "+(n+1)); n++;}
    public static void main(String[] args) {
        HealthConnectDiagnostics x=new HealthConnectDiagnostics();
        check(x.successCount()==0 && !x.sourceSummary().contains("Huawei"));
        x.complete(0,true,"com.huawei.health"); check(x.successCount()==1 && x.sourceSummary().contains("Huawei Health; không xác nhận model"));
        x.complete(0,false,"Lỗi"); check(x.successCount()==1);
        x.complete(1,true,"com.bridge.app"); check(x.successCount()==2 && x.sourceSummary().contains("nhiều nguồn"));
        x.complete(2,false,"Chưa cấp quyền"); check(x.report().contains("Bước chân (hôm nay): Chưa cấp quyền"));
        x.complete(3,false,"Không có dữ liệu hợp lệ"); check(x.report().contains("Giấc ngủ (24h): Không có dữ liệu hợp lệ"));
        x.complete(4,true,""); check(x.report().contains("Huyết áp (7 ngày): Có dữ liệu — không rõ ứng dụng nguồn"));
        x.complete(5,false,"Lỗi Health Connect (1)");
        x.complete(6,true,"com.bridge.app, com.huawei.health"); check(x.successCount()==4 && x.report().contains("Huawei Health có dữ liệu tại: Nhịp tim (24h), Năng lượng (hôm nay)"));
        HealthConnectDiagnostics y=new HealthConnectDiagnostics(); y.complete(0,true,"com.huawei.health.clone"); check(y.report().contains("Chưa thấy bản ghi ghi bởi Huawei Health"));
        HealthConnectDiagnostics z=new HealthConnectDiagnostics(); z.complete(0,true,""); check(!z.sourceSummary().contains("Huawei"));
        z.complete(-1,true,"com.huawei.health");check(z.successCount()==1);
        System.out.println("HealthConnect diagnostics: "+n+"/"+n+" PASS");
    }
}
