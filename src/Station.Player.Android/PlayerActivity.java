// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
package com.station1147.player;

import android.app.*;
import android.content.*;
import android.graphics.*;
import android.graphics.drawable.GradientDrawable;
import android.net.Uri;
import android.os.*;
import android.security.keystore.*;
import android.text.InputType;
import android.view.*;
import android.widget.*;
import org.json.*;
import java.io.*;
import java.net.*;
import java.nio.charset.StandardCharsets;
import java.security.*;
import java.util.*;
import java.util.concurrent.*;
import javax.crypto.*;
import javax.crypto.spec.GCMParameterSpec;

public class PlayerActivity extends Activity {
 private static final int INK=0xff1d1d1f,MUTED=0xff606066,BLUE=0xff0066d6,GREEN=0xff005ebd,WHITE=0xffffffff,BG=0xfff5f5f7,SOFT=0xffe7f1ff;
 private static final String COOKIE="__Host-station1147=",KEY="Station1147Native",DEFAULT="https://station.example.org";
 private static final String[] TITLES={"服务器","实时玩家","玩家目录","封禁记录","管理时长","游戏日志","操作记录","登录设备","全局封禁","申诉记录"};
 private final Handler ui=new Handler(Looper.getMainLooper());
 private final ExecutorService pool=Executors.newSingleThreadExecutor();
 private SharedPreferences prefs;
 private String site,token="",scope="",term="",verifier="";
 private boolean keep,busy,visible;
 private int page=0,days=7,offset=0;
 private long renewed,started;
 private JSONObject me;
 private LinearLayout root,content,options;
 private TextView status,heading;
 private ScrollView scroll;
 private EditText address,email,password,otp;
 private Spinner role;
 private CheckBox remember;
 private Button login;
 private int dp(int v){return Math.round(v*getResources().getDisplayMetrics().density);}
 private GradientDrawable frost(int radius){return bg(BLUE,radius);}
 private class Glyph extends android.graphics.drawable.Drawable {
   int index;Paint pen=new Paint(Paint.ANTI_ALIAS_FLAG);
   Glyph(int i,int color){index=i;pen.setColor(color);pen.setStyle(Paint.Style.STROKE);pen.setStrokeWidth(1.8f);pen.setStrokeCap(Paint.Cap.ROUND);setBounds(0,0,dp(20),dp(20));}
   public void draw(Canvas c){
     int save=c.save();c.scale(dp(20)/24f,dp(20)/24f);
     if(index==0){for(int y:new int[]{3,14}){c.drawRoundRect(2,y,22,y+7,2,2,pen);c.drawLine(6,y+3.5f,8,y+3.5f,pen);}}
     else if(index==1){c.drawCircle(12,7,4,pen);c.drawArc(3,14,21,28,180,180,false,pen);}
     else if(index==2){c.drawCircle(10,10,7,pen);c.drawLine(15,15,21,21,pen);}
     else if(index==3){c.drawCircle(12,12,9,pen);c.drawLine(6,6,18,18,pen);}
     else if(index==9){c.drawRoundRect(3,3,21,19,4,4,pen);c.drawLine(7,8,16,8,pen);c.drawLine(7,13,12,13,pen);}
     else for(int x:new int[]{3,14})for(int y:new int[]{3,14})c.drawRoundRect(x,y,x+7,y+7,2,2,pen);
     c.restoreToCount(save);
   }
   public int getOpacity(){return PixelFormat.TRANSLUCENT;}
   public void setAlpha(int a){pen.setAlpha(a);}
   public void setColorFilter(ColorFilter f){pen.setColorFilter(f);}
 }
 private LinearLayout dock;
 private String banFilter="";
 private boolean canAppeal(){
   if("owner".equals(s(me,"role")))return true;
   JSONArray keys=me.optJSONArray("granted");
   if(member()&&keys!=null)for(int i=0;i<keys.length();i++)if("appeal.submit".equals(keys.optString(i)))return true;
   return false;
 }
 private void dockButtons(int n,LinearLayout tabs){
   ArrayList<String> labels=new ArrayList<>();LinkedHashMap<Integer,Button> pages=new LinkedHashMap<>();
   for(int j=0;j<tabs.getChildCount();j++){Button t=(Button)tabs.getChildAt(j);pages.put((int)t.getTag(),t);labels.add(t.getText().toString());}
   dock.removeAllViews();int active=n;
   for(int k:new int[]{0,1,2,3,9,-1}){
     if(k!=-1&&(!pages.containsKey(k)||dock.getChildCount()>=4))continue;
     if(k==-1&&dock.getChildCount()==pages.size())break;
     boolean sel=k==active||k==-1&&active>=4;
     String label=k==-1?"更多":k==0?"游戏服":k==1?"玩家":k==2?"目录":k==3?"封禁":"申诉";
     Button b=button(dock,sel?label:"",sel,()->{
       if(busy)return;
       if(k!=-1)pages.get(k).performClick();
       else new AlertDialog.Builder(this).setTitle("全部功能").setItems(labels.toArray(new String[0]),(d,i)->tabs.getChildAt(i).performClick()).show();
     });
     b.setStateListAnimator(null);b.setElevation(0);b.setContentDescription(label);b.setSelected(sel);b.setTextSize(13);b.setSingleLine();b.setPadding(dp(10),0,dp(6),0);
     b.setCompoundDrawables(new Glyph(k,sel?WHITE:INK),null,null,null);b.setCompoundDrawablePadding(sel?dp(4):0);b.setGravity(Gravity.CENTER);
     b.setBackground(sel?frost(26):bg(WHITE,24));
     b.setLayoutParams(new LinearLayout.LayoutParams(0,dp(48),sel?2f:1f));
     b.addOnLayoutChangeListener((v,l,t,r,bottom,ol,ot,or,ob)->{
       if(r-l==or-ol)return;
       int pad=Math.max(0,(r-l-dp(20)-(sel?dp(4)+(int)b.getPaint().measureText(label):0))/2);
       b.setPaddingRelative(pad,0,pad,0);
     });
     if(sel){b.setScaleX(.85f);b.setScaleY(.85f);b.animate().scaleX(1).scaleY(1).setDuration(260).setInterpolator(new android.view.animation.OvershootInterpolator(1.4f));active=-2;}
   }
 }
 private Evidence editor;
 private static Bitmap decode(byte[] data,int target)throws IOException{
   BitmapFactory.Options o=new BitmapFactory.Options();o.inJustDecodeBounds=true;
   BitmapFactory.decodeByteArray(data,0,data.length,o);
   if(o.outWidth<=0||o.outHeight<=0||o.outWidth>8192||o.outHeight>8192||(long)o.outWidth*o.outHeight>8000000||
      !("image/png".equals(o.outMimeType)||"image/jpeg".equals(o.outMimeType)))throw new IOException();
   o.inJustDecodeBounds=false;o.inSampleSize=1;
   while(Math.max(o.outWidth,o.outHeight)/o.inSampleSize>target)o.inSampleSize*=2;
   Bitmap b=BitmapFactory.decodeByteArray(data,0,data.length,o);
   if(b==null)throw new IOException();return b;
 }
 private void preview(byte[] data){
   try{
     ImageView image=new ImageView(this);image.setImageBitmap(decode(data,2400));image.setScaleType(ImageView.ScaleType.FIT_CENTER);
     new AlertDialog.Builder(this).setView(image).setPositiveButton("关闭",null).show();
   }catch(IOException e){Toast.makeText(this,"无法显示截图",Toast.LENGTH_LONG).show();}
 }
 private byte[] readShot(Uri uri)throws IOException{
   try(InputStream input=getContentResolver().openInputStream(uri);ByteArrayOutputStream buf=new ByteArrayOutputStream()){
     if(input==null)throw new IOException();
     byte[] chunk=new byte[16384];int n;
     while((n=input.read(chunk))!=-1){if(buf.size()+n>2097152)return null;buf.write(chunk,0,n);}
     return buf.toByteArray();
   }
 }
 private byte[] fitShot(Uri uri)throws IOException{
   BitmapFactory.Options opt=new BitmapFactory.Options();opt.inJustDecodeBounds=true;
   try(InputStream s=getContentResolver().openInputStream(uri)){BitmapFactory.decodeStream(s,null,opt);}
   if(opt.outWidth<1||opt.outHeight<1)throw new IOException("无法解码");
   if(!Arrays.asList("image/png","image/jpeg","image/webp","image/heif","image/heic").contains(opt.outMimeType))
     throw new IOException("不支持该格式");
   opt.inSampleSize=1;opt.inJustDecodeBounds=false;
   while((long)opt.outWidth*opt.outHeight/opt.inSampleSize/opt.inSampleSize>6000000||Math.max(opt.outWidth,opt.outHeight)/opt.inSampleSize>6500)opt.inSampleSize*=2;
   Bitmap pic;
   try(InputStream s=getContentResolver().openInputStream(uri)){pic=BitmapFactory.decodeStream(s,null,opt);}
   if(pic==null)throw new IOException("无法解码");
   try{
     if(pic.hasAlpha()){
       Bitmap flat=Bitmap.createBitmap(pic.getWidth(),pic.getHeight(),Bitmap.Config.ARGB_8888);
       Canvas canvas=new Canvas(flat);canvas.drawColor(Color.WHITE);canvas.drawBitmap(pic,0,0,null);pic.recycle();pic=flat;
     }
     for(int q:new int[]{94,86,75,60,45}){
       ByteArrayOutputStream jpg=new ByteArrayOutputStream();
       if(pic.compress(Bitmap.CompressFormat.JPEG,q,jpg)&&jpg.size()<=2097152)return jpg.toByteArray();
     }
     throw new IOException("压缩后仍超过 2 MiB");
   }finally{pic.recycle();}
 }
 private class Evidence{
   final ArrayList<byte[]> files=new ArrayList<>();final TextView hint;final Button pick,undo;final LinearLayout previews=box(true);
   Evidence(LinearLayout parent){
     pick=button(parent,"添加截图",false,()->{
       if(busy)return;
       Intent intent=new Intent(Intent.ACTION_OPEN_DOCUMENT).setType("image/*").addCategory(Intent.CATEGORY_OPENABLE)
         .putExtra(Intent.EXTRA_MIME_TYPES,new String[]{"image/png","image/jpeg","image/webp","image/heic","image/heif"}).putExtra(Intent.EXTRA_ALLOW_MULTIPLE,true);
       try{startActivityForResult(intent,633);}catch(ActivityNotFoundException e){Toast.makeText(PlayerActivity.this,"设备缺少文件选择器",Toast.LENGTH_LONG).show();}
     });
     undo=button(parent,"撤销移除",false,()->{});undo.setVisibility(View.GONE);
     hint=txt(parent,"",12,MUTED,false);strip(parent,previews).setHorizontalScrollBarEnabled(true);update("");
   }
   void update(String message){
     pick.setText("＋ 添加截图    "+files.size()+" / 10");pick.setEnabled(files.size()<10);
     hint.setText(message.isEmpty()?"选填 · 大图自动压缩，点图放大，左右滑动查看更多":message);
   }
   void append(byte[] data,Bitmap icon){
     files.add(data);LinearLayout tile=add(previews,box(false),8,false);ImageView img=new ImageView(PlayerActivity.this);
     img.setImageBitmap(icon);img.setScaleType(ImageView.ScaleType.CENTER_CROP);img.setBackground(bg(BG,10));img.setClipToOutline(true);img.setContentDescription("预览截图");img.setOnClickListener(v->preview(data));
     FrameLayout stack=add(tile,new FrameLayout(PlayerActivity.this),0,false);
     stack.addView(img,new FrameLayout.LayoutParams(dp(92),dp(92)));
     TextView remove=new TextView(PlayerActivity.this);remove.setText("×");remove.setTextSize(21);remove.setTextColor(WHITE);remove.setGravity(Gravity.CENTER);remove.setBackground(new android.graphics.drawable.InsetDrawable(bg(0xd91d1d1f,14),dp(12),dp(4),dp(4),dp(12)));remove.setPadding(dp(12),dp(4),dp(4),dp(12));remove.setContentDescription("移除截图");remove.setClickable(true);
     remove.setOnClickListener(v->{
       if(busy)return;
       int index=files.indexOf(data);if(index<0)return;
       files.remove(index);previews.removeView(tile);update("");
       undo.setVisibility(View.VISIBLE);
       undo.setOnClickListener(u->{
         if(busy||files.size()>=10)return;
         files.add(index,data);previews.addView(tile,index);update("");
         undo.setVisibility(View.GONE);undo.setOnClickListener(null);
       });
     });
     stack.addView(remove,new FrameLayout.LayoutParams(dp(44),dp(44),Gravity.TOP|Gravity.END));
   }
 }
 protected void onActivityResult(int code,int result,Intent intent){
   super.onActivityResult(code,result,intent);
   Evidence edit=editor;if(code!=633||result!=RESULT_OK||edit==null||intent==null)return;
   if(busy){edit.update("请稍后重新选择");return;}
   ClipData clip=intent.getClipData();int count=clip==null?1:clip.getItemCount();
   edit.undo.setVisibility(View.GONE);edit.undo.setOnClickListener(null);
   edit.pick.setEnabled(false);edit.hint.setText("正在读取…");
   final int size=edit.files.size();
   run(()->{
     ArrayList<byte[]> files=new ArrayList<>(edit.files);ArrayList<Bitmap> thumbs=new ArrayList<>();
     ArrayList<String> notes=new ArrayList<>();
     for(int i=0;i<count;i++){
       String title="本次第 "+(i+1)+" 张";
       if(files.size()>=10){notes.add("已选满 10 张，剩余 "+(count-i)+" 张未添加");break;}
       if(i>=40){notes.add("选择过多，请分批添加");break;}
       Uri uri=clip==null?intent.getData():clip.getItemAt(i).getUri();
       if(uri==null||!"content".equals(uri.getScheme())){notes.add(title+"无法读取，请从相册重新选择");continue;}
       try{
         byte[] data=readShot(uri);Bitmap icon=null;boolean fit=false;
         if(data!=null)try{icon=decode(data,260);}catch(IOException ignored){}
         if(icon==null){data=fitShot(uri);icon=decode(data,260);fit=true;}
         int duplicate=-1;
         for(int j=0;j<files.size();j++)if(Arrays.equals(files.get(j),data)){duplicate=j;break;}
         if(duplicate>=0){notes.add(title+"与已选第 "+(duplicate+1)+" 张重复");icon.recycle();continue;}
         if(fit)notes.add(title+"已自动转为 JPG，原图未改动");
         thumbs.add(icon);files.add(data);
       }catch(IOException ex){
         String msg=ex.getMessage();notes.add(title+("无法解码".equals(msg)||"不支持该格式".equals(msg)||"压缩后仍超过 2 MiB".equals(msg)?msg:"读取失败，请重新选择"));
       }catch(Exception ex){notes.add(title+"无法读取，请从相册重新选择");}
     }
     return ()->{
       if(edit!=editor)return;
       for(int j=size;j<files.size();j++)edit.append(files.get(j),thumbs.get(j-size));
       edit.update(String.join("\n",notes));
     };
   });
 }
 private void recordAction(LinearLayout row,JSONObject r,boolean remove,LinearLayout tabs){
   button(row,remove?"删除误判记录":"提交申诉",false,()->{
     if(busy)return;
     ScrollView scrollBox=new ScrollView(this);LinearLayout form=box(false);scrollBox.addView(form);form.setPadding(dp(20),dp(8),dp(20),dp(4));
     txt(form,remove?"将解除对应处罚并移除同批记录，审计保留。":s(r,"original"),14,MUTED,false);
     EditText why=new EditText(this);why.setHint(remove?"误判原因":"申诉理由");why.setTextColor(INK);why.setHintTextColor(MUTED);why.setTextSize(16);why.setBackground(bg(BG,12));why.setPadding(dp(12),dp(10),dp(12),dp(10));why.setGravity(Gravity.TOP|Gravity.START);why.setMinLines(3);why.setMaxLines(5);add(form,why,4,false);
     why.setFilters(new android.text.InputFilter[]{new android.text.InputFilter.LengthFilter(remove?500:2000)});
     Evidence evidence=remove?null:new Evidence(form);editor=evidence;
     TextView error=txt(form,"",13,0xffb32145,false);
     AlertDialog d=new AlertDialog.Builder(this).setTitle(player(r)).setView(scrollBox).setNegativeButton("取消",null).setPositiveButton(remove?"确认删除":"提交中心复核",null).create();
     d.setOnDismissListener(unused->{if(editor==evidence)editor=null;});
     String request=UUID.randomUUID().toString();d.setCanceledOnTouchOutside(false);d.show();
     LinearLayout discard=add(form,box(true),4,false);discard.setVisibility(View.GONE);
     button(discard,"继续编辑",false,()->{discard.setVisibility(View.GONE);error.setText("");why.requestFocus();});
     button(discard,"放弃草稿",false,()->{if(!busy)d.dismiss();});
     Runnable cancel=()->{
       if(busy)return;
       if(why.length()==0&&(evidence==null||evidence.files.isEmpty())){d.dismiss();return;}
       error.setText("关闭会清除当前草稿和已选截图。");discard.setVisibility(View.VISIBLE);
       scrollBox.post(()->scrollBox.fullScroll(View.FOCUS_DOWN));
     };
     d.getButton(-2).setOnClickListener(v->cancel.run());
     d.setOnKeyListener((dialog,key,event)->{if(key!=android.view.KeyEvent.KEYCODE_BACK)return false;if(event.getAction()==android.view.KeyEvent.ACTION_UP)cancel.run();return true;});
     d.getButton(-2).setTextColor(MUTED);d.getButton(-1).setTextColor(remove?0xffbc2020:BLUE);
     if(d.getWindow()!=null)d.getWindow().setBackgroundDrawable(bg(WHITE,20));
     d.getButton(-1).setOnClickListener(v->{
       if(busy)return;
       String t=why.getText().toString().trim();if(t.isEmpty()){why.setError("请填写理由");return;}
       ArrayList<byte[]> files=remove?null:new ArrayList<>(evidence.files);
       error.setText("正在提交…");
       run(()->{
        try{
         if(remove)call("penalty-remove",obj("penaltyId",s(r,"id"),"player",s(r,"player"),"reason",t));
         else send("ban-appeal",obj("penaltyId",s(r,"id"),"server",s(r,"server_id"),"requestId",request,"body",t),files);
        }catch(Expired ex){ui.post(d::dismiss);throw ex;}
        catch(Exception ex){return ()->error.setText(ex instanceof IOException?"网络错误，请重试":ex.getMessage());}
        return ()->{d.dismiss();if(remove)load(true);else open(9,tabs);};
       });
     });
   });
 }
 private void directory(JSONObject r){
   LinearLayout tile=card(content,WHITE);tile.setOrientation(0);tile.setGravity(Gravity.CENTER_VERTICAL);
   LinearLayout details=add(tile,box(false),8,true);txt(details,player(r),16,INK,true).setTextIsSelectable(true);
   txt(details,s(r,"server_name")+"   最近出现 "+date(r,"last_seen"),13,MUTED,false);
   LinearLayout stats=add(tile,box(false),0,false);stats.setGravity(Gravity.END);
   txt(stats,"警告  "+val(r,"warnings","—"),13,MUTED,true);txt(stats,"封禁  "+val(r,"bans","—"),13,MUTED,true);
 }
 private LinearLayout tabs;
 private GradientDrawable bg(int color,int radius){GradientDrawable d=new GradientDrawable();d.setCornerRadius(dp(radius));d.setColor(color);return d;}
 private LinearLayout box(boolean row){LinearLayout l=new LinearLayout(this);l.setOrientation(row?0:1);if(row)l.setGravity(Gravity.CENTER_VERTICAL);return l;}
 private <T extends View>T add(LinearLayout p,T x,int gap,boolean flex){
   boolean row=p.getOrientation()==0;
   LinearLayout.LayoutParams l=new LinearLayout.LayoutParams(row?(flex?0:-2):-1,!row&&flex?0:-2,flex?1:0);
   if(row)l.setMarginEnd(dp(gap));else l.topMargin=dp(gap);p.addView(x,l);return x;
 }
 private TextView txt(LinearLayout p,String s,int size,int color,boolean bold){
   TextView t=new TextView(this);t.setText(s);t.setTextSize(size);t.setTextColor(color);if(bold)t.setTypeface(Typeface.DEFAULT_BOLD);t.setPadding(0,dp(3),0,dp(3));return add(p,t,0,false);
 }
 private Button button(LinearLayout p,String s,boolean primary,Runnable action){
   Button b=new Button(this);b.setText(s);b.setAllCaps(false);b.setTextSize(14);b.setTextColor(primary?WHITE:BLUE);b.setBackground(primary?frost(25):bg(SOFT,22));b.setMinWidth(0);b.setMinimumWidth(0);b.setPadding(dp(14),dp(8),dp(14),dp(8));b.setMinimumHeight(dp(48));b.setStateListAnimator(null);b.setOnClickListener(v->{b.setScaleX(.96f);b.setScaleY(.96f);b.animate().scaleX(1).scaleY(1).setDuration(150);action.run();});return add(p,b,7,false);
 }
 private EditText field(LinearLayout p,String hint,int type){
   EditText e=new EditText(this);e.setSingleLine();e.setHint(hint);e.setInputType(type);e.setHintTextColor(MUTED);e.setTextColor(INK);e.setTextSize(15);e.setBackground(bg(BG,15));e.setPadding(dp(12),dp(13),dp(12),dp(13));e.setSaveEnabled(false);return add(p,e,8,p.getOrientation()==0);
 }
 private Spinner choose(LinearLayout p,String[] choices,int selected){
   Spinner s=new Spinner(this);ArrayAdapter<String> a=new ArrayAdapter<>(this,android.R.layout.simple_spinner_item,choices);a.setDropDownViewResource(android.R.layout.simple_spinner_dropdown_item);
   s.setAdapter(a);s.setMinimumHeight(dp(44));s.setSelection(selected);return add(p,s,5,p.getOrientation()==0);
 }
 private void onChoice(Spinner spinner,java.util.function.IntConsumer change){
   spinner.setOnItemSelectedListener(new AdapterView.OnItemSelectedListener(){
     int last=spinner.getSelectedItemPosition();
     public void onNothingSelected(AdapterView<?> parent){}
     public void onItemSelected(AdapterView<?> parent,View v,int i,long id){if(i==last)return;if(busy){spinner.setSelection(last);return;}last=i;change.accept(i);}
   });
 }
 private LinearLayout card(LinearLayout p,int color){LinearLayout l=box(false);l.setBackground(bg(color,16));l.setPadding(dp(16),dp(13),dp(16),dp(13));return add(p,l,10,false);}
 private LinearLayout actionRow(String title,String detail,String tail){
   LinearLayout tile=card(content,WHITE);
   android.content.res.Configuration config=getResources().getConfiguration();
   boolean wide=config.screenWidthDp>=360&&config.fontScale<=1.2f;
   if(wide){tile.setOrientation(0);tile.setGravity(Gravity.CENTER_VERTICAL);}
   LinearLayout info=add(tile,box(false),wide?8:0,wide);
   txt(info,title,16,INK,true).setTextIsSelectable(true);
   txt(info,detail,14,MUTED,false).setTextIsSelectable(true);
   if(!tail.isEmpty())txt(info,tail,14,GREEN,true);
   LinearLayout actions=add(tile,box(false),0,false);actions.setGravity(Gravity.END);return actions;
 }
 private LinearLayout item(String title,String detail,String tail){
   LinearLayout l=card(content,WHITE);txt(l,title,17,INK,true).setTextIsSelectable(true);txt(l,detail,14,MUTED,false).setTextIsSelectable(true);
   if(!tail.isEmpty())txt(l,tail,14,GREEN,true);return l;
 }
 private HorizontalScrollView strip(LinearLayout p,LinearLayout line){HorizontalScrollView s=new HorizontalScrollView(this);s.setHorizontalScrollBarEnabled(false);s.addView(line);return add(p,s,5,false);}
 private void layout(){
   root=box(false);root.setBackgroundColor(BG);
   root.setOnApplyWindowInsetsListener((v,in)->{v.setPadding(dp(14)+in.getSystemWindowInsetLeft(),dp(8)+in.getSystemWindowInsetTop(),dp(14)+in.getSystemWindowInsetRight(),dp(8)+in.getSystemWindowInsetBottom());return in;});
   if(Build.VERSION.SDK_INT<35){root.setOnApplyWindowInsetsListener(null);root.setPadding(dp(14),dp(8),dp(14),dp(8));}
   setContentView(root);
 }
 private static JSONObject obj(Object... kv)throws Exception{JSONObject o=new JSONObject();for(int i=0;i<kv.length;i+=2)o.put((String)kv[i],kv[i+1]);return o;}
 private static String val(JSONObject r,String key,String def){return r==null||r.isNull(key)||r.optString(key).isEmpty()?def:r.optString(key);}
 private static String s(JSONObject r,String key){return val(r,key,"");}
 private static List<JSONObject> rows(Object x){
   JSONArray arr=x instanceof JSONArray?(JSONArray)x:null;ArrayList<JSONObject> a=new ArrayList<>();
   if(arr!=null)for(int i=0;i<arr.length();i++)if(arr.optJSONObject(i)!=null)a.add(arr.optJSONObject(i));return a;
 }
 private static String date(JSONObject r,String key){
   try{return java.time.Instant.parse(s(r,key)).atZone(java.time.ZoneId.systemDefault()).format(java.time.format.DateTimeFormatter.ofPattern("MM-dd HH:mm:ss"));}catch(Exception ex){return "—";}
 }
 private static String hex(byte[] bytes){StringBuilder b=new StringBuilder();for(byte x:bytes)b.append(String.format(Locale.ROOT,"%02X",x));return b.toString();}
 private byte[] bytes(String s){return s.getBytes(StandardCharsets.UTF_8);}
 private SecretKey deviceKey()throws Exception{
   KeyStore ks=KeyStore.getInstance("AndroidKeyStore");ks.load(null);
   if(ks.containsAlias(KEY))return (SecretKey)ks.getKey(KEY,null);
   KeyGenerator gen=KeyGenerator.getInstance("AES","AndroidKeyStore");
   gen.init(new KeyGenParameterSpec.Builder(KEY,KeyProperties.PURPOSE_ENCRYPT|KeyProperties.PURPOSE_DECRYPT)
      .setBlockModes(KeyProperties.BLOCK_MODE_GCM).setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE).build());
   return gen.generateKey();
 }
 private void save()throws Exception{
   SharedPreferences.Editor edit=prefs.edit().putString("site",site).remove("box").remove("iv");
   if(keep){
     Cipher c=Cipher.getInstance("AES/GCM/NoPadding");c.init(Cipher.ENCRYPT_MODE,deviceKey());c.updateAAD(bytes(site));
     edit.putString("iv",Base64.getEncoder().encodeToString(c.getIV())).putString("box",Base64.getEncoder().encodeToString(c.doFinal(bytes(token))));
   }
   if(!edit.commit())throw new Exception("无法保存设备登录信息");
 }
 private void forget(){token="";keep=false;me=null;verifier="";prefs.edit().remove("box").remove("iv").apply();}
 private static class Expired extends Exception{}
 private Object call(String path,JSONObject body)throws Exception{return send(path,body,null);}
 private Object send(String path,JSONObject body,List<byte[]> files)throws Exception{
   HttpURLConnection h=(HttpURLConnection)new URL(site+(path.startsWith("/")?path:"/workspace/admin/"+path)).openConnection();
   try{
     h.setInstanceFollowRedirects(false);h.setUseCaches(false);h.setConnectTimeout(12000);h.setReadTimeout(18000);
     h.setRequestProperty("X-Station-Workspace","1");h.setRequestProperty("User-Agent","Station-Android/6.3");
     if(!token.isEmpty())h.setRequestProperty("Cookie",COOKIE+token);
     if(body!=null){h.setDoOutput(true);h.setRequestMethod("POST");h.setRequestProperty("Content-Type","application/json");
       if(files!=null&&!files.isEmpty())h.setChunkedStreamingMode(32768);
       try(OutputStream os=new BufferedOutputStream(h.getOutputStream(),32768)){
         String json=body.toString();
         if(files==null||files.isEmpty())os.write(bytes(json));
         else{
           os.write(bytes(json.substring(0,json.length()-1)+",\"screenshots\":["));
           boolean first=true;
           for(byte[] data:files){
             if(!first)os.write(',');first=false;os.write('"');os.write(Base64.getEncoder().encode(data));os.write('"');
           }
           os.write(bytes("]}"));
         }
       }
     }
     int status=h.getResponseCode();
     if(status==401&&!path.equals("/workspace/native/login"))throw new Expired();
     String cookie=h.getHeaderField("Set-Cookie");
     if(cookie!=null&&cookie.startsWith(COOKIE)){String next=cookie.substring(COOKIE.length()).split(";",2)[0];if(next.matches("[a-fA-F0-9]{64}"))token=next;}
     if(status==204)return null;
     InputStream stream=status>=400?h.getErrorStream():h.getInputStream();
     StringBuilder text=new StringBuilder();
     if(stream!=null)try(Reader reader=new InputStreamReader(stream,StandardCharsets.UTF_8)){
        char[] part=new char[4096];int n;while((n=reader.read(part))>=0){if(text.length()>12000000)throw new IOException();text.append(part,0,n);}
     }
     Object value=null;
     if(text.length()>0&&h.getContentType()!=null&&h.getContentType().contains("application/json"))value=new JSONTokener(text.toString()).nextValue();
     if(status<200||status>=300)throw new Exception(val(value instanceof JSONObject?(JSONObject)value:null,"error",status==403?"当前身份无此权限":"中心请求失败 ("+status+")"));
     if(text.length()>0&&value==null)throw new Exception("中心返回格式异常");return value;
   } finally{h.disconnect();}
 }
 private JSONObject get(String p)throws Exception{return (JSONObject)call(p,null);}
 interface Job{Runnable run()throws Exception;}
 private void run(Job j){
   if(busy||isDestroyed())return;busy=true;
   pool.submit(()->{
     try{Runnable result=j.run();ui.post(()->{busy=false;if(!isDestroyed())result.run();});}
     catch(Exception ex){ui.post(()->{busy=false;if(isDestroyed())return;
       if(ex instanceof Expired){forget();showLogin("登录已失效，请重新登录。");return;}
       if(login!=null){login.setText("登录");verifier="";}
       status.setText(ex instanceof IOException?"中心连接失败，请检查网络并重试。":ex instanceof GeneralSecurityException?"无法访问本机密钥，请重新登录。":ex.getMessage());
     });}
   });
 }
 private void renew()throws Exception{call("native-renew",new JSONObject());save();renewed=SystemClock.elapsedRealtime();}
 public void onCreate(Bundle b){
   super.onCreate(b);prefs=getSharedPreferences("native62",MODE_PRIVATE);site=prefs.getString("site",DEFAULT);
   showLogin("");
   if(prefs.contains("box")){
     status.setText("正在恢复会话…");run(()->{
       Cipher c=Cipher.getInstance("AES/GCM/NoPadding");c.init(Cipher.DECRYPT_MODE,deviceKey(),new GCMParameterSpec(128,Base64.getDecoder().decode(prefs.getString("iv",""))));
       c.updateAAD(bytes(site));token=new String(c.doFinal(Base64.getDecoder().decode(prefs.getString("box",""))),StandardCharsets.UTF_8);
       keep=true;renew();return overview();
     });
   }
 }
 protected void onResume(){super.onResume();visible=true;ui.postDelayed(tick,500);}
 protected void onPause(){visible=false;ui.removeCallbacks(tick);super.onPause();}
 protected void onDestroy(){ui.removeCallbacksAndMessages(null);pool.shutdownNow();super.onDestroy();}
 final Runnable tick=new Runnable(){public void run(){
   if(!visible||editor!=null){if(visible)ui.postDelayed(tick,5000);return;}
   if(!busy){if(!verifier.isEmpty())checkProof();else if(me!=null&&(page<2||keep&&SystemClock.elapsedRealtime()-renewed>3600000))load(false);}
   ui.postDelayed(this,verifier.isEmpty()?6000:1800);
 }};
 private void showLogin(String hint){
   page=offset=0;term=scope="";layout();scroll=add(root,new ScrollView(this),0,true);LinearLayout wrap=box(false);scroll.addView(wrap);
   LinearLayout top=add(wrap,box(false),12,false);txt(top,"站点 1147",16,MUTED,true);txt(top,"管理中心",28,INK,true);
   LinearLayout f=card(wrap,WHITE);txt(f,"登录工作台",20,INK,true);
   address=field(f,"HTTPS 中心地址",InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_VARIATION_URI);address.setText(site);
   role=choose(f,new String[]{"服主","管理成员","中心管理"},0);email=field(f,"邮箱",InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_VARIATION_EMAIL_ADDRESS);
   password=field(f,"密码",InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_VARIATION_PASSWORD);
   otp=field(f,"动态码或备用码（如已启用）",InputType.TYPE_CLASS_TEXT);
   remember=new CheckBox(this);remember.setText("保持登录，连续 30 天未使用后失效");remember.setChecked(true);add(f,remember,6,false);
   login=button(f,"登录",true,()->begin());status=txt(f,hint,14,MUTED,false);
 }
 private void begin(){
   if(busy)return;
   if(!verifier.isEmpty()){verifier="";login.setText("登录");status.setText("已取消验证");return;}
   if(email.getText().toString().trim().isEmpty()||password.length()==0){status.setText("请填写邮箱和密码");return;}
   String host=address.getText().toString().trim();
   try{URI u=URI.create(host);if(!"https".equalsIgnoreCase(u.getScheme())||u.getHost()==null||u.getUserInfo()!=null||u.getQuery()!=null||u.getFragment()!=null||!u.getPath().matches("/?"))throw new Exception();site="https://"+u.getRawAuthority();}
   catch(Exception e){status.setText("请输入 HTTPS 中心地址，不带路径");return;}
   token="";status.setText("正在连接中心…");
   run(()->{
     if(!get("/workspace/site-profile").getJSONObject("captcha").optBoolean("login"))return ()->finishLogin("");
     byte[] data=new byte[32];new SecureRandom().nextBytes(data);String id=hex(data);
     String challenge=hex(MessageDigest.getInstance("SHA-256").digest(bytes(id)));
     return ()->{verifier=id;started=SystemClock.elapsedRealtime();login.setText("取消验证");status.setText("请在系统浏览器完成验证后返回，随后自动登录。");
       try{startActivity(new Intent(Intent.ACTION_VIEW,Uri.parse(site+"/native-verify.html#"+challenge)));}
       catch(ActivityNotFoundException ex){verifier="";status.setText("未找到可用的浏览器");login.setText("登录");}
     };
   });
 }
 private void checkProof(){
   final String id=verifier;if(SystemClock.elapsedRealtime()-started>180000){verifier="";login.setText("登录");status.setText("验证已超时，请重新登录。");return;}
   run(()->{boolean ready=((JSONObject)call("/workspace/native/status",obj("verifier",id))).getBoolean("ready");return ()->{if(ready)finishLogin(id);};});
 }
 private void finishLogin(String id){
   verifier="";keep=remember.isChecked();String mail=email.getText().toString().trim(),pwd=password.getText().toString(),code=otp.getText().toString().trim(),kind=new String[]{"owner","member","platform"}[role.getSelectedItemPosition()];
   status.setText("正在核对登录身份…");
   run(()->{call("/workspace/native/login",obj("email",mail,"password",pwd,"role",kind,"otp",code,"verifier",id,"remember",keep));
     if(token.isEmpty())throw new Exception("未收到有效会话");save();renewed=SystemClock.elapsedRealtime();return overview();});
 }

 private Runnable overview()throws Exception{
   JSONObject data=get("overview");return ()->{me=data;password.setText("");otp.setText("");password=otp=null;login=null;home();};
 }
 private boolean member(){return s(me,"role").equals("member");}
 private boolean platform(){return s(me,"role").equals("platform");}
 private void home(){
   layout();
   LinearLayout header=add(root,box(true),0,false);
   TextView name=txt(header,"1147   /   "+s(me,"name"),16,INK,true);
   name.setLayoutParams(new LinearLayout.LayoutParams(0,-2,1));name.setSingleLine();
   button(header,"刷新",false,()->load(false));button(header,"退出",false,()->{
     if(busy)return;
     new AlertDialog.Builder(this).setTitle("退出当前设备？").setNegativeButton("取消",null).setPositiveButton("退出",(d,w)->run(()->{
       boolean ok=true;try{call("/workspace/logout",new JSONObject());}catch(Exception e){ok=false;}
       String msg=ok?"已退出登录":"已清除本机会话，中心未确认退出，请在其他设备撤销。";return ()->{forget();showLogin(msg);};
     })).show();
   });
   List<JSONObject> spaces=rows(me.opt("choices"));
   if(member()&&spaces.size()>1){
     String[] labels=new String[spaces.size()+1];labels[0]="选择管理空间";int choice=0;
     for(int i=0;i<spaces.size();i++){labels[i+1]=s(spaces.get(i),"name");if(s(spaces.get(i),"id").equals(s(me.optJSONObject("workspace"),"id")))choice=i+1;}
     onChoice(choose(root,labels,choice),i->{if(i>0)run(()->{call("context",obj("context",s(spaces.get(i-1),"id")));save();JSONObject data=get("overview");return ()->{me=data;home();};});});
   }
   int first=-1;tabs=box(true);
   for(int i=0;i<TITLES.length;i++){
    if(i==9&&!canAppeal()&&!me.optBoolean("reviewer")||i==8&&!me.optBoolean("reviewer")||i==0&&(member()||platform()&&!me.optBoolean("platform")&&rows(me.opt("duties")).isEmpty())||platform()&&(i==1||i==2||((i==3||i==4)&&!me.optBoolean("platform"))))continue;
    final int n=i;if(first<0)first=i;button(tabs,i==9&&!canAppeal()?"申诉工单":TITLES[i],false,()->{if(!busy)open(n,tabs);}).setTag(i);
   }
   heading=txt(root,"",21,INK,true);options=add(root,box(false),0,false);status=txt(root,"",12,MUTED,false);
   scroll=add(root,new ScrollView(this),0,true);content=box(false);scroll.addView(content);dock=add(root,box(true),9,false);dock.setBackground(bg(WHITE,34));dock.setPadding(dp(6),dp(6),dp(6),dp(6));dock.setElevation(dp(5));LinearLayout.LayoutParams placement=(LinearLayout.LayoutParams)dock.getLayoutParams();placement.gravity=Gravity.CENTER_HORIZONTAL;
   root.addOnLayoutChangeListener((v,l,t,r,b,ol,ot,or,ob)->{
     int width=Math.min(dp(440),r-l-v.getPaddingLeft()-v.getPaddingRight());
     if(width>0&&placement.width!=width){placement.width=width;dock.setLayoutParams(placement);}
   });
   open(first,tabs);
 }
 private void open(int n,LinearLayout tabs){
   dockButtons(n,tabs);content.setTranslationY(dp(10));content.animate().translationY(0).setDuration(200);banFilter="";
   page=n;term=scope="";days=7;offset=0;heading.setText(n==9&&!canAppeal()?"申诉工单":TITLES[n]);options.removeAllViews();content.removeAllViews();status.setText("");
   if(n==3||n==4||n==6&&member()){
    run(()->{
     List<JSONObject> choices=rows(call("community?view=servers&for="+(n==4?"staffRank":"bans"),null));
     LinkedHashMap<String,String> names=new LinkedHashMap<>();
     for(JSONObject r:choices){
      if(n==4&&!"classified".equals(s(r,"game_kind")))continue;
      names.put("server="+s(r,"id"),s(r,"name"));if(n==3&&!s(r,"branch_id").isEmpty())names.put("branch="+s(r,"branch_id"),"分服组 · "+s(r,"branch_name"));
     }
     return ()->{
      if(names.isEmpty()){status.setText("暂无可查看的服务器");return;}
      LinearLayout line=add(options,box(true),0,false);
      String[] ids=names.keySet().toArray(new String[0]);scope=ids[0];
      onChoice(choose(line,names.values().toArray(new String[0]),0),i->{scope=ids[i];offset=0;load(true);});
      if(n==3)onChoice(choose(line,new String[]{"全部状态","有效","已到期","已解除"},0),i->{banFilter=new String[]{"","active","expired","revoked"}[i];offset=0;load(true);});
      if(n==4)onChoice(choose(line,new String[]{"近 1 天","近 7 天","近 30 天"},1),i->{days=new int[]{1,7,30}[i];load(true);});
      search();
     };
    });
   }else search();
 }
 private void search(){
   if(page!=4&&page!=7&&page!=9){
     LinearLayout line=add(options,box(true),0,false);
     EditText text=field(line,page==0?"服务器名称":page==5||page==6?"完整玩家 UID":"昵称或 UID",InputType.TYPE_CLASS_TEXT);
     button(line,"查询",true,()->{if(!busy){term=text.getText().toString().trim();offset=0;load(true);}});
   }
   load(true);
 }
 private void load(boolean top){
   if(busy||me==null||((page==3||page==4||page==6&&member())&&scope.isEmpty()))return;
   status.setText("正在更新…");String q=Uri.encode(term);
   String[] paths={"v2/fleet","v2/live","v2/players?q="+q+"&offset="+offset,"community?view=bans&status="+banFilter+"&"+scope+"&q="+q+"&page="+offset,
   "community?view=rank&"+scope+"&days="+days,"game-logs?player="+q,"audit?player="+q+"&"+scope,"sessions","/api/reviews?q="+q,canAppeal()?"ban-appeals":"/api/appeals"};
   run(()->{
     if(keep&&SystemClock.elapsedRealtime()-renewed>=3600000)renew();
     Object response=call(paths[page],null);return ()->{render(response);if(top)scroll.scrollTo(0,0);};
   });
 }
 private String player(JSONObject r){String uid=val(r,"uid",s(r,"player"));return s(r,"nickname").isEmpty()?uid:s(r,"nickname")+"    ·    "+uid;}
 private String round(JSONObject r){
   if(r.optBoolean("center_locked"))return "中心锁定";
   if(r.optBoolean("update_only"))return "需更新插件";
   if(r.optBoolean("maintenance"))return "维护中";
   if(r.optBoolean("restart_pending"))return "重启中";
   if(r.has("plugin_online")&&!r.optBoolean("plugin_online"))return r.optBoolean("connected")?"等待插件":"离线";
   switch(s(r,"round_state")){case "waiting":return "等待开局";case "playing":case "active":case "running":case "started":return "回合中";case "ending":case "ended":return "回合结束";case "unavailable":return "游戏未就绪";default:return val(r,"round_state","暂无回报");}
 }
 private String effect(String label){
   switch(label){
     case "同步配置":return "将向节点下发当前服务器配置。";
     case "启动":return "将请求守护程序启动游戏进程。";
     case "安全重启":return "空服核验通过后，游戏会短暂停止并重新启动。";
     case "停服维护":return "停止游戏并进入维护状态。维护结束前不会自动开服。";
     case "结束维护":return "将退出维护状态，守护程序可按策略恢复运行。";
     case "撤销会话":return "该设备将需要重新登录，其他设备不受影响。";
     default:return "操作将提交至管理中心。";
   }
 }
 private void confirm(LinearLayout p,String label,String target,String path,Job action){
   button(p,label,false,()->{if(!busy)new AlertDialog.Builder(this).setTitle(label).setMessage("「"+target+"」\n"+effect(label))
    .setNegativeButton("取消",null).setPositiveButton(label,(d,w)->run(action)).show();});
 }
 private void control(LinearLayout p,String label,String op,JSONObject r,JSONObject data){
   String path="v2/fleet/"+s(r,"id");
   confirm(p,label,s(r,"name"),path,()->{call(path,obj("action",op,"actor",s(data,"actor"),"revision",r.getLong("revision"),"requestId",UUID.randomUUID().toString()));return ()->{Toast.makeText(this,"请求已提交",Toast.LENGTH_SHORT).show();load(false);};});
 }
 private void moderate(LinearLayout bar,JSONObject server,JSONObject p,boolean kick){
   String label=kick?"踢出":"警告";
   button(bar,label,false,()->{
     if(busy)return;
     EditText why=new EditText(this);why.setSingleLine();why.setHint("填写原因");
     AlertDialog decision=new AlertDialog.Builder(this).setTitle(label+" · "+player(p))
       .setMessage(s(server,"name")+(kick?" · 玩家将立即断开":" · 可能触发处罚规则及分服同步"))
       .setView(why).setNegativeButton("取消",null).setPositiveButton(label,null).create();
     decision.setCanceledOnTouchOutside(false);decision.show();
     decision.getButton(-1).setOnClickListener(v->{
         if(busy)return;
         String t=why.getText().toString().trim();
         if(t.isEmpty()||t.length()>180){why.setError("请填写 1 至 180 字原因");why.requestFocus();return;}
         decision.dismiss();
         run(()->{call("/api/servers/"+s(server,"id")+(kick?"/live":"/penalties"),obj("kind",kick?"kick":"warning","requestId",UUID.randomUUID().toString(),"player",s(p,"uid"),"session",s(p,"session"),"boot",s(server,"boot"),"original",t,"message",t,"reason",t));
           return ()->{Toast.makeText(this,label+"请求已提交",Toast.LENGTH_SHORT).show();load(false);};});
       });
   });
 }
 private boolean match(String x){return x.toLowerCase(Locale.ROOT).contains(term.toLowerCase(Locale.ROOT));}
 private void render(Object result){
   JSONObject data=result instanceof JSONObject?(JSONObject)result:null;
   List<JSONObject> a=rows(data==null?result:data.opt(page==1?"servers":"rows"));
   content.removeAllViews();int count=0,online=0,total=0;
   for(JSONObject r:a){
     if(page==0){
       if(!r.isNull("retired_at"))continue;
       total++;online+=r.optInt("players");
       if(!match(s(r,"name")+s(r,"workspace")+s(r,"id")))continue;
       boolean managed="managed".equals(s(r,"process_owner"));
       String host=managed?"节点守护 "+val(r,"node_version","—"):r.optBoolean("mcsm")?"MCSManager":"外部托管";
       LinearLayout l=item(s(r,"name"),host+"    插件 "+val(r,"plugin_version","—")+"\n最近回报 "+date(r,"plugin_seen")+(s(r,"startup_hint").isEmpty()?"":"\n"+s(r,"startup_hint")),round(r)+"    ·    "+val(r,"players","—")+" 人");
       if(!r.optBoolean("center_locked")&&!r.optBoolean("update_only")&&!"observer".equals(s(r,"duty"))){
         LinearLayout line=box(true);
         if(r.optBoolean("issued"))control(line,"同步配置","sync",r,data);
         if(managed&&r.optBoolean("recent")&&!r.optBoolean("maintenance")&&!r.optBoolean("restart_pending")){
           if("stopped".equals(s(r,"process_status")))control(line,"启动","start",r,data);
           if("running".equals(s(r,"process_status"))&&"0".equals(s(r,"players"))){
             if(r.optBoolean("process_control_v2"))control(line,"安全重启","restart",r,data);
             control(line,"停服维护","maintain",r,data);
           }
         }
         if(r.optBoolean("maintenance"))control(line,"结束维护","end",r,data);
         if(line.getChildCount()>0)strip(l,line);
       }
     }
     if(page==1){
       if(r.optInt("ttl")<=0)continue;
       total++;
       for(JSONObject p:rows(r.opt("players"))){
         online++;if(!match(player(p)+s(r,"name")))continue;
         LinearLayout card=actionRow(player(p),s(r,"name")+"    "+s(p,"location"),s(p,"team")+"   "+s(p,"role")+(p.optBoolean("isProtected")?"    管理保护":""));count++;
         if(!p.optBoolean("isProtected")&&!p.optBoolean("ambiguous")&&!s(p,"session").isEmpty()){
           LinearLayout bar=box(true);JSONArray perms=data.optJSONArray("permissions");
           for(int j=0;perms!=null&&j<perms.length();j++){
             String key=perms.optString(j);
             if(key.equals("warning.issue")||key.equals("live.kick"))moderate(bar,r,p,key.equals("live.kick"));
           }
           if(bar.getChildCount()>0){bar.setGravity(Gravity.END);if(getResources().getConfiguration().screenWidthDp<520)bar.setOrientation(1);add(card,bar,0,false);}
         }
       }
       continue;
     }
     if(page==2)directory(r);
     if(page==3){
       String state=r.isNull("expires")?"永久":"至 "+date(r,"expires");
       try{if(java.time.Instant.parse(s(r,"expires")).isBefore(java.time.Instant.now()))state="已到期";}catch(Exception ignored){}
       LinearLayout row=actionRow(player(r),(r.isNull("proposal_id")?"":"全局  ·  ")+s(r,"original")+"\n"+s(r,"actor_name")+"   "+date(r,"at"),!r.isNull("revoked")?"已解除":state);
       if(canAppeal()&&!r.isNull("proposal_id")&&r.isNull("revoked")&&!state.equals("已到期"))recordAction(row,r,false,tabs);
       if(me.optBoolean("platform"))recordAction(row,r,true,tabs);
     }
     if(page==4){long sec=r.optLong("seconds");item((count+1)+"   "+val(r,"label",val(r,"nickname",s(r,"uid"))),"UID "+s(r,"uid"),sec/3600+" 小时 "+sec%3600/60+" 分 "+sec%60+" 秒");}
     if(page==5||page==6)item(val(r,"kind",s(r,"operation"))+"    ·    "+val(r,"server_name","中心"),page==5?player(r)+(s(r,"other_player").isEmpty()?"":" → "+val(r,"other_nickname",s(r,"other_player"))):val(r,"actor_name",s(r,"actor"))+"   "+s(r,"reason"),date(r,"at"));
     if(page==7){
       LinearLayout l=item(val(r,"client_label","未命名设备"),date(r,"created_at")+" 登录\n"+date(r,"expires")+" 到期",r.optBoolean("current")?"本机":"");
       if(!r.optBoolean("current")){String url="sessions/"+s(r,"session_id")+"/revoke";confirm(l,"撤销会话",s(r,"client_label"),url,()->{call(url,new JSONObject());return ()->load(false);});}
     }
     if(page==9){
       LinearLayout row=item(player(r),date(r,"created")+"    "+s(r,"body")+"\n"+s(r,"decision"),"pending".equals(s(r,"status"))?"待复核":"已处理");
       if(r.optInt("image_count")>0){
         LinearLayout line=box(true);strip(row,line);
         for(int j=0;j<r.optInt("image_count");j++){
           int index=j;button(line,"截图 "+(j+1),false,()->run(()->{
             JSONObject response=get("appeal-image/"+s(r,"id")+"/"+index);
             byte[] bytes=Base64.getDecoder().decode(response.getString("image"));return ()->preview(bytes);
           }));
         }
       }
     }
     if(page==8)item(player(r),s(r,"description")+"\n"+date(r,"created"),r.isNull("revoked")?s(r,"status"):"已解除");
     count++;
   }
   if(count==0)txt(content,"暂无符合条件的记录",15,MUTED,false);
   if(page==2||page==3){
     int step=page==2?a.size():1;
     if(offset>0)button(content,"返回首页",false,()->{if(!busy){offset=0;load(true);}});
     if(data!=null&&data.optBoolean("more"))button(content,"下一页",false,()->{if(!busy){offset+=step;load(true);}});
   }
   String now=java.time.LocalTime.now().format(java.time.format.DateTimeFormatter.ofPattern("HH:mm:ss"));
   status.setText((page==0?"在用 "+total+" 服    在线 "+online+" 人    ":page==1?"有效名单 "+total+" / "+a.size()+"    在线 "+online+" 人    ":"")+"更新于 "+now);
 }
}

