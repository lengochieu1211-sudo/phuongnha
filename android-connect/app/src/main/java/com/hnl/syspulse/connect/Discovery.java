package com.hnl.syspulse.connect;

import java.net.*;
import java.nio.charset.StandardCharsets;
import java.util.*;

final class Discovery {
    static final String GROUP="239.255.42.99";static final int PORT=49682;
    static final class Peer{
        final String ip,fp;final int port;
        Peer(String i,int p,String f){ip=i;port=p;fp=f;}
        @Override public String toString(){return "SysPulse-"+fp.substring(0,8)+" · "+ip+":"+port;}
    }
    static List<InetAddress> localAddresses(){
        ArrayList<InetAddress> out=new ArrayList<>();
        try{Enumeration<NetworkInterface> ns=NetworkInterface.getNetworkInterfaces();while(ns.hasMoreElements()){NetworkInterface n=ns.nextElement();if(!n.isUp()||n.isLoopback())continue;Enumeration<InetAddress> as=n.getInetAddresses();while(as.hasMoreElements()){InetAddress a=as.nextElement();if(TransferProtocol.privateIp(a,false)&&!out.contains(a))out.add(a);}}}catch(Exception ignored){}
        return out;
    }
    static int prefix(InetAddress local)throws Exception{
        NetworkInterface n=NetworkInterface.getByInetAddress(local);if(n==null)return -1;
        for(InterfaceAddress a:n.getInterfaceAddresses())if(a.getAddress().equals(local))return a.getNetworkPrefixLength();return -1;
    }
    static boolean sameSubnet(InetAddress a,InetAddress b,int p,boolean fixture){
        if(!TransferProtocol.privateIp(a,fixture)||!TransferProtocol.privateIp(b,fixture)||p<1||p>32)return false;
        byte[] x=a.getAddress(),y=b.getAddress();for(int i=0;i<4;i++){int bits=Math.min(8,Math.max(0,p-8*i));int mask=bits==0?0:256-(1<<(8-bits));if((x[i]&mask)!=(y[i]&mask))return false;}return true;
    }
    static String newQuery(){byte[] b=new byte[12];TransferProtocol.RNG.nextBytes(b);return "SPDISC1?"+TransferProtocol.hex(b);}
    static String response(String query,TransferProtocol.Ticket ticket){if(!query.matches("SPDISC1\\?[A-Fa-f0-9]{24}"))return null;return "SPDISC1!"+query.substring(8)+"|"+ticket.port+"|"+ticket.fp;}
    static Peer parse(String reply,String q,InetAddress source,boolean fixture){
        try{if(reply.length()>160||!TransferProtocol.privateIp(source,fixture))return null;String[] p=reply.split("\\|",-1);if(p.length!=3||!p[0].equals("SPDISC1!"+q.substring(8))||!TransferProtocol.hexOk(p[2],64))return null;int port=Integer.parseInt(p[1]);if(port<1||port>65535)return null;return new Peer(source.getHostAddress(),port,p[2].toUpperCase(Locale.ROOT));}catch(Exception e){return null;}
    }
    static List<Peer> find(InetAddress local,TransferProtocol.Cancel cancel)throws Exception{
        int p=prefix(local);if(p<1)return Collections.emptyList();
        try(MulticastSocket s=new MulticastSocket(new InetSocketAddress(local,0))){cancel.add(s);try{
            s.setNetworkInterface(NetworkInterface.getByInetAddress(local));s.setTimeToLive(1);s.setSoTimeout(250);
            return findCore(s,new InetSocketAddress(InetAddress.getByName(GROUP),PORT),local,p,cancel,false);
        }finally{cancel.remove(s);}}
    }
    static List<Peer> findCore(DatagramSocket s,InetSocketAddress dest,InetAddress local,int p,TransferProtocol.Cancel cancel,boolean fixture)throws Exception{
        String q=newQuery();byte[] bytes=q.getBytes(StandardCharsets.US_ASCII);s.send(new DatagramPacket(bytes,bytes.length,dest));Map<String,Peer> found=new LinkedHashMap<>();long until=System.nanoTime()+2500000000L;
        while(System.nanoTime()<until&&found.size()<64){cancel.check();byte[] b=new byte[161];DatagramPacket packet=new DatagramPacket(b,b.length);try{s.receive(packet);}catch(SocketTimeoutException e){continue;}
            if(packet.getLength()>160||!sameSubnet(local,packet.getAddress(),p,fixture))continue;Peer peer=parse(new String(b,0,packet.getLength(),StandardCharsets.US_ASCII),q,packet.getAddress(),fixture);if(peer!=null)found.put(peer.ip+":"+peer.port+":"+peer.fp,peer);
        }
        return new ArrayList<>(found.values());
    }
    static void advertise(TransferProtocol.Ticket ticket,TransferProtocol.Cancel cancel)throws Exception{
        InetAddress local=TransferProtocol.ipv4(ticket.ip);int p=prefix(local);if(p<1)return;
        try(MulticastSocket socket=new MulticastSocket(null)){
            socket.setReuseAddress(true);socket.bind(new InetSocketAddress(PORT));NetworkInterface iface=NetworkInterface.getByInetAddress(local);
            socket.setNetworkInterface(iface);socket.joinGroup(new InetSocketAddress(InetAddress.getByName(GROUP),PORT),iface);socket.setSoTimeout(250);cancel.add(socket);
            try{respond(socket,ticket,local,p,cancel,false);}finally{cancel.remove(socket);}
        }
    }
    static void respond(DatagramSocket s,TransferProtocol.Ticket t,InetAddress local,int p,TransferProtocol.Cancel cancel,boolean fixture)throws Exception{
        long next=0;
        while(!cancel.cancelled.get()){byte[] b=new byte[65];DatagramPacket packet=new DatagramPacket(b,b.length);try{s.receive(packet);}catch(SocketTimeoutException e){continue;}
            if(packet.getLength()>64||!sameSubnet(local,packet.getAddress(),p,fixture)||System.nanoTime()<next)continue;
            String response=response(new String(b,0,packet.getLength(),StandardCharsets.US_ASCII),t);if(response==null)continue;next=System.nanoTime()+100000000L;
            byte[] data=response.getBytes(StandardCharsets.US_ASCII);s.send(new DatagramPacket(data,data.length,packet.getSocketAddress()));
        }
    }
}
