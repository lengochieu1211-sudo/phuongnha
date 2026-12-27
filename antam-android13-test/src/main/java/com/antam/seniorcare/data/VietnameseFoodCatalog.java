package com.antam.seniorcare.data;

import com.antam.seniorcare.model.FoodItem;
import java.util.ArrayList;
import java.util.List;

/**
 * Curated Vietnamese nutritional database focused on meals commonly eaten by older adults.
 * Sodium (mg), sugar (g), carbs (g), fiber (g), GI, and caffeine are estimated per typical serving.
 */
public class VietnameseFoodCatalog {
    private static final List<FoodItem> ITEMS = new ArrayList<>();

    static {
        // Bữa sáng
        ITEMS.add(new FoodItem("Cháo yến mạch thịt bằm", "Bữa sáng", "1 tô vừa", 260, 36, 2.0, 380, 14, 5.5, 48, false));
        ITEMS.add(new FoodItem("Cháo cá lóc rau đắng", "Bữa sáng", "1 tô vừa", 290, 38, 1.5, 520, 22, 3.0, 58, false));
        ITEMS.add(new FoodItem("Phở bò tái (ít nước béo)", "Bữa sáng", "1 tô vừa", 430, 56, 3.5, 1180, 26, 2.2, 65, false));
        ITEMS.add(new FoodItem("Phở gà ta", "Bữa sáng", "1 tô vừa", 390, 52, 2.5, 980, 24, 2.0, 62, false));
        ITEMS.add(new FoodItem("Bún riêu cua", "Bữa sáng", "1 tô vừa", 410, 54, 4.0, 1250, 21, 3.5, 62, false));
        ITEMS.add(new FoodItem("Bún bò Huế", "Bữa sáng", "1 tô vừa", 520, 60, 4.5, 1480, 28, 2.5, 66, false));
        ITEMS.add(new FoodItem("Bánh mì trứng ốp la", "Bữa sáng", "1 ổ vừa", 360, 42, 4.0, 620, 15, 2.5, 72, false));
        ITEMS.add(new FoodItem("Xôi xéo đậu xanh", "Bữa sáng", "1 gói nhỏ", 380, 62, 3.0, 420, 10, 3.8, 78, false));
        ITEMS.add(new FoodItem("Khoai lang luộc", "Bữa sáng", "1 củ vừa (150g)", 140, 32, 6.0, 45, 2.5, 4.5, 44, false));
        ITEMS.add(new FoodItem("Bánh cuốn nhân thịt", "Bữa sáng", "1 đĩa vừa", 310, 46, 3.0, 760, 13, 1.5, 68, false));

        // Cơm & Món chính
        ITEMS.add(new FoodItem("Cơm gạo lứt", "Cơm & Món chính", "1 chén (150g)", 165, 35, 0.5, 10, 4.0, 3.5, 50, false));
        ITEMS.add(new FoodItem("Cơm trắng", "Cơm & Món chính", "1 chén (150g)", 200, 44, 0.3, 5, 4.2, 0.6, 73, false));
        ITEMS.add(new FoodItem("Cá hồi / cá thu hấp gừng", "Cơm & Món chính", "1 khúc (120g)", 220, 1, 0.0, 260, 26, 0.2, 0, false));
        ITEMS.add(new FoodItem("Cá kho tộ (kho mặn)", "Cơm & Món chính", "1 khúc vừa", 240, 6, 4.5, 980, 22, 0.2, 15, false));
        ITEMS.add(new FoodItem("Ức gà luộc / hấp lá chanh", "Cơm & Món chính", "100g", 165, 0, 0.0, 220, 31, 0.0, 0, false));
        ITEMS.add(new FoodItem("Thịt kho tàu (trứng + ba chỉ)", "Cơm & Món chính", "1 chén nhỏ", 360, 8, 6.5, 890, 20, 0.0, 20, false));
        ITEMS.add(new FoodItem("Đậu phụ sốt cà chua (nhạt)", "Cơm & Món chính", "1 đĩa nhỏ", 170, 9, 3.0, 340, 13, 2.5, 22, false));
        ITEMS.add(new FoodItem("Trứng gà luộc", "Cơm & Món chính", "1 quả", 75, 0.6, 0.5, 70, 6.5, 0.0, 0, false));
        ITEMS.add(new FoodItem("Tôm hấp sả", "Cơm & Món chính", "100g", 110, 1, 0.0, 290, 23, 0.0, 0, false));
        ITEMS.add(new FoodItem("Mì gói ăn liền", "Cơm & Món chính", "1 gói", 380, 54, 4.0, 1650, 8, 1.8, 76, false));
        ITEMS.add(new FoodItem("Dưa cà muối / mắm kho quẹt", "Cơm & Món chính", "1 đĩa nhỏ", 65, 8, 3.5, 1120, 2, 1.5, 30, false));

        // Canh & Rau
        ITEMS.add(new FoodItem("Rau củ luộc (bông cải, cà rốt, bí)", "Canh & Rau", "1 đĩa đầy", 75, 14, 4.0, 90, 4.0, 5.5, 25, false));
        ITEMS.add(new FoodItem("Canh rau ngót thịt bằm (nhạt)", "Canh & Rau", "1 tô", 95, 6, 1.5, 360, 9.0, 3.2, 20, false));
        ITEMS.add(new FoodItem("Canh bí đao nấu tôm", "Canh & Rau", "1 tô", 85, 7, 2.0, 340, 8.5, 2.5, 20, false));
        ITEMS.add(new FoodItem("Canh chua cá lóc", "Canh & Rau", "1 tô", 180, 14, 6.0, 680, 18.0, 3.0, 35, false));

        // Trái cây & Sữa
        ITEMS.add(new FoodItem("Sữa dành cho người tiểu đường (Glucerna/Ensure ít đường)", "Trái cây & Sữa", "1 ly 220ml", 210, 24, 4.0, 180, 10, 4.0, 34, false));
        ITEMS.add(new FoodItem("Sữa tươi không đường tách béo", "Trái cây & Sữa", "1 ly 200ml", 95, 10, 9.5, 95, 6.8, 0.0, 32, false));
        ITEMS.add(new FoodItem("Sữa chua không đường", "Trái cây & Sữa", "1 hộp 100g", 65, 5, 4.5, 55, 4.2, 0.0, 28, false));
        ITEMS.add(new FoodItem("Táo / Ổi / Bưởi (trái cây ít ngọt)", "Trái cây & Sữa", "1 phần (150g)", 75, 18, 11.0, 5, 1.0, 4.2, 36, false));
        ITEMS.add(new FoodItem("Chuối chín", "Trái cây & Sữa", "1 quả vừa", 105, 27, 14.0, 1, 1.3, 3.1, 52, false));
        ITEMS.add(new FoodItem("Cam / Quýt tươi (ăn múi)", "Trái cây & Sữa", "1 quả lớn", 70, 17, 12.0, 2, 1.4, 3.5, 40, false));
        ITEMS.add(new FoodItem("Chè ngọt / Bánh kem / Nước ngọt", "Trái cây & Sữa", "1 phần", 290, 58, 36.0, 120, 3.5, 1.0, 82, false));

        // Đồ uống
        ITEMS.add(new FoodItem("Nước lọc / Nước ấm", "Đồ uống", "1 ly 250ml", 0, 0, 0, 0, 0, 0, 0, false));
        ITEMS.add(new FoodItem("Trà xanh loãng / Trà hoa cúc", "Đồ uống", "1 tách", 5, 1, 0, 5, 0, 0, 0, false));
        ITEMS.add(new FoodItem("Trà đặc (trà mạn)", "Đồ uống", "1 tách", 5, 1, 0, 5, 0, 0, 0, true));
        ITEMS.add(new FoodItem("Cà phê sữa đá", "Đồ uống", "1 ly", 180, 26, 22.0, 45, 3.5, 0, 68, true));
    }

    public static List<FoodItem> getAll() {
        return ITEMS;
    }

    public static List<FoodItem> search(String query) {
        if (query == null || query.trim().isEmpty()) return ITEMS;
        String q = query.trim().toLowerCase();
        List<FoodItem> res = new ArrayList<>();
        for (FoodItem f : ITEMS) {
            if (f.name.toLowerCase().contains(q) || f.category.toLowerCase().contains(q)) {
                res.add(f);
            }
        }
        return res;
    }
}
