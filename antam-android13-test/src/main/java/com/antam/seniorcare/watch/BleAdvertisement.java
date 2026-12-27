package com.antam.seniorcare.watch;

import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.util.LinkedHashSet;
import java.util.Set;
import java.util.UUID;

/** BLE AD structures: service UUID lists and service-data UUID prefixes. No name inference. */
public final class BleAdvertisement {
    private BleAdvertisement() {}
    public static final UUID HR=UUID.fromString("0000180d-0000-1000-8000-00805f9b34fb");
    public static final UUID PLX=UUID.fromString("00001822-0000-1000-8000-00805f9b34fb");
    public static final UUID BATTERY=UUID.fromString("0000180f-0000-1000-8000-00805f9b34fb");
    public static Set<UUID> decode(byte[] bytes) {
        Set<UUID> result=new LinkedHashSet<>();
        if(bytes==null)return result;
        int i=0;
        while(i<bytes.length){
            int len=bytes[i++]&255;if(len==0)break;
            if(i+len>bytes.length)break;
            int type=bytes[i]&255;
            int size=type==2||type==3||type==0x16?2:type==4||type==5||type==0x20?4:type==6||type==7||type==0x21?16:0;
            boolean data=type==0x16||type==0x20||type==0x21;
            if(size>0)for(int j=i+1;j+size<=i+len;j+=size){
                ByteBuffer b=ByteBuffer.wrap(bytes,j,size).order(ByteOrder.LITTLE_ENDIAN);
                UUID id;
                if(size==16){long lo=b.getLong(),hi=b.getLong();id=new UUID(hi,lo);}
                else{id=UUID.fromString(String.format(java.util.Locale.ROOT,"%08x-0000-1000-8000-00805f9b34fb",size==2?(long)(b.getShort()&0xffff):(b.getInt()&0xffffffffL)));}
                result.add(id);if(data)break;
            }
            i+=len;
        }
        return result;
    }
    public static int priority(boolean active,boolean connectable,Set<UUID> services){
        if(!active)return 0;
        if(!connectable)return 1;
        return services.contains(HR)?4:services.contains(PLX)?3:2;
    }
}
