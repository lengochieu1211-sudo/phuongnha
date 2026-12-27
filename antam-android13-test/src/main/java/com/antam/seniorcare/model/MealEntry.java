package com.antam.seniorcare.model;

public class MealEntry {
    public long id;
    public long timestamp;
    public String mealType;      // "Sáng", "Trưa", "Tối", "Phụ"
    public String foodName;
    public int calories;
    public double carbsG;
    public double sugarG;
    public int sodiumMg;
    public double proteinG;
    public double fiberG;
    public int glycemicIndex;
    public boolean hasCaffeine;
    public String note;

    public MealEntry() {
        this.timestamp = System.currentTimeMillis();
    }
}
