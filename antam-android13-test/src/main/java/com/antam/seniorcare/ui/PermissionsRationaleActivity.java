package com.antam.seniorcare.ui;

import android.app.Activity;
import android.graphics.Color;
import android.graphics.Typeface;
import android.os.Bundle;
import android.view.Gravity;
import android.view.ViewGroup;
import android.widget.Button;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;

import com.antam.seniorcare.R;

/**
 * Cohesive privacy rationale screen matching the app's Material 3 clinical aesthetic.
 */
public class PermissionsRationaleActivity extends Activity {
    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);

        LinearLayout outer = new LinearLayout(this);
        outer.setOrientation(LinearLayout.VERTICAL);
        outer.setBackgroundColor(UiHelper.COLOR_BG);

        LinearLayout header = new LinearLayout(this);
        header.setOrientation(LinearLayout.HORIZONTAL);
        header.setGravity(Gravity.CENTER_VERTICAL);
        header.setBackground(UiHelper.gradientHeader(Color.parseColor("#0D9488"), UiHelper.COLOR_PRIMARY_DARK));
        int hp = UiHelper.dp(this, 16);
        header.setPadding(hp, UiHelper.dp(this, 14), hp, UiHelper.dp(this, 14));

        ImageView logo = new ImageView(this);
        logo.setImageResource(R.drawable.ic_logo_mark);
        LinearLayout.LayoutParams lpLogo = new LinearLayout.LayoutParams(UiHelper.dp(this, 36), UiHelper.dp(this, 36));
        lpLogo.rightMargin = UiHelper.dp(this, 12);
        logo.setLayoutParams(lpLogo);
        header.addView(logo);

        TextView title = new TextView(this);
        title.setText("Quyền riêng tư dữ liệu sức khỏe");
        title.setTextSize(18);
        title.setTypeface(null, Typeface.BOLD);
        title.setTextColor(Color.WHITE);
        header.addView(title);
        outer.addView(header);

        ScrollView scroll = new ScrollView(this);
        scroll.setLayoutParams(new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f));

        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        int pad = UiHelper.dp(this, 16);
        root.setPadding(pad, pad, pad, pad);

        LinearLayout card = UiHelper.createCard(this);
        card.addView(UiHelper.createSectionTitle(this, "Cam kết bảo mật dữ liệu"));
        card.addView(UiHelper.createBodyText(this,
                "Ứng dụng An Tâm Cao Tuổi đọc những dữ liệu được cấp quyền và thực sự có trong Health Connect. Nguồn có thể là Huawei Health hoặc ứng dụng khác nếu có hỗ trợ chia sẻ. Các nhóm chỉ số:\n\n" +
                "• Nhịp tim (Heart Rate)\n" +
                "• Nồng độ oxy máu (SpO2)\n" +
                "• Số bước chân & Calo tiêu thụ\n" +
                "• Giấc ngủ, Huyết áp, Nhịp thở",
                15, UiHelper.COLOR_TEXT));

        card.addView(UiHelper.createCalloutBox(this,
                "Mục đích sử dụng duy nhất",
                "1. Phân tích & tư vấn sức khỏe, dinh dưỡng cho người cao tuổi trực tiếp trên thiết bị.\n" +
                "2. Phát hiện bất thường để tự động cảnh báo tới đúng danh sách người thân do gia đình cài đặt.\n" +
                "3. Lịch sử lưu cục bộ. Nếu anh bật kênh gửi cảnh báo, nội dung chỉ chuyển tới người thân đã cài đặt qua ứng dụng gọi/SMS/email hoặc SMTP; có thể tắt từng kênh. TEST không phải thiết bị y tế.",
                UiHelper.COLOR_MINT_BG, UiHelper.COLOR_PRIMARY));

        Button close = UiHelper.createPrimaryButton(this, "Đã hiểu & Quay lại", "#0F766E");
        close.setOnClickListener(v -> finish());
        card.addView(close);

        root.addView(card);
        scroll.addView(root);
        outer.addView(scroll);
        setContentView(outer);
    }
}
