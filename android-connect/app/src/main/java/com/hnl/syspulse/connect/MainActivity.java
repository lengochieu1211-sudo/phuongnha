package com.hnl.syspulse.connect;

import android.app.*;
import android.content.*;
import android.content.res.Configuration;
import android.database.Cursor;
import android.graphics.Color;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.RectF;
import android.graphics.ColorFilter;
import android.graphics.PixelFormat;
import android.graphics.drawable.Drawable;
import android.graphics.drawable.StateListDrawable;
import android.graphics.drawable.RippleDrawable;
import android.content.res.ColorStateList;
import android.graphics.Bitmap;
import android.graphics.drawable.GradientDrawable;
import android.net.Uri;
import android.net.wifi.WifiManager;
import android.os.Bundle;
import android.provider.OpenableColumns;
import android.view.*;
import android.widget.*;
import com.google.zxing.BarcodeFormat;
import com.google.zxing.MultiFormatWriter;
import com.google.zxing.common.BitMatrix;
import com.google.zxing.integration.android.IntentIntegrator;
import com.google.zxing.integration.android.IntentResult;
import java.io.*;
import java.net.InetAddress;
import java.nio.charset.StandardCharsets;
import java.util.*;
import java.util.concurrent.*;

public final class MainActivity extends Activity {
    static final int OPEN=501,SAVE=502;
    private final ExecutorService worker=Executors.newSingleThreadExecutor();
    private TransferProtocol.Cancel session;
    private volatile CompletableFuture<Boolean> decision;
    private volatile CompletableFuture<Uri> saveDecision;
    private AlertDialog activeDialog,qrDialog;
    private boolean picker,closing,addressesInitialized;
    private int bg,card,fg,muted,accent,border,buttonBg,inputBg,disabledBg,disabledFg,accentInk,danger;
    private LinearLayout receiveCard,sendCard;
    private Button receiveTab,sendTab;
    private TextView receiveHint;
    private boolean showingReceive=true;
    private Spinner ip; private TextView status,selectedFile,receiveCode,shortCode;
    private EditText sendCode;
    private Button receive,copy,qr,find,scan,choose,send,stop;
    private ProgressBar progress;
    private Uri chosen;private String filename="";
    private Discovery.Peer selectedPeer;
    private List<InetAddress> addresses=Collections.emptyList();

