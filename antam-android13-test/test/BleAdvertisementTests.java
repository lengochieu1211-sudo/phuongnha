import com.antam.seniorcare.watch.BleAdvertisement;
import java.util.*;
public class BleAdvertisementTests {
  static int n;
  static byte[] bytes(int... b){byte[] a=new byte[b.length];for(int i=0;i<b.length;i++)a[i]=(byte)b[i];return a;}
  static void check(boolean v,String msg){if(!v)throw new AssertionError(msg);n++;System.out.println("PASS "+msg);}
  public static void main(String[] args){
    var hr=BleAdvertisement.HR;var plx=BleAdvertisement.PLX;var battery=BleAdvertisement.BATTERY;
    check(BleAdvertisement.decode(null).isEmpty(),"null");
    check(BleAdvertisement.decode(bytes(2,1,6,0)).isEmpty(),"flags only");
    check(BleAdvertisement.decode(bytes(5,3,0x0d,0x18,0x22,0x18,0)).equals(Set.of(hr,plx)),"16-bit service list");
    check(BleAdvertisement.decode(bytes(3,2,0x0d,0x18)).equals(Set.of(hr)),"incomplete 16-bit service list");
    check(BleAdvertisement.decode(bytes(5,0x16,0x0d,0x18,0x0f,0x18)).equals(Set.of(hr)),"service data body not UUID list");
    check(BleAdvertisement.decode(bytes(5,5,0x0d,0x18,0,0)).equals(Set.of(hr)),"32-bit service list");
    check(BleAdvertisement.decode(bytes(17,7,0xfb,0x34,0x9b,0x5f,0x80,0,0,0x80,0,0x10,0,0,0x0d,0x18,0,0)).equals(Set.of(hr)),"128-bit service list little endian");
    check(BleAdvertisement.decode(bytes(3,3,0x0f,0x18,8,3,0x0d,0x18)).equals(Set.of(battery)),"truncated tail cannot promote HR");
    check(BleAdvertisement.decode(bytes(6,9,'H','U','A','W','E')).isEmpty(),"device name cannot promote HR");
    check(BleAdvertisement.priority(false,true,Set.of(hr))<BleAdvertisement.priority(true,true,Set.of()),"stale even with UUID is last");
    check(BleAdvertisement.priority(true,false,Set.of(hr))<BleAdvertisement.priority(true,true,Set.of()),"nonconnectable HR not prioritized");
    check(BleAdvertisement.priority(true,true,Set.of(hr))>BleAdvertisement.priority(true,true,Set.of(plx)),"actual HR prioritized");
    check(BleAdvertisement.priority(true,true,Set.of(plx))>BleAdvertisement.priority(true,true,Set.of()),"actual PLX prioritized");
    System.out.println(n+"/13 PASS");
  }
}
