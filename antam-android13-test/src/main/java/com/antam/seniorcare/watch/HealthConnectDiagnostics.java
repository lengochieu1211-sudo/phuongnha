package com.antam.seniorcare.watch;

import java.util.TreeSet;

/** Local summary of one sync attempt; contains origin package names, not readings. */
public final class HealthConnectDiagnostics {
    private static final String[] LABELS = {"Nhịp tim (24h)", "SpO2 (24h)", "Bước chân (hôm nay)",
            "Giấc ngủ (24h)", "Huyết áp (7 ngày)", "Nhịp thở (24h)", "Năng lượng (hôm nay)"};
    private final boolean[] done = new boolean[LABELS.length];
    private final boolean[] success = new boolean[LABELS.length];
    private final String[] details = new String[LABELS.length];

    public synchronized void complete(int idx, boolean ok, String detail) {
        if (idx < 0 || idx >= LABELS.length || done[idx]) return;
        done[idx] = true; success[idx] = ok; details[idx] = detail == null ? "" : detail;
    }

    public synchronized int successCount() {
        int count = 0;
        for (boolean b : success) if (b) count++;
        return count;
    }

    private TreeSet<String> packages() {
        TreeSet<String> result = new TreeSet<>();
        for (int i = 0; i < LABELS.length; i++) {
            if (!done[i] || !success[i]) continue;
            for (String p : details[i].split(",")) {
                if (!p.trim().isEmpty()) result.add(p.trim());
                else result.add("?");
            }
        }
        return result;
    }

    private static String sourceLabel(String pkg) {
        if ("?".equals(pkg)) return "không xác định ứng dụng nguồn";
        if ("com.huawei.health".equals(pkg)) return "Huawei Health";
        return pkg;
    }

    public synchronized String sourceSummary() {
        TreeSet<String> p = packages();
        if (p.size() == 1 && p.contains("com.huawei.health")) return "Health Connect (Huawei Health; không xác nhận model)";
        if (p.size() == 1 && !p.contains("?")) return "Health Connect (" + sourceLabel(p.first()) + ")";
        return "Health Connect (nhiều nguồn hoặc chưa xác định)";
    }

    public synchronized String report() {
        StringBuilder out = new StringBuilder();
        out.append("Đọc được ").append(successCount()).append('/').append(LABELS.length).append(" nhóm chỉ số.\n");
        for (int i = 0; i < LABELS.length; i++) {
            out.append("\n").append(LABELS[i]).append(": ");
            if (!done[i]) out.append("Chưa hoàn tất");
            else if (!success[i]) out.append(details[i]);
            else {
                out.append("Có dữ liệu — ");
                if (details[i].isEmpty()) out.append("không rõ ứng dụng nguồn");
                else {
                    String[] packages = details[i].split(",");
                    for (int j = 0; j < packages.length; j++) {
                        if (j > 0) out.append(", ");
                        out.append(sourceLabel(packages[j].trim()));
                    }
                }
            }
        }
        if (packages().contains("com.huawei.health")) {
            out.append("\n\nHuawei Health có dữ liệu tại: ");
            boolean first = true;
            for (int i = 0; i < LABELS.length; i++) {
                if (!done[i] || !success[i]) continue;
                boolean huawei = false;
                for (String pkg : details[i].split(",")) if ("com.huawei.health".equals(pkg.trim())) huawei = true;
                if (huawei) { if (!first) out.append(", "); out.append(LABELS[i]); first = false; }
            }
            out.append(". Các nhóm khác có thể thiếu dữ liệu hoặc chưa cấp quyền. Không xác nhận đồng hồ cụ thể.");
        }
        else out.append("\n\nChưa thấy bản ghi ghi bởi Huawei Health trong các chỉ số đọc được; nguồn không xác định hoặc ứng dụng cầu nối vẫn có thể chứa dữ liệu đồng hồ.");
        return out.toString();
    }
}
