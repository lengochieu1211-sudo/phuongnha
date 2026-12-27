package com.antam.seniorcare.model;

public class FoodItem {
    public final String name;
    public final String category;      // "Bữa sáng", "Cơm & Món chính", "Canh & Rau", "Trái cây & Sữa", "Đồ uống"
    public final String servingDesc;   // e.g. "1 tô vừa", "1 chén"
    public final int calories;         // kcal
    public final double carbsG;        // grams
    public final double sugarG;        // grams
    public final int sodiumMg;         // mg salt/sodium
    public final double proteinG;      // grams
    public final double fiberG;        // grams
    public final int glycemicIndex;    // GI: <55 low, 55-69 med, >=70 high
    public final boolean hasCaffeine;

    public FoodItem(String name, String category, String servingDesc, int calories,
                    double carbsG, double sugarG, int sodiumMg, double proteinG,
                    double fiberG, int glycemicIndex, boolean hasCaffeine) {
        this.name = name;
        this.category = category;
        this.servingDesc = servingDesc;
        this.calories = calories;
        this.carbsG = carbsG;
        this.sugarG = sugarG;
        this.sodiumMg = sodiumMg;
        this.proteinG = proteinG;
        this.fiberG = fiberG;
        this.glycemicIndex = glycemicIndex;
        this.hasCaffeine = hasCaffeine;
    }

    @Override
    public String toString() {
        return name + " (" + servingDesc + " - " + calories + " kcal)";
    }
}
