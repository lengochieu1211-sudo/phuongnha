import com.antam.seniorcare.engine.HealthAnalyzer;
import com.antam.seniorcare.model.*;
import com.antam.seniorcare.data.CccdParser;
import com.antam.seniorcare.watch.HealthConnectReader;
public class AuditSafetyTests {
  static int n;
  static void check(boolean p,String name){if(!p)throw new AssertionError(name); System.out.println("PASS "+name);n++;}
  public static void main(String[] args){
    UserProfile p=new UserProfile();
    check(!p.autoSms&&!p.autoCall&&!p.autoEmail,"new install outbound disabled");
    check(p.preferredCallSim==0,"default system SIM");
    check(p.fullName.isEmpty()&&!p.hasHypertension,"no fictitious patient");
    HealthReading r=new HealthReading();
    check(!HealthAnalyzer.analyze(r,p).hasAcuteMeasurements && HealthAnalyzer.analyze(r,p).wellnessScore==-1,"no data not healthy score");
    r.source="Dữ liệu mẫu (chờ đồng bộ đồng hồ)";r.heartRate=74;r.spo2=97;
    check(!HealthAnalyzer.analyze(r,p).hasAcuteMeasurements,"demo records excluded");
    long now=System.currentTimeMillis();
    r.source="Health Connect";r.timestamp=now;r.heartRate=145;r.spo2=98;r.heartRateMeasuredAt=now-600000;r.spo2MeasuredAt=now;
    HealthReading fresh=HealthConnectReader.freshAlertReading(r,now);
    check(fresh!=null&&fresh.heartRate==0&&fresh.spo2==98,"old HR cannot trigger immediate alarm");
    check(HealthAnalyzer.analyze(fresh,p).overallLevel==HealthAnalysisResult.Level.NORMAL,"fresh only");
    r.spo2MeasuredAt=now+10000;
    check(HealthConnectReader.freshAlertReading(r,now)==null,"future measurement rejected");
    r.timestamp=now-24*3600000L;r.source="Manual";
    check(!HealthAnalyzer.analyze(r,p).hasAcuteMeasurements,"yesterday not current status");
    check(CccdParser.parse("000000000000||TEST A|31021958|Nam|Dia chi gia|10052021")==null,"invalid CCCD calendar date rejected");
    System.out.println(n+" AUDIT SAFETY TESTS PASSED");
  }
}
