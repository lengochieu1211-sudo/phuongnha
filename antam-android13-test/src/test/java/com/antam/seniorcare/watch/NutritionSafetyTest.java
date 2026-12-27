package com.antam.seniorcare.watch;
import com.antam.seniorcare.engine.NutritionAnalyzer;
import com.antam.seniorcare.model.*;
import org.junit.Test;
import java.util.Arrays;
import static org.junit.Assert.*;
public class NutritionSafetyTest {
 @Test public void missingProfileAndMealDataDoNotCrash() {
    NutritionAnalyzer.NutritionReport r = NutritionAnalyzer.analyze(null, -100, null, null);
    assertNotNull(r.summaryStatus); assertEquals(0,r.waterMl);
 }
 @Test public void malformedRowsExcludedAndFlagged() {
    MealEntry bad = new MealEntry(); bad.sugarG = Double.NaN; bad.calories = 900;
    MealEntry good = new MealEntry(); good.calories = 250; good.sodiumMg = 100;
    NutritionAnalyzer.NutritionReport r = NutritionAnalyzer.analyze(Arrays.asList(null,bad,good), 500, null, new UserProfile());
    assertEquals(250,r.totalCalories); assertEquals(100,r.totalSodiumMg);
    assertTrue(r.warnings.stream().anyMatch(v -> v.contains("chưa đủ dữ liệu hợp lệ")));
 }
}
