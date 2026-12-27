package com.antam.seniorcare.alert;

import java.io.BufferedReader;
import java.io.BufferedWriter;
import java.io.IOException;
import java.io.InputStreamReader;
import java.io.OutputStreamWriter;
import java.net.InetSocketAddress;
import java.net.Socket;
import java.nio.charset.StandardCharsets;
import java.util.List;

import javax.net.ssl.SSLSocket;
import javax.net.ssl.HttpsURLConnection;
import javax.net.ssl.SSLHandshakeException;
import javax.net.ssl.SSLSocketFactory;

/**
 * Pure Java zero-dependency SMTP client supporting SSL (port 465, e.g. smtp.gmail.com)
 * and STARTTLS (port 587) with UTF-8 Base64 Vietnamese MIME encoding.
 * Compatible with Android 5.0 (API 21) through Android 15 (API 35).
 */
public class SmtpEmailSender {

    private static final char[] B64 =
            "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/".toCharArray();

    /**
     * Pure-Java RFC 4648 Base64 encoder (avoids java.util.Base64 which requires API 26+).
     */
    public static String base64Encode(byte[] data, boolean wrap76) {
        if (data == null || data.length == 0) return "";
        StringBuilder sb = new StringBuilder(((data.length + 2) / 3) * 4 + (wrap76 ? data.length / 50 : 0));
        int lineLen = 0;
        for (int i = 0; i < data.length; i += 3) {
            int b0 = data[i] & 0xFF;
            int b1 = (i + 1 < data.length) ? (data[i + 1] & 0xFF) : 0;
            int b2 = (i + 2 < data.length) ? (data[i + 2] & 0xFF) : 0;
            int triple = (b0 << 16) | (b1 << 8) | b2;

            sb.append(B64[(triple >> 18) & 0x3F]);
            sb.append(B64[(triple >> 12) & 0x3F]);
            sb.append((i + 1 < data.length) ? B64[(triple >> 6) & 0x3F] : '=');
            sb.append((i + 2 < data.length) ? B64[triple & 0x3F] : '=');

            if (wrap76) {
                lineLen += 4;
                if (lineLen >= 76 && i + 3 < data.length) {
                    sb.append("\r\n");
                    lineLen = 0;
                }
            }
        }
        return sb.toString();
    }

    public static class SendResult {
        public final boolean success;
        public final String message;
        public final boolean uncertain;

        public SendResult(boolean success, String message) { this(success, message, false); }
        public SendResult(boolean success, String message, boolean uncertain) {
            this.success = success;
            this.message = message;
            this.uncertain = uncertain;
        }
    }

    public static String encodeUtf8Subject(String subject) {
        byte[] bytes = subject.getBytes(StandardCharsets.UTF_8);
        return "=?UTF-8?B?" + base64Encode(bytes, false) + "?=";
    }

    private static String sanitizeHeader(String s) {
        return s == null ? "" : s.replace("\r", "").replace("\n", "").trim();
    }

    public static String buildMimeMessage(String fromEmail, List<String> toEmails,
                                          String subject, String bodyText) {
        String cleanFrom = sanitizeHeader(fromEmail);
        StringBuilder toHeader = new StringBuilder();
        for (int i = 0; i < toEmails.size(); i++) {
            if (i > 0) toHeader.append(", ");
            toHeader.append(sanitizeHeader(toEmails.get(i)));
        }
        String b64Body = base64Encode(bodyText.getBytes(StandardCharsets.UTF_8), true);
        String rfcDate = new java.text.SimpleDateFormat("EEE, dd MMM yyyy HH:mm:ss Z", java.util.Locale.US)
                .format(new java.util.Date());
        String msgId = "<antam-" + System.currentTimeMillis() + "@antam.seniorcare.local>";

        return "Date: " + rfcDate + "\r\n" +
                "Message-ID: " + msgId + "\r\n" +
                "From: =?UTF-8?B?" + base64Encode("An Tâm Cao Tuổi".getBytes(StandardCharsets.UTF_8), false) +
                "?= <" + cleanFrom + ">\r\n" +
                "To: " + toHeader + "\r\n" +
                "Subject: " + encodeUtf8Subject(sanitizeHeader(subject)) + "\r\n" +
                "MIME-Version: 1.0\r\n" +
                "Content-Type: text/plain; charset=UTF-8\r\n" +
                "Content-Transfer-Encoding: base64\r\n" +
                "\r\n" +
                b64Body + "\r\n";
    }

    // A mailbox only, not a header, SMTP command or address list.
    public static boolean isValidAddress(String address) {
        return address != null && address.indexOf('\r') < 0 && address.indexOf('\n') < 0 && address.trim().length() <= 254 &&
                address.trim().matches("[A-Za-z0-9.!#$%&'*+/=?^_`{|}~-]+@[A-Za-z0-9-]+(?:\\.[A-Za-z0-9-]+)+");
    }

    private static void verifyPeer(SSLSocket socket, String host) throws IOException {
        socket.startHandshake();
        if (!HttpsURLConnection.getDefaultHostnameVerifier().verify(host, socket.getSession())) {
            throw new SSLHandshakeException("Tên máy chủ TLS không khớp chứng chỉ.");
        }
    }

