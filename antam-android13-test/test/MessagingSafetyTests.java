import com.antam.seniorcare.alert.AlertDispatcher;
import com.antam.seniorcare.alert.SmtpEmailSender;
import com.antam.seniorcare.model.UserProfile;
import java.util.Arrays;

public class MessagingSafetyTests {
    private static int count;
    private static void check(boolean ok) { if (!ok) throw new AssertionError("messaging case " + count); count++; }
    public static void main(String[] args) {
        check(SmtpEmailSender.isValidAddress("family+alerts@example.com"));
        check(!SmtpEmailSender.isValidAddress("one@example.com,two@example.com"));
        check(!SmtpEmailSender.isValidAddress("one@example.com\r\nRCPT TO:<other@example.com>"));
        check(!SmtpEmailSender.isValidAddress("name <one@example.com>"));
        check(!SmtpEmailSender.isValidAddress("one@example.com\r\n"));
        check(!SmtpEmailSender.sendEmail("localhost", 465, "bad", "x", Arrays.asList("a@example.com"), "x", "x").success);
        check(!SmtpEmailSender.sendEmail("localhost", 465, "a@example.com", "x", Arrays.asList("bad"), "x", "x").success);
        check(AlertDispatcher.sanitizePhone("+1 202-555-0100").equals("+12025550100"));
        check(AlertDispatcher.sanitizePhone("91+23+45678").isEmpty());
        check(AlertDispatcher.sanitizePhone("abc2025550100").isEmpty());
        check(AlertDispatcher.sanitizePhone("123").isEmpty());
        check(AlertDispatcher.sanitizePhone("2025550100;2025550101").isEmpty());
        UserProfile p = new UserProfile();
        p.address = "SECRET_ADDRESS"; p.cccdNumber = "SECRET_ID";
        String text = AlertDispatcher.buildAlertText(p,"TEST","test",null,"12:00","",false);
        check(!text.contains("SECRET_ADDRESS") && !text.contains("SECRET_ID"));
        System.out.println("MessagingSafetyTests: " + count + " PASS");
    }
}