    @Override public void onCreate(Bundle state){
        super.onCreate(state);worker.execute(TransferProtocol::cleanAbandonedKeys);boolean dark=(getResources().getConfiguration().uiMode&Configuration.UI_MODE_NIGHT_MASK)==Configuration.UI_MODE_NIGHT_YES;
        bg=Color.parseColor(dark?"#0A0F1C":"#F1F5F9");card=Color.parseColor(dark?"#121C30":"#FFFFFF");fg=Color.parseColor(dark?"#F1F5F9":"#0F172A");muted=Color.parseColor(dark?"#94A3B8":"#475569");accent=Color.parseColor(dark?"#0E7490":"#0369A1");border=Color.parseColor(dark?"#22304A":"#CBD5E1");
        buttonBg=Color.parseColor(dark?"#1C2B48":"#EEF2F7");inputBg=Color.parseColor(dark?"#0C1322":"#F8FAFC");disabledBg=Color.parseColor(dark?"#182235":"#E7ECF2");disabledFg=Color.parseColor(dark?"#74849B":"#718196");accentInk=Color.parseColor(dark?"#38BDF8":"#0369A1");danger=Color.parseColor(dark?"#F87171":"#B91C1C");
        getWindow().setStatusBarColor(card);getWindow().setNavigationBarColor(card);
        if(!dark)getWindow().getDecorView().setSystemUiVisibility(View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR|View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR);
        LinearLayout root=column();root.setBackgroundColor(bg);
        LinearLayout header=new LinearLayout(this);header.setOrientation(LinearLayout.HORIZONTAL);header.setGravity(Gravity.CENTER_VERTICAL);header.setBackgroundColor(card);header.setPadding(dp(16),dp(10),dp(16),dp(10));
        ImageView logo=new ImageView(this);logo.setImageResource(R.drawable.syspulse_logo);logo.setContentDescription("Logo SysPulse");
        header.addView(logo,new LinearLayout.LayoutParams(dp(42),dp(42)));
        LinearLayout identity=column();LinearLayout.LayoutParams idp=new LinearLayout.LayoutParams(0,-2,1);idp.setMargins(dp(10),0,0,0);header.addView(identity,idp);
        TextView title=label("SysPulse Connect",19);title.setTypeface(null,1);title.setPadding(0,0,0,0);identity.addView(title);
        TextView subtitle=label("Kết nối LAN · v0.1.1",12);subtitle.setTextColor(muted);subtitle.setPadding(0,dp(2),0,0);identity.addView(subtitle);
        TextView badge=label("TEST",10);badge.setTextColor(accentInk);badge.setTypeface(null,1);badge.setGravity(Gravity.CENTER);badge.setBackground(round(inputBg,border,6));badge.setPadding(dp(7),dp(4),dp(7),dp(4));header.addView(badge);
        root.addView(header,new LinearLayout.LayoutParams(-1,-2));
        ScrollView scroll=new ScrollView(this);scroll.setFillViewport(true);scroll.setBackgroundColor(bg);
        root.addView(scroll,new LinearLayout.LayoutParams(-1,0,1));
        LinearLayout content=column();content.setPadding(dp(14),dp(8),dp(14),dp(12));scroll.addView(content);
        LinearLayout network=box(content,"Mạng kết nối","wifi");
        ip=new Spinner(this);ip.setBackground(round(inputBg,border,6));ip.setPadding(dp(9),0,dp(3),0);ip.setContentDescription("Chọn địa chỉ IPv4 mạng LAN");network.addView(ip,new LinearLayout.LayoutParams(-1,dp(44)));
        LinearLayout tabs=row(content);receiveTab=button(tabs,"Nhận file",false,"receive");sendTab=button(tabs,"Gửi file",false,"send");
        receiveCard=box(content,"Nhận file","receive");
        receiveHint=label("Mở phiên nhận để máy kia tìm thấy thiết bị.",13);receiveHint.setTextColor(muted);receiveCard.addView(receiveHint);
        receiveCode=label("Chưa mở phiên nhận",12);receiveCode.setVisibility(View.GONE);receiveCard.addView(receiveCode);
        shortCode=label("",16);shortCode.setTypeface(android.graphics.Typeface.MONOSPACE,1);shortCode.setTextIsSelectable(false);shortCode.setGravity(Gravity.CENTER);shortCode.setBackground(round(inputBg,border,6));shortCode.setVisibility(View.GONE);receiveCard.addView(shortCode,new LinearLayout.LayoutParams(-1,-2));
        LinearLayout r1=row(receiveCard);receive=button(r1,"Bắt đầu nhận",true,"receive");
        LinearLayout rCopy=row(receiveCard);copy=button(rCopy,"Sao chép",false,"copy");qr=button(rCopy,"Mã QR",false,"qr");
        sendCard=box(content,"Gửi file","send");
        LinearLayout sr=row(sendCard);find=button(sr,"Tìm thiết bị",false,"search");scan=button(sr,"Quét QR",false,"scan");
        TextView codeLabel=label("Mã ghép thiết bị",13);codeLabel.setTextColor(muted);sendCard.addView(codeLabel);
        sendCode=new EditText(this);sendCode.setTextColor(fg);sendCode.setHintTextColor(muted);sendCode.setTextSize(14);sendCode.setHint("Nhập mã ngắn hoặc mã SP1");sendCode.setSingleLine(false);sendCode.setMinLines(2);sendCode.setMaxLines(4);sendCode.setFilters(new android.text.InputFilter[]{new android.text.InputFilter.LengthFilter(1024)});sendCode.setBackground(round(inputBg,border,6));sendCode.setPadding(dp(10),dp(8),dp(10),dp(8));sendCard.addView(sendCode,new LinearLayout.LayoutParams(-1,dp(70)));
        selectedFile=label("Chưa chọn file",13);selectedFile.setTextColor(muted);sendCard.addView(selectedFile);
        LinearLayout select=row(sendCard);choose=button(select,"Chọn file",false,"folder");choose.setContentDescription("Chọn ảnh hoặc file");send=button(select,"Gửi file",true,"send");
        LinearLayout footer=column();footer.setBackgroundColor(card);footer.setPadding(dp(14),dp(6),dp(14),dp(7));
        LinearLayout footerRow=new LinearLayout(this);footerRow.setOrientation(LinearLayout.HORIZONTAL);footerRow.setGravity(Gravity.CENTER_VERTICAL);footer.addView(footerRow);
        status=label("Sẵn sàng · Chỉ truyền trong LAN",12);status.setTextColor(muted);status.setPadding(0,dp(4),dp(5),dp(4));footerRow.addView(status,new LinearLayout.LayoutParams(0,-2,1));
        stop=makeButton("Dừng",false,"stop");stop.setTextColor(stateText(danger));footerRow.addView(stop,new LinearLayout.LayoutParams(dp(94),dp(44)));
        progress=new ProgressBar(this,null,android.R.attr.progressBarStyleHorizontal);progress.setMax(100);progress.setProgressTintList(ColorStateList.valueOf(accent));footer.addView(progress,new LinearLayout.LayoutParams(-1,dp(8)));
        root.addView(footer,new LinearLayout.LayoutParams(-1,-2));
        setContentView(root);
        receiveTab.setOnClickListener(v->showPanel(true));sendTab.setOnClickListener(v->showPanel(false));showPanel(true);
        refreshAddresses();setBusy(false);
        receive.setOnClickListener(v->startReceive());copy.setOnClickListener(v->{String s=receiveCode.getText().toString();if(session!=null&&s.startsWith("SP1:")){((android.content.ClipboardManager)getSystemService(CLIPBOARD_SERVICE)).setPrimaryClip(ClipData.newPlainText("SysPulse pairing",s));status.setText("Chỉ chia sẻ mã với thiết bị tin cậy.");}});
        qr.setOnClickListener(v->showQr());find.setOnClickListener(v->findPeers());
        scan.setOnClickListener(v->{try{picker=true;new IntentIntegrator(this).setDesiredBarcodeFormats(IntentIntegrator.QR_CODE).setPrompt("Quét mã SysPulse của bên nhận").setBeepEnabled(false).setOrientationLocked(false).initiateScan();}catch(ActivityNotFoundException|SecurityException e){picker=false;status.setText("Không mở được camera; nhập mã trực tiếp.");}});
        choose.setOnClickListener(v->{Intent in=new Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE).setType("*/*").addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);try{picker=true;startActivityForResult(in,OPEN);}catch(ActivityNotFoundException|SecurityException e){picker=false;status.setText("Không mở được bộ chọn file.");}});
        send.setOnClickListener(v->startSend());stop.setOnClickListener(v->cancel());
    }
    private int dp(int n){return Math.round(n*getResources().getDisplayMetrics().density);}
    private LinearLayout column(){LinearLayout p=new LinearLayout(this);p.setOrientation(LinearLayout.VERTICAL);return p;}
    private TextView label(String s,int sp){TextView t=new TextView(this);t.setText(s);t.setTextColor(fg);t.setTextSize(sp);t.setPadding(0,dp(5),0,dp(5));return t;}
    private GradientDrawable round(int color,int line,int radius){GradientDrawable d=new GradientDrawable();d.setColor(color);d.setCornerRadius(dp(radius));d.setStroke(dp(1),line);return d;}
    private LinearLayout box(LinearLayout parent,String title,String icon){LinearLayout b=column();b.setBackground(round(card,border,8));b.setPadding(dp(12),dp(10),dp(12),dp(10));LinearLayout.LayoutParams p=new LinearLayout.LayoutParams(-1,-2);p.setMargins(0,dp(6),0,dp(6));parent.addView(b,p);TextView t=label(title,16);t.setTypeface(null,1);t.setCompoundDrawablePadding(dp(7));t.setCompoundDrawablesRelativeWithIntrinsicBounds(new Glyph(icon,ColorStateList.valueOf(accentInk)),null,null,null);b.addView(t);return b;}
    private LinearLayout row(LinearLayout p){LinearLayout r=new LinearLayout(this);r.setOrientation(LinearLayout.HORIZONTAL);p.addView(r,new LinearLayout.LayoutParams(-1,-2));return r;}
    private ColorStateList stateText(int normal){return new ColorStateList(new int[][]{new int[]{-android.R.attr.state_enabled},new int[]{android.R.attr.state_selected},new int[]{}},new int[]{disabledFg,Color.WHITE,normal});}
    private Drawable buttonBackground(boolean primary){
        StateListDrawable states=new StateListDrawable();
        states.addState(new int[]{-android.R.attr.state_enabled},round(disabledBg,border,6));
        states.addState(new int[]{android.R.attr.state_selected},round(accent,accent,6));
        states.addState(new int[]{},round(primary?accent:buttonBg,primary?accent:border,6));
        return new RippleDrawable(ColorStateList.valueOf(0x2538BDF8),states,null);
    }
    private Button makeButton(String text,boolean primary,String icon){Button b=new Button(this);b.setText(text);b.setAllCaps(false);b.setTextSize(13);b.setTypeface(null,1);b.setTextColor(stateText(primary?Color.WHITE:fg));b.setBackground(buttonBackground(primary));b.setStateListAnimator(null);b.setElevation(0);b.setMinHeight(0);b.setMinimumHeight(0);b.setMinWidth(0);b.setMinimumWidth(0);b.setGravity(Gravity.CENTER);b.setPadding(dp(8),dp(5),dp(8),dp(5));b.setCompoundDrawablePadding(dp(6));b.setCompoundDrawablesRelativeWithIntrinsicBounds(new Glyph(icon,stateText(primary?Color.WHITE:fg)),null,null,null);return b;}
    private Button button(LinearLayout row,String text,boolean primary,String icon){Button b=makeButton(text,primary,icon);LinearLayout.LayoutParams p=new LinearLayout.LayoutParams(0,dp(46),1);p.setMargins(dp(2),dp(4),dp(2),dp(4));row.addView(b,p);return b;}
    private void showPanel(boolean receiveMode){showingReceive=receiveMode;receiveCard.setVisibility(receiveMode?View.VISIBLE:View.GONE);sendCard.setVisibility(receiveMode?View.GONE:View.VISIBLE);receiveTab.setSelected(receiveMode);sendTab.setSelected(!receiveMode);}
    private final class Glyph extends Drawable{
        final String type;final ColorStateList colors;final Paint paint=new Paint(3);
        Glyph(String type,ColorStateList colors){this.type=type;this.colors=colors;}
        @Override public int getIntrinsicWidth(){return dp(18);}
        @Override public int getIntrinsicHeight(){return dp(18);}
        @Override public boolean isStateful(){return colors.isStateful();}
        @Override protected boolean onStateChange(int[] state){invalidateSelf();return true;}
        @Override public void setAlpha(int alpha){paint.setAlpha(alpha);invalidateSelf();}
        @Override public void setColorFilter(ColorFilter filter){paint.setColorFilter(filter);invalidateSelf();}
        @Override public int getOpacity(){return PixelFormat.TRANSLUCENT;}
        void stroke(Canvas c,float... a){Path p=new Path();p.moveTo(a[0],a[1]);for(int i=2;i<a.length;i+=2)p.lineTo(a[i],a[i+1]);c.drawPath(p,paint);}
        @Override public void draw(Canvas c){c.save();c.translate(getBounds().left,getBounds().top);c.scale(getBounds().width()/24f,getBounds().height()/24f);
            paint.setColor(colors.getColorForState(getState(),colors.getDefaultColor()));paint.setStyle(Paint.Style.STROKE);paint.setStrokeWidth(1.8f);paint.setStrokeCap(Paint.Cap.ROUND);paint.setStrokeJoin(Paint.Join.ROUND);
            switch(type){
                case "receive":stroke(c,12,3,12,15);stroke(c,7,10,12,15,17,10);stroke(c,4,15,4,21,20,21,20,15);break;
                case "send":stroke(c,3,11,21,3,14,21,10,14,3,11);stroke(c,10,14,21,3);break;
                case "copy":c.drawRoundRect(new RectF(8,8,20,21),2,2,paint);stroke(c,15,8,15,3,4,3,4,16,8,16);break;
                case "qr":for(int[] q:new int[][]{{3,3},{15,3},{3,15}}){c.drawRect(q[0],q[1],q[0]+6,q[1]+6,paint);c.drawPoint(q[0]+3,q[1]+3,paint);}stroke(c,15,15,18,15,18,21);stroke(c,21,15,21,18);stroke(c,15,19,15,21);break;
                case "scan":stroke(c,8,3,3,3,3,8);stroke(c,16,3,21,3,21,8);stroke(c,3,16,3,21,8,21);stroke(c,16,21,21,21,21,16);stroke(c,5,12,19,12);break;
                case "search":c.drawCircle(10.5f,10.5f,6.5f,paint);stroke(c,15.5f,15.5f,21,21);break;
                case "folder":stroke(c,3,20,3,5,10,5,13,8,21,8,21,20,3,20);break;
                case "wifi":c.drawArc(new RectF(1,3,23,21),218,104,false,paint);c.drawArc(new RectF(5,7,19,21),218,104,false,paint);c.drawArc(new RectF(9,11,15,21),218,104,false,paint);c.drawPoint(12,20,paint);break;
                case "chevron":stroke(c,6,9,12,15,18,9);break;
                case "stop":c.drawRoundRect(new RectF(5,5,19,19),2,2,paint);break;
            }c.restore();}
    }
    static int addressSelection(List<InetAddress> current,InetAddress previous,boolean initial){
        if(previous!=null){int n=current.indexOf(previous);return n<0?0:n+1;}
        return initial&&current.size()==1?1:0;
    }
    private void refreshAddresses(){
        InetAddress previous=local();List<InetAddress> current=Discovery.localAddresses();
        int selection=addressSelection(current,previous,!addressesInitialized);
        addressesInitialized=true;addresses=current;
        List<String> labels=new ArrayList<>();labels.add(addresses.isEmpty()?"Chưa có IPv4 LAN":"Chọn IPv4 LAN");
        for(InetAddress a:addresses)labels.add(a.getHostAddress());
        ArrayAdapter<String> adapter=new ArrayAdapter<String>(this,android.R.layout.simple_spinner_item,labels){
            @Override public View getView(int pos,View view,android.view.ViewGroup parent){TextView t=(TextView)super.getView(pos,view,parent);t.setTextColor(fg);t.setTextSize(14);t.setCompoundDrawablePadding(dp(7));t.setCompoundDrawablesRelativeWithIntrinsicBounds(null,null,new Glyph("chevron",ColorStateList.valueOf(muted)),null);return t;}
            @Override public View getDropDownView(int pos,View view,android.view.ViewGroup parent){TextView t=(TextView)super.getDropDownView(pos,view,parent);t.setTextColor(fg);t.setBackgroundColor(card);return t;}
        };adapter.setDropDownViewResource(android.R.layout.simple_spinner_dropdown_item);ip.setAdapter(adapter);ip.setSelection(selection);
    }
    private InetAddress local(){int n=ip.getSelectedItemPosition()-1;return n>=0&&n<addresses.size()?addresses.get(n):null;}
    private void setBusy(boolean busy){receiveTab.setEnabled(!busy);sendTab.setEnabled(!busy);receive.setEnabled(!busy);find.setEnabled(!busy);scan.setEnabled(!busy);choose.setEnabled(!busy);send.setEnabled(!busy);ip.setEnabled(!busy);sendCode.setEnabled(!busy);stop.setEnabled(busy);boolean code=busy&&receiveCode.getText().toString().startsWith("SP1:");copy.setEnabled(code);qr.setEnabled(code);shortCode.setVisibility(code?View.VISIBLE:View.GONE);receiveHint.setText(code?"Đang chờ kết nối · Mã dùng một lần":"Mở phiên nhận để máy kia tìm thấy thiết bị.");}
    private void confirm(String msg,Runnable yes){new AlertDialog.Builder(this).setTitle("Xác nhận").setMessage(msg).setNegativeButton("Hủy",null).setPositiveButton("Đồng ý",(d,w)->yes.run()).show();}
    private interface Work{String go(TransferProtocol.Cancel c)throws Exception;}
    private void run(Work work){
        if(session!=null)return;TransferProtocol.Cancel c=new TransferProtocol.Cancel();session=c;setBusy(true);progress.setProgress(0);
        worker.execute(()->{String result;try{result=work.go(c);}catch(Exception e){result=c.cancelled.get()?"Đã dừng.":"Chưa hoàn tất. Kiểm tra mạng, mã ghép, quyền và dung lượng.";}finally{c.stop();}
            String text=result;runOnUiThread(()->{if(closing||session!=c)return;if(qrDialog!=null)qrDialog.dismiss();session=null;receiveCode.setText("Chưa mở phiên nhận");shortCode.setText("");copy.setEnabled(false);qr.setEnabled(false);status.setText(text);setBusy(false);});
        });
    }
    private void report(long n,long total){runOnUiThread(()->{if(!closing&&session!=null)progress.setProgress(total<=0?0:(int)Math.min(100,100.0*n/total));});}
    private void cancel(){if(session!=null)session.stop();if(decision!=null)decision.complete(false);if(saveDecision!=null)saveDecision.complete(null);if(activeDialog!=null)activeDialog.dismiss();if(qrDialog!=null)qrDialog.dismiss();}
    private WifiManager.MulticastLock multicast(){try{WifiManager w=(WifiManager)getApplicationContext().getSystemService(WIFI_SERVICE);WifiManager.MulticastLock lock=w.createMulticastLock("SysPulseConnect-foreground");lock.setReferenceCounted(false);lock.acquire();return lock;}catch(Exception e){return null;}}
    private void findPeers(){
        refreshAddresses();InetAddress a=local();if(a==null){status.setText("Kết nối Wi-Fi riêng và chọn IPv4 LAN.");return;}
        selectedPeer=null;status.setText("Đang tìm phiên nhận trong cùng mạng...");
        run(c->{WifiManager.MulticastLock lock=multicast();try{List<Discovery.Peer> peers=Discovery.find(a,c);
            runOnUiThread(()->{if(closing||session!=c)return;String[] names=peers.stream().map(Object::toString).toArray(String[]::new);
                new AlertDialog.Builder(this).setTitle("Thiết bị tìm thấy (chưa xác minh)").setItems(names,(d,n)->{selectedPeer=peers.get(n);status.setText("Đã chọn "+selectedPeer+"; nhập mã trực tiếp từ máy nhận.");}).setNegativeButton("Dùng mã trực tiếp",null).show();});
            return peers.size()+" thiết bị · vẫn phải có mã ghép.";
        }finally{if(lock!=null&&lock.isHeld())lock.release();}});
    }
    private void startSend(){
        Uri uri=chosen;String name=filename,code=sendCode.getText().toString().trim();Discovery.Peer peer=selectedPeer;
        if(uri==null||code.isEmpty()){status.setText("Chọn file và nhập hoặc quét mã bên nhận.");return;}
        final TransferProtocol.Ticket ticket;
        try{
            if(code.startsWith("SP1:")){ticket=TransferProtocol.parse(code,false);if(peer!=null&&(!peer.ip.equals(ticket.ip)||peer.port!=ticket.port||!TransferProtocol.equalsHex(peer.fp,ticket.fp)))throw new IOException();}
            else{if(peer==null)throw new IOException();ticket=TransferProtocol.shortTicket(peer,code,false);}
            if(!TransferProtocol.validName(name))throw new IOException();
        }catch(Exception e){status.setText("Mã không khớp hoặc file không hợp lệ; thử quét mã SP1.");return;}
        confirm("Gửi "+name+" tới thiết bị đã ghép? Chỉ tiếp tục nếu mã đến từ bên nhận tin cậy.",()->run(c->{
            File temp=File.createTempFile("connect-",".part",getCacheDir());
            try(InputStream input=getContentResolver().openInputStream(uri);OutputStream out=new FileOutputStream(temp)){
                if(input==null)throw new IOException();c.add(input);long total=0;byte[] buf=new byte[65536];int n;
                try{while((n=input.read(buf))!=-1){c.check();total+=n;if(total>TransferProtocol.MAX)throw new IOException();out.write(buf,0,n);}}finally{c.remove(input);}
            }catch(Exception e){temp.delete();throw e;}
            try{TransferProtocol.send(ticket,temp,name,this::report,c,false);runOnUiThread(()->{sendCode.setText("");progress.setProgress(100);});return "Đã gửi; bên nhận xác minh SHA-256.";}
            finally{temp.delete();}
        }));
    }
    private void startReceive(){
        refreshAddresses();InetAddress local=local();if(local==null){status.setText("Kết nối Wi-Fi riêng và chọn IPv4 LAN.");return;}
        confirm("Mở phiên nhận một file trong 5 phút chờ ghép? Chỉ chia sẻ mã với thiết bị tin cậy.",()->run(c->{
            try(TransferProtocol.Receiver receiver=new TransferProtocol.Receiver(local,false)){
                String code=receiver.ticket.encode(),shortText=receiver.shortCode();
                runOnUiThread(()->{if(session==c&&!closing){receiveCode.setText(code);shortCode.setText("Mã ngắn: "+shortText);setBusy(true);status.setText("Đang chờ bên gửi · mã dùng một lần");}});
                TransferProtocol.Cancel advert=new TransferProtocol.Cancel();WifiManager.MulticastLock lock=multicast();
                Thread t=new Thread(()->{try{Discovery.advertise(receiver.ticket,advert);}catch(Exception ignored){}},"connect-discovery");t.start();
                try{
                    boolean ok=receiver.receive(getCacheDir(),(name,size)->askReceive(c,name,size),(verified,name)->saveVerified(c,verified,name),this::report,c);
                    return ok?"Đã nhận và lưu file đã xác minh.":"Đã từ chối nhận file.";
                }finally{advert.stop();t.join(1000);if(lock!=null&&lock.isHeld())lock.release();}
            }
        }));
    }
    private boolean askReceive(TransferProtocol.Cancel c,String name,long size)throws Exception{
        CompletableFuture<Boolean> f=new CompletableFuture<>();decision=f;
        runOnUiThread(()->{if(closing||c.cancelled.get()){f.complete(false);return;}
            activeDialog=new AlertDialog.Builder(this).setTitle("Nhận file?").setMessage(name+"\n"+size+" byte\nChỉ nhận từ thiết bị tin cậy.")
                .setNegativeButton("Từ chối",(d,w)->f.complete(false)).setPositiveButton("Nhận",(d,w)->f.complete(true)).setOnCancelListener(d->f.complete(false)).create();activeDialog.show();});
        try{return f.get(120,TimeUnit.SECONDS);}finally{decision=null;runOnUiThread(()->{if(activeDialog!=null){activeDialog.dismiss();activeDialog=null;}});}
    }
    private void saveVerified(TransferProtocol.Cancel c,File verified,String name)throws Exception{
        CompletableFuture<Uri> f=new CompletableFuture<>();saveDecision=f;
        runOnUiThread(()->{if(closing||c.cancelled.get()){f.complete(null);return;}status.setText("SHA-256 đúng. Chọn nơi lưu file.");Intent in=new Intent(Intent.ACTION_CREATE_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE).setType("application/octet-stream").putExtra(Intent.EXTRA_TITLE,name).addFlags(Intent.FLAG_GRANT_WRITE_URI_PERMISSION);try{picker=true;startActivityForResult(in,SAVE);}catch(ActivityNotFoundException|SecurityException e){picker=false;f.complete(null);status.setText("Không mở được bộ chọn nơi lưu.");}});
        Uri uri;try{uri=f.get(120,TimeUnit.SECONDS);}finally{saveDecision=null;}
        if(uri==null||!"content".equals(uri.getScheme()))throw new IOException("Save cancelled");
        // ACTION_CREATE_DOCUMENT creates a new document. Clean up only that document if the transfer fails.
        try{
            c.check();
            try(InputStream in=new FileInputStream(verified);OutputStream out=getContentResolver().openOutputStream(uri,"w")){
                if(out==null)throw new IOException();c.add(out);byte[] b=new byte[65536];int n;
                try{while((n=in.read(b))!=-1){c.check();out.write(b,0,n);}c.check();out.flush();c.check();}finally{c.remove(out);}
            }
            c.check();
        }catch(Exception e){try{android.provider.DocumentsContract.deleteDocument(getContentResolver(),uri);}catch(Exception ignored){}throw e;}
    }
    private void showQr(){
        String code=receiveCode.getText().toString();if(session==null||!code.startsWith("SP1:"))return;
        try{BitMatrix m=new MultiFormatWriter().encode(code,BarcodeFormat.QR_CODE,dp(280),dp(280));
            Bitmap image=Bitmap.createBitmap(m.getWidth(),m.getHeight(),Bitmap.Config.ARGB_8888);
            int[] pixels=new int[m.getWidth()*m.getHeight()];for(int y=0;y<m.getHeight();y++)for(int x=0;x<m.getWidth();x++)pixels[y*m.getWidth()+x]=m.get(x,y)?Color.BLACK:Color.WHITE;
            image.setPixels(pixels,0,m.getWidth(),0,0,m.getWidth(),m.getHeight());ImageView view=new ImageView(this);view.setImageBitmap(image);
            AlertDialog dlg=new AlertDialog.Builder(this).setTitle("Mã ghép một lần").setView(view).setPositiveButton("Đóng",null).create();qrDialog=dlg;dlg.setOnDismissListener(d->{qrDialog=null;image.recycle();});dlg.show();
        }catch(Exception e){status.setText("Không tạo được QR; sao chép mã.");}
    }
    @Override protected void onActivityResult(int request,int result,Intent data){
        super.onActivityResult(request,result,data);picker=false;
        if(request==OPEN){if(result==RESULT_OK&&data!=null){chosen=data.getData();filename="";try(Cursor cur=getContentResolver().query(chosen,new String[]{OpenableColumns.DISPLAY_NAME},null,null,null)){if(cur!=null&&cur.moveToFirst())filename=cur.getString(0);}catch(Exception ignored){}if(!TransferProtocol.validName(filename)){chosen=null;filename="";}selectedFile.setText(chosen==null?"Tên file không hợp lệ":filename);}return;}
        if(request==SAVE){CompletableFuture<Uri> f=saveDecision;Uri uri=result==RESULT_OK&&data!=null?data.getData():null;
            boolean handed=f!=null&&f.complete(uri);
            if(!handed&&uri!=null&&"content".equals(uri.getScheme())){
                try{android.provider.DocumentsContract.deleteDocument(getContentResolver(),uri);}catch(Exception ignored){}
            }
            return;}
        IntentResult scanned=IntentIntegrator.parseActivityResult(request,result,data);if(scanned!=null&&scanned.getContents()!=null){try{TransferProtocol.parse(scanned.getContents(),false);selectedPeer=null;sendCode.setText(scanned.getContents());status.setText("Đã đọc mã. Chọn file và xác nhận gửi.");}catch(Exception e){status.setText("Không phải mã ghép SP1 hợp lệ.");}}
    }
    @Override protected void onStop(){super.onStop();if(!picker)cancel();}
    @Override protected void onDestroy(){closing=true;cancel();worker.shutdownNow();super.onDestroy();}
}
