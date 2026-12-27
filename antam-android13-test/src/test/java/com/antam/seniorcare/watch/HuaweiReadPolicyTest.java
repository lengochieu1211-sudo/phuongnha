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
 @Test public void restrictedPermissionRequiresBoth() {
   assertFalse(HuaweiReadPolicy.canReadSpO2(false,true));
   assertFalse(HuaweiReadPolicy.canReadSpO2(true,false));
   assertTrue(HuaweiReadPolicy.canReadSpO2(true,true));
 }
}
