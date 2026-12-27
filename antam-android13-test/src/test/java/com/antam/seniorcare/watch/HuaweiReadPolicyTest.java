package com.antam.seniorcare.watch;
import org.junit.Test;
import static org.junit.Assert.*;
public class HuaweiReadPolicyTest {
 @Test public void filtersAbsentOldFutureAndNonFinite() {
   assertTrue(HuaweiReadPolicy.validPoint(80,50,100,72,300));
   assertFalse(HuaweiReadPolicy.validPoint(0,0,100,72,300));
   assertFalse(HuaweiReadPolicy.validPoint(49,50,100,72,300));
   assertFalse(HuaweiReadPolicy.validPoint(101,50,100,72,300));
   assertFalse(HuaweiReadPolicy.validPoint(80,50,100,Double.NaN,300));
   assertFalse(HuaweiReadPolicy.validPoint(80,50,100,0,300));
   assertFalse(HuaweiReadPolicy.validPoint(80,50,100,101,100));
 }
 @Test public void distinguishesActualZeroStepsFromAbsent() {
   assertTrue(HuaweiReadPolicy.validSteps(80,50,100,0));
   assertFalse(HuaweiReadPolicy.validSteps(0,0,100,0));
   assertFalse(HuaweiReadPolicy.validSteps(80,50,100,-1));
 }
 @Test public void acceptsOnlyExplicitApprovedReadScopes() {
    assertTrue(HuaweiReadPolicy.grantedReadScope("https://www.huawei.com/healthkit/heartrate.read",false));
    assertTrue(HuaweiReadPolicy.grantedReadScope("https://www.huawei.com/healthkit/step.read",false));
    assertFalse(HuaweiReadPolicy.grantedReadScope("https://www.huawei.com/healthkit/heartrate.write",true));
    assertFalse(HuaweiReadPolicy.grantedReadScope("https://www.huawei.com/healthkit/oxygensaturation.read",false));
    assertTrue(HuaweiReadPolicy.grantedReadScope("https://www.huawei.com/healthkit/oxygensaturation.read",true));
    assertFalse(HuaweiReadPolicy.grantedReadScope(null,true));
 }
 @Test public void selectsLatestActualSampleAndRejectsConflicts() {
    HuaweiReadPolicy.Latest x = new HuaweiReadPolicy.Latest();
    assertFalse(x.hasValue());
    x.offer(49,50,100,72,300); x.offer(101,50,100,75,300);
    assertFalse(x.hasValue());
    x.offer(80,50,100,75,300); x.offer(70,50,100,70,300); x.offer(80,50,100,75,300);
    assertTrue(x.hasValue()); assertEquals(80,x.time()); assertEquals(75,x.value(),0);
    x.offer(80,50,100,76,300); assertFalse(x.hasValue());
    x.offer(90,50,100,78,300); assertTrue(x.hasValue()); assertEquals(90,x.time());
 }
 @Test public void restrictedPermissionRequiresBoth() {
   assertFalse(HuaweiReadPolicy.canReadSpO2(false,true));
   assertFalse(HuaweiReadPolicy.canReadSpO2(true,false));
   assertTrue(HuaweiReadPolicy.canReadSpO2(true,true));
 }
}
