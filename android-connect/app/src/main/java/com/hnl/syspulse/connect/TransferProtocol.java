package com.hnl.syspulse.connect;

import android.security.keystore.KeyGenParameterSpec;
import android.security.keystore.KeyProperties;
import org.json.JSONObject;
import java.io.*;
import java.net.*;
import java.security.*;
import java.security.cert.X509Certificate;
import java.security.spec.ECGenParameterSpec;
import java.math.BigInteger;
import java.util.*;
import java.util.concurrent.atomic.AtomicBoolean;
import javax.net.ssl.*;
import javax.security.auth.x500.X500Principal;

/** Interoperable SP1 raw TLS v1 protocol. Trusted pairing code, bounded frame and verified bytes. */
final class TransferProtocol {
    static final long MAX = 2L*1024*1024*1024;
    static final SecureRandom RNG = new SecureRandom();
    static final class Ticket {
        final String ip,fp,token; final int port;
        Ticket(String ip,int port,String fp,String token){this.ip=ip;this.port=port;this.fp=fp;this.token=token;}
        String encode() throws Exception {
            return "SP1:"+Base64.getEncoder().encodeToString(new JSONObject().put("Ip",ip).put("Port",port).put("CertificateSha256",fp).put("Token",token).toString().getBytes("UTF-8"));
        }
    }
    static final class Offer {
        final String name,hash,token; final long size;
        Offer(String n,long s,String h,String t){name=n;size=s;hash=h;token=t;}
        JSONObject json() throws Exception{return new JSONObject().put("Name",name).put("Size",size).put("Sha256",hash).put("Token",token);}
    }
    interface Progress { void update(long bytes,long total); }
    interface Decision { boolean accept(String name,long bytes) throws Exception; }
    interface Sink { void save(File verified,String name) throws Exception; }
    static final class Cancel {
        final AtomicBoolean cancelled=new AtomicBoolean(); final Set<Closeable> active=new HashSet<>();
        synchronized void add(Closeable c) throws IOException {if(cancelled.get()){c.close();throw new InterruptedIOException("Stopped");}active.add(c);}
        synchronized void remove(Closeable c){active.remove(c);}
        synchronized void stop(){cancelled.set(true);for(Closeable c:active)try{c.close();}catch(Exception ignored){}active.clear();}
        void check() throws IOException{if(cancelled.get()||Thread.currentThread().isInterrupted())throw new InterruptedIOException("Stopped");}
    }
    static String hex(byte[] b){StringBuilder s=new StringBuilder(b.length*2);for(byte x:b)s.append(String.format(Locale.ROOT,"%02X",x&255));return s.toString();}
    static boolean hexOk(String s,int n){return s!=null&&s.length()==n&&s.matches("[0-9A-Fa-f]+");}
    static boolean equalsHex(String a,String b){return a!=null&&b!=null&&MessageDigest.isEqual(a.toUpperCase(Locale.ROOT).getBytes(java.nio.charset.StandardCharsets.US_ASCII),b.toUpperCase(Locale.ROOT).getBytes(java.nio.charset.StandardCharsets.US_ASCII));}
    static byte[] digest(byte[] b)throws Exception{return MessageDigest.getInstance("SHA-256").digest(b);}
    static InetAddress ipv4(String s)throws Exception{
        if(s==null||!s.matches("[0-9]{1,3}(\\.[0-9]{1,3}){3}"))throw new IOException("Invalid IPv4");
        String[] p=s.split("\\.");byte[] b=new byte[4];for(int i=0;i<4;i++){int n=Integer.parseInt(p[i]);if(n>255)throw new IOException("Invalid IPv4");b[i]=(byte)n;}return InetAddress.getByAddress(b);
    }
    static boolean privateIp(InetAddress a,boolean fixture){
        byte[] b=a.getAddress(); if(b.length!=4)return false;int x=b[0]&255,y=b[1]&255;
        return fixture&&a.isLoopbackAddress()||x==10||x==172&&y>=16&&y<=31||x==192&&y==168||x==169&&y==254;
    }
    static Ticket parse(String code,boolean fixture)throws Exception{
        if(code==null||code.length()>1024||!code.trim().startsWith("SP1:"))throw new IOException("Invalid code");
        JSONObject j=new JSONObject(new String(Base64.getDecoder().decode(code.trim().substring(4)),"UTF-8"));
        Ticket t=new Ticket(j.getString("Ip"),j.getInt("Port"),j.getString("CertificateSha256"),j.getString("Token"));
        validate(t,fixture,false);return t;
    }
    static void validate(Ticket t,boolean fixture,boolean allowPin)throws Exception{
        if(!privateIp(ipv4(t.ip),fixture)||t.port<1||t.port>65535||!hexOk(t.fp,64)||!(hexOk(t.token,32)||allowPin&&t.token.matches("PIN:[0-9]{8}")))throw new IOException("Invalid private LAN pairing");
    }
    static Ticket shortTicket(Discovery.Peer peer,String code,boolean fixture)throws Exception{
        String s=code.trim().replace("-","").toUpperCase(Locale.ROOT);
        if(s.length()!=20||!hexOk(s.substring(0,12),12)||!s.substring(12).matches("[0-9]{8}")||!equalsHex(s.substring(0,12),peer.fp.substring(0,12)))throw new IOException("Short code mismatch");
        Ticket t=new Ticket(peer.ip,peer.port,peer.fp,"PIN:"+s.substring(12));validate(t,fixture,true);return t;
    }
    static boolean validName(String n){
        if(n==null||n.trim().isEmpty()||n.length()>255||n.endsWith(".")||n.endsWith(" ")||n.equals(".")||n.equals(".."))return false;
        for(int i=0;i<n.length();i++){char c=n.charAt(i);if(Character.isISOControl(c)||Character.getType(c)==Character.FORMAT||"/\\:*?\"<>|".indexOf(c)>=0)return false;}
        String stem=n.split("\\.",-1)[0].trim().toUpperCase(Locale.ROOT);
        return !stem.matches("CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³]");
    }
    static void frame(DataOutputStream out,JSONObject j)throws Exception{
        byte[] b=j.toString().getBytes("UTF-8");if(b.length<1||b.length>8192)throw new IOException("Frame size");out.writeInt(b.length);out.write(b);out.flush();
    }
    static JSONObject frame(DataInputStream in)throws Exception{
        int n=in.readInt();if(n<1||n>8192)throw new IOException("Frame size");byte[] b=new byte[n];in.readFully(b);return new JSONObject(new String(b,"UTF-8"));
    }
    static void reply(DataOutputStream out,boolean accepted,String code)throws Exception{frame(out,new JSONObject().put("Accepted",accepted).put("Code",code));}
    static void requireReply(DataInputStream in,String code)throws Exception{JSONObject j=frame(in);if(!j.getBoolean("Accepted")||!code.equals(j.getString("Code")))throw new IOException("Receiver declined or not verified");}
    static void socketTls(SSLSocket ssl){List<String> p=new ArrayList<>();for(String s:ssl.getSupportedProtocols())if(s.equals("TLSv1.2")||s.equals("TLSv1.3"))p.add(s);ssl.setEnabledProtocols(p.toArray(new String[0]));}
    static SSLContext pinned(String fp)throws Exception{
        X509TrustManager trust=new X509TrustManager(){
            public void checkClientTrusted(X509Certificate[] c,String a)throws java.security.cert.CertificateException{throw new java.security.cert.CertificateException("No client certificate");}
            public void checkServerTrusted(X509Certificate[] c,String a)throws java.security.cert.CertificateException{
                try{if(c==null||c.length==0||!equalsHex(fp,hex(digest(c[0].getEncoded()))))throw new Exception();c[0].checkValidity();}catch(Exception e){throw new java.security.cert.CertificateException("Pairing certificate mismatch");}
            }
            public X509Certificate[] getAcceptedIssuers(){return new X509Certificate[0];}
        };SSLContext ctx=SSLContext.getInstance("TLS");ctx.init(null,new TrustManager[]{trust},RNG);return ctx;
    }
    static byte[] hashFile(File f,Cancel cancel)throws Exception{
        MessageDigest h=MessageDigest.getInstance("SHA-256");try(InputStream in=new FileInputStream(f)){byte[] buf=new byte[65536];int n;while((n=in.read(buf))!=-1){cancel.check();h.update(buf,0,n);}}return h.digest();
    }
    static void send(Ticket ticket,File file,String displayName,Progress progress,Cancel cancel,boolean fixture)throws Exception{
        validate(ticket,fixture,true);if(!validName(displayName)||!file.isFile()||file.length()>MAX)throw new IOException("Invalid file");
        long size=file.length();String hash=hex(hashFile(file,cancel));cancel.check();
        Socket raw=new Socket();cancel.add(raw);
        try{raw.connect(new InetSocketAddress(ipv4(ticket.ip),ticket.port),15000);raw.setSoTimeout(15000);
            try(SSLSocket ssl=(SSLSocket)pinned(ticket.fp).getSocketFactory().createSocket(raw,"SysPulseConnect",ticket.port,true)){
                cancel.add(ssl);try{
                    socketTls(ssl);ssl.startHandshake();
                    DataInputStream in=new DataInputStream(ssl.getInputStream());DataOutputStream out=new DataOutputStream(ssl.getOutputStream());
                    frame(out,new Offer(displayName,size,hash,ticket.token).json());ssl.setSoTimeout(180000);requireReply(in,"accept");
                    try(InputStream input=new FileInputStream(file)){byte[] buf=new byte[65536];long sent=0,last=0;while(sent<size){cancel.check();int n=input.read(buf,0,(int)Math.min(buf.length,size-sent));if(n<0)throw new EOFException();out.write(buf,0,n);sent+=n;if(System.nanoTime()-last>200_000_000){progress.update(sent,size);last=System.nanoTime();}}}
                    out.flush();ssl.setSoTimeout(180000);requireReply(in,"verified");progress.update(size,size);
                }finally{cancel.remove(ssl);}
            }
        }finally{cancel.remove(raw);raw.close();}
    }
    static void cleanAbandonedKeys(){
        try{KeyStore ks=KeyStore.getInstance("AndroidKeyStore");ks.load(null);Enumeration<String> aliases=ks.aliases();List<String> stale=new ArrayList<>();
            while(aliases.hasMoreElements()){String a=aliases.nextElement();if(a.startsWith("syspulse-"))stale.add(a);}for(String a:stale)ks.deleteEntry(a);
        }catch(Exception ignored){}
    }
    static final class Receiver implements Closeable {
        final String alias,token,pin; final KeyStore store; final SSLServerSocket server; final Ticket ticket; final boolean fixture;
        final AtomicBoolean used=new AtomicBoolean();
        Receiver(InetAddress local,boolean fixture)throws Exception{
            if(!privateIp(local,fixture))throw new IOException("Private IPv4 required");this.fixture=fixture;
            alias="syspulse-"+UUID.randomUUID();byte[] tokenBytes=new byte[16];RNG.nextBytes(tokenBytes);token=hex(tokenBytes);pin=String.format(Locale.ROOT,"%08d",RNG.nextInt(100000000));store=KeyStore.getInstance("AndroidKeyStore");store.load(null);
            KeyPairGenerator gen=KeyPairGenerator.getInstance(KeyProperties.KEY_ALGORITHM_EC,"AndroidKeyStore");
            gen.initialize(new KeyGenParameterSpec.Builder(alias,KeyProperties.PURPOSE_SIGN|KeyProperties.PURPOSE_VERIFY)
              .setAlgorithmParameterSpec(new ECGenParameterSpec("secp256r1")).setDigests(KeyProperties.DIGEST_SHA256,KeyProperties.DIGEST_SHA384,KeyProperties.DIGEST_SHA512)
              .setCertificateSubject(new X500Principal("CN=SysPulseConnect")).setCertificateSerialNumber(new BigInteger(128,RNG).add(BigInteger.ONE))
              .setCertificateNotBefore(new Date(System.currentTimeMillis()-60000)).setCertificateNotAfter(new Date(System.currentTimeMillis()+3600000)).build());
            gen.generateKeyPair();
            SSLServerSocket ss=null;
            try{
                X509Certificate cert=(X509Certificate)store.getCertificate(alias);
                cert.checkValidity();cert.verify(cert.getPublicKey());
                // Let Android's JSSE provider select the appropriate TLS signing key.
                KeyManagerFactory kmf=KeyManagerFactory.getInstance(KeyManagerFactory.getDefaultAlgorithm());
                kmf.init(store,null);
                X509KeyManager delegate=null;
                for(KeyManager manager:kmf.getKeyManagers())if(manager instanceof X509KeyManager){delegate=(X509KeyManager)manager;break;}
                if(delegate==null)throw new GeneralSecurityException("No JSSE key manager");
                final X509KeyManager platform=delegate;
                X509ExtendedKeyManager km=new X509ExtendedKeyManager(){
                    private boolean supported(String keyType,Principal[] issuers){
                        String[] candidates=platform.getServerAliases(keyType,issuers);
                        return candidates!=null&&Arrays.asList(candidates).contains(alias);
                    }
                    public String[] getClientAliases(String a,Principal[] b){return null;}
                    public String chooseClientAlias(String[] a,Principal[] b,Socket socket){return null;}
                    public String[] getServerAliases(String a,Principal[] b){return supported(a,b)?new String[]{alias}:null;}
                    public String chooseServerAlias(String a,Principal[] b,Socket socket){return supported(a,b)?alias:null;}
                    public String chooseEngineServerAlias(String a,Principal[] b,SSLEngine e){return chooseServerAlias(a,b,null);}
                    public X509Certificate[] getCertificateChain(String a){return alias.equals(a)?platform.getCertificateChain(a):null;}
                    public PrivateKey getPrivateKey(String a){return alias.equals(a)?platform.getPrivateKey(a):null;}
                };
                if(km.getPrivateKey(alias)==null||km.getCertificateChain(alias)==null)throw new GeneralSecurityException("Session key unavailable");
                SSLContext context=SSLContext.getInstance("TLS");context.init(new KeyManager[]{km},null,RNG);
                ss=(SSLServerSocket)context.getServerSocketFactory().createServerSocket();ss.bind(new InetSocketAddress(local,0),1);ss.setSoTimeout(300000);
                List<String> ps=new ArrayList<>();for(String p:ss.getSupportedProtocols())if(p.equals("TLSv1.2")||p.equals("TLSv1.3"))ps.add(p);ss.setEnabledProtocols(ps.toArray(new String[0]));ss.setUseClientMode(false);ss.setNeedClientAuth(false);
                server=ss;ticket=new Ticket(local.getHostAddress(),server.getLocalPort(),hex(digest(cert.getEncoded())),token);
            }catch(Exception e){if(ss!=null)ss.close();store.deleteEntry(alias);throw e;}
        }
        String shortCode(){String x=ticket.fp;return x.substring(0,4)+"-"+x.substring(4,8)+"-"+x.substring(8,12)+"-"+pin;}
        boolean receive(File cache,Decision decision,Sink sink,Progress progress,Cancel cancel)throws Exception{
            if(!used.compareAndSet(false,true))throw new IOException("One session");
            cancel.add(server);File temp=null;
            try(SSLSocket socket=(SSLSocket)server.accept()){
                cancel.add(socket);
                try{
                    if(!privateIp(socket.getInetAddress(),fixture))throw new IOException("Not LAN");
                    socket.setUseClientMode(false);socket.setSoTimeout(15000);socketTls(socket);socket.startHandshake();server.close();cancel.remove(server);
                    DataInputStream in=new DataInputStream(socket.getInputStream());DataOutputStream out=new DataOutputStream(socket.getOutputStream());
                    JSONObject j=frame(in);Offer o=new Offer(j.getString("Name"),j.getLong("Size"),j.getString("Sha256"),j.getString("Token"));
                    boolean full=hexOk(o.token,32)&&equalsHex(token,o.token);
                    boolean shortPin=o.token.matches("PIN:[0-9]{8}")&&MessageDigest.isEqual(pin.getBytes("US-ASCII"),o.token.substring(4).getBytes("US-ASCII"));
                    if(!(full||shortPin)||!validName(o.name)||o.size<0||o.size>MAX||!hexOk(o.hash,64))throw new IOException("Invalid offer");
                    if(!decision.accept(o.name,o.size)){reply(out,false,"declined");return false;}
                    cancel.check();temp=File.createTempFile("connect-",".part",cache);
                    if(cache.getUsableSpace()<o.size)throw new IOException("Insufficient cache");
                    reply(out,true,"accept");socket.setSoTimeout(30000);MessageDigest hash=MessageDigest.getInstance("SHA-256");long got=0,last=0;
                    try(OutputStream output=new FileOutputStream(temp)){byte[] b=new byte[65536];while(got<o.size){cancel.check();int n=in.read(b,0,(int)Math.min(b.length,o.size-got));if(n<0)throw new EOFException();hash.update(b,0,n);output.write(b,0,n);got+=n;if(System.nanoTime()-last>200_000_000){progress.update(got,o.size);last=System.nanoTime();}}}
                    if(!equalsHex(hex(hash.digest()),o.hash))throw new IOException("SHA-256 mismatch");cancel.check();
                    sink.save(temp,o.name);cancel.check();reply(out,true,"verified");progress.update(o.size,o.size);return true;
                }finally{cancel.remove(socket);}
            }finally{cancel.remove(server);if(temp!=null)temp.delete();}
        }
        public void close()throws IOException{try{server.close();}finally{try{store.deleteEntry(alias);}catch(Exception e){throw new IOException("Session key cleanup",e);}}}
    }
}