    public static SendResult sendEmail(String host, int port, String username, String password,
                                       List<String> recipients, String subject, String bodyText) {
        if (host == null || host.trim().isEmpty() || username == null || username.trim().isEmpty()
                || password == null || password.trim().isEmpty()) {
            return new SendResult(false, "Chưa cấu hình tài khoản SMTP (Email gửi & Mật khẩu ứng dụng).");
        }
        if (recipients == null || recipients.isEmpty()) {
            return new SendResult(false, "Không có email người thân nào để gửi.");
        }

        if (!isValidAddress(username) || port < 1 || port > 65535 ||
                !host.trim().matches("[A-Za-z0-9.-]+")) {
            return new SendResult(false, "Máy chủ, cổng hoặc địa chỉ SMTP không hợp lệ.");
        }
        for (String email : recipients) {
            if (!isValidAddress(email)) return new SendResult(false, "Địa chỉ người nhận không hợp lệ.");
        }
        Socket socket = null;
        boolean dataSubmitted = false;
        try {
            String cleanHost = sanitizeHeader(host);
            String cleanUser = sanitizeHeader(username);
            String cleanPass = password;
            boolean useDirectSsl = (port == 465);
            if (useDirectSsl) {
                SSLSocketFactory factory = (SSLSocketFactory) SSLSocketFactory.getDefault();
                socket = new Socket();
                socket.connect(new InetSocketAddress(cleanHost, port), 12000);
                SSLSocket sslSocket = (SSLSocket) factory.createSocket(socket, cleanHost, port, true);
                socket = sslSocket;
                sslSocket.setSoTimeout(15000);
                verifyPeer(sslSocket, cleanHost);
            } else {
                socket = new Socket();
                socket.connect(new InetSocketAddress(cleanHost, port), 12000);
                socket.setSoTimeout(15000);
            }

            BufferedReader in = new BufferedReader(new InputStreamReader(socket.getInputStream(), StandardCharsets.US_ASCII));
            BufferedWriter out = new BufferedWriter(new OutputStreamWriter(socket.getOutputStream(), StandardCharsets.US_ASCII));

            expectCode(in, 220);
            sendCmd(out, "EHLO antam.seniorcare.local");
            expectCode(in, 250);

            if (!useDirectSsl) {
                sendCmd(out, "STARTTLS");
                expectCode(in, 220);
                SSLSocketFactory factory = (SSLSocketFactory) SSLSocketFactory.getDefault();
                SSLSocket tlsSocket = (SSLSocket) factory.createSocket(socket, cleanHost, port, true);
                tlsSocket.setSoTimeout(15000);
                socket = tlsSocket;
                verifyPeer(tlsSocket, cleanHost);
                in = new BufferedReader(new InputStreamReader(socket.getInputStream(), StandardCharsets.US_ASCII));
                out = new BufferedWriter(new OutputStreamWriter(socket.getOutputStream(), StandardCharsets.US_ASCII));
                sendCmd(out, "EHLO antam.seniorcare.local");
                expectCode(in, 250);
            }

            // AUTH LOGIN
            sendCmd(out, "AUTH LOGIN");
            expectCode(in, 334);
            sendCmd(out, base64Encode(cleanUser.getBytes(StandardCharsets.UTF_8), false));
            expectCode(in, 334);
            sendCmd(out, base64Encode(cleanPass.getBytes(StandardCharsets.UTF_8), false));
            expectCode(in, 235);

            // Envelope
            sendCmd(out, "MAIL FROM:<" + cleanUser + ">");
            expectCode(in, 250);
            for (String rcpt : recipients) {
                String cleanRcpt = sanitizeHeader(rcpt);
                if (cleanRcpt.contains("@")) {
                    sendCmd(out, "RCPT TO:<" + cleanRcpt + ">");
                    expectCode(in, 250);
                }
            }

            sendCmd(out, "DATA");
            expectCode(in, 354);

            String mime = buildMimeMessage(cleanUser, recipients, subject, bodyText);
            out.write(mime);
            out.write("\r\n.\r\n");
            dataSubmitted = true;
            out.flush();
            expectCode(in, 250);

            try { sendCmd(out, "QUIT"); } catch (IOException ignored) {}
            return new SendResult(true, "Máy chủ đã chấp nhận email; chưa xác nhận phát tới hộp thư.");
        } catch (Exception e) {
            return new SendResult(false, dataSubmitted ? "Chưa xác nhận máy chủ nhận email; kiểm tra trước khi gửi lại." : "Không gửi được SMTP; kiểm tra máy chủ TLS, tài khoản và kết nối.", dataSubmitted);
        } finally {
            if (socket != null) {
                try { socket.close(); } catch (IOException ignored) {}
            }
        }
    }

    private static void sendCmd(BufferedWriter out, String cmd) throws IOException {
        out.write(cmd + "\r\n");
        out.flush();
    }

    private static void expectCode(BufferedReader in, int expected) throws IOException {
        String line;
        String lastLine = "";
        boolean finished = false;
        int lines = 0;
        while ((line = in.readLine()) != null) {
            if (++lines > 100 || line.length() > 4096) throw new IOException("Phản hồi SMTP quá dài.");
            lastLine = line;
            if (line.length() >= 4 && line.charAt(3) == ' ') {
                finished = true; break;
            }
            if (line.length() == 3) {
                finished = true; break;
            }
        }
        if (!finished || lastLine.length() < 3) {
            throw new IOException("SMTP server không phản hồi.");
        }
        int code;
        try {
            code = Integer.parseInt(lastLine.substring(0, 3));
        } catch (NumberFormatException nfe) {
            throw new IOException("Phản hồi SMTP không hợp lệ: " + lastLine);
        }
        if (code == 535) {
            throw new IOException("Sai Email hoặc Mật khẩu ứng dụng (535). Với Gmail, hãy tạo 'Mật khẩu ứng dụng 16 ký tự' (không dùng mật khẩu đăng nhập thường).");
        }
        if (code != expected && !(expected == 250 && (code == 250 || code == 251))) {
            throw new IOException("SMTP từ chối (" + lastLine + ")");
        }
    }
}
