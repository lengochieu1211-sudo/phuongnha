package com.hnl.syspulse.connect;

import androidx.test.ext.junit.runners.AndroidJUnit4;
import androidx.test.platform.app.InstrumentationRegistry;
import org.junit.Test;
import org.junit.runner.RunWith;
import static org.junit.Assert.*;
import java.io.*;
import java.net.*;
import java.nio.file.Files;
import java.nio.charset.StandardCharsets;
import java.util.concurrent.*;

@RunWith(AndroidJUnit4.class)
public class ConnectInstrumentedTest {
    private static final byte[] FIXTURE="SysPulse interoperability fixture — dữ liệu kiểm thử".getBytes(StandardCharsets.UTF_8);
    File cache(){return InstrumentationRegistry.getInstrumentation().getTargetContext().getCacheDir();}
    File files(){return InstrumentationRegistry.getInstrumentation().getTargetContext().getFilesDir();}
    @Test public void protocolValidation()throws Exception{
        InetAddress a=TransferProtocol.ipv4("192.168.1.2"),b=TransferProtocol.ipv4("10.0.0.2");
        assertEquals(2,MainActivity.addressSelection(java.util.Arrays.asList(a,b),b,false));
        assertEquals(1,MainActivity.addressSelection(java.util.Arrays.asList(b,a),b,false));
        assertEquals(0,MainActivity.addressSelection(java.util.Arrays.asList(a),b,false));
        assertEquals(0,MainActivity.addressSelection(java.util.Arrays.asList(a,b),null,true));
        assertEquals(1,MainActivity.addressSelection(java.util.Arrays.asList(a),null,true));
        String fp="A".repeat(64),tok="B".repeat(32);
        TransferProtocol.Ticket t=new TransferProtocol.Ticket("192.168.1.2",54321,fp,tok);
        assertEquals(tok,TransferProtocol.parse(t.encode(),false).token);
        assertTrue(TransferProtocol.validName("Ảnh 01.jpg"));assertFalse(TransferProtocol.validName("../bad"));assertFalse(TransferProtocol.validName("NUL.txt"));
        try{TransferProtocol.parse(new TransferProtocol.Ticket("8.8.8.8",123,fp,tok).encode(),false);fail();}catch(IOException expected){}
        assertEquals("PIN:01234567",TransferProtocol.shortTicket(new Discovery.Peer("192.168.1.2",54321,fp),"AAAA-AAAA-AAAA-01234567",false).token);
        try{TransferProtocol.shortTicket(new Discovery.Peer("192.168.1.2",54321,fp),"ABAA-AAAA-AAAA-01234567",false);fail();}catch(IOException expected){}
        String q=Discovery.newQuery(),r=Discovery.response(q,t);assertFalse(r.contains(tok));assertNotNull(Discovery.parse(r,q,TransferProtocol.ipv4("192.168.1.2"),false));assertNull(Discovery.parse(r,Discovery.newQuery(),TransferProtocol.ipv4("192.168.1.2"),false));
        assertTrue(Discovery.sameSubnet(TransferProtocol.ipv4("192.168.1.2"),TransferProtocol.ipv4("192.168.1.9"),24,false));
        assertFalse(Discovery.sameSubnet(TransferProtocol.ipv4("192.168.1.2"),TransferProtocol.ipv4("192.168.2.9"),24,false));
        com.google.zxing.common.BitMatrix matrix=new com.google.zxing.MultiFormatWriter().encode(t.encode(),com.google.zxing.BarcodeFormat.QR_CODE,300,300);
        assertEquals(300,matrix.getWidth());assertTrue(matrix.getTopLeftOnBit()!=null);
    }
    @Test public void actualAndroidTlsLoopback()throws Exception{
        File source=File.createTempFile("test-",".bin",cache());Files.write(source.toPath(),FIXTURE);ExecutorService pool=Executors.newSingleThreadExecutor();
        TransferProtocol.Cancel rCancel=new TransferProtocol.Cancel(),sCancel=new TransferProtocol.Cancel();
        try(TransferProtocol.Receiver receiver=new TransferProtocol.Receiver(InetAddress.getByName("127.0.0.1"),true)){
            Future<Boolean> received=pool.submit(()->receiver.receive(cache(),(name,size)->name.equals("fixture.bin")&&size==FIXTURE.length,(verified,name)->assertArrayEquals(FIXTURE,Files.readAllBytes(verified.toPath())),(n,s)->{},rCancel));
            try {
                TransferProtocol.send(receiver.ticket,source,"fixture.bin",(n,s)->{},sCancel,true);
            } catch(Exception clientError) {
                try { received.get(5,TimeUnit.SECONDS); }
                catch(ExecutionException serverError){clientError.addSuppressed(serverError.getCause());serverError.getCause().printStackTrace();}
                catch(TimeoutException timeout){clientError.addSuppressed(timeout);}
                throw clientError;
            }
            assertTrue(received.get(15,TimeUnit.SECONDS));
        }finally{rCancel.stop();sCancel.stop();pool.shutdownNow();source.delete();}
    }
    @Test public void androidToDesktop()throws Exception{
        String code=InstrumentationRegistry.getArguments().getString("ticket");
        org.junit.Assume.assumeTrue(code!=null&&!code.isEmpty());
        File source=File.createTempFile("interop-",".bin",cache());Files.write(source.toPath(),FIXTURE);TransferProtocol.Cancel cancel=new TransferProtocol.Cancel();
        try{TransferProtocol.send(TransferProtocol.parse(code,false),source,"fixture.bin",(n,s)->{},cancel,false);}finally{source.delete();cancel.stop();}
    }
    @Test public void desktopToAndroid()throws Exception{
        String enabled=InstrumentationRegistry.getArguments().getString("interopReceive");
        org.junit.Assume.assumeTrue("yes".equals(enabled));
        File ticketFile=new File(files(),"interop-ticket.txt");TransferProtocol.Cancel cancel=new TransferProtocol.Cancel();
        try(TransferProtocol.Receiver recv=new TransferProtocol.Receiver(InetAddress.getByName("127.0.0.1"),true)){
            // Only synthetic CI pairing; no user credentials or production session.
            Files.write(ticketFile.toPath(),recv.ticket.encode().getBytes(StandardCharsets.US_ASCII));
            assertTrue(recv.receive(cache(),(name,size)->name.equals("fixture.bin")&&size==FIXTURE.length,(verified,name)->assertArrayEquals(FIXTURE,Files.readAllBytes(verified.toPath())),(n,s)->{},cancel));
        }finally{cancel.stop();ticketFile.delete();}
    }
}
