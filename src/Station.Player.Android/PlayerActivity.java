// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
package com.station1147.player;

import android.app.*;
import android.content.*;
import android.graphics.*;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.content.res.ColorStateList;
import android.net.Uri;
import android.os.*;
import android.text.*;
import android.text.method.PasswordTransformationMethod;
import android.view.*;
import android.view.inputmethod.*;
import android.widget.*;
import org.json.*;
import java.io.*;
import java.util.*;
import java.util.concurrent.*;

public abstract class PlayerActivity extends Activity {
 private int INK=0xff141d2a,MUTED=0xff596879,BLUE=0xff105cb8,GREEN=0xff00785e,WHITE=0xffffffff,BG=0xfff2f4f8,SOFT=0xffe5efff,LINE=0xffdfe5ec,RED=0xffbe3223;
 private static final int HOME=10,TOOLS=11;
 private static final String[] TITLES={"游戏服","实时玩家","玩家目录","封禁管理","管理时长","游戏日志","操作记录","登录设备","全局封禁","申诉记录","工作台","更多","团队与权限","运维告警","分服同步组","称号管理","账号目录","服主空间","站点管理","组封禁","群助手","处罚档案","游戏指令","规则与模板"};
 private static final String[] ROLES={"owner","member","platform"};
 private static final String[] NAMES={"服主","管理成员","中心运维"};
 private final Handler ui=new Handler(Looper.getMainLooper());
 private final ExecutorService pool=Executors.newSingleThreadExecutor();
 private StationApi api;
 private String scope="",term="",banFilter="";
 private boolean busy,visible,keep;
 private int page=HOME,days=7,offset=0,roleIndex;
 private long renewed,requestTime;
 private JSONObject me,liveSnapshot;
 private LinearLayout root,content,options,dock,screen;
 private TextView status,heading;
 private ScrollView scroll;
 private EditText email,password,otp,invite;
 private CheckBox remember;
 private Button login;
 private AlertDialog proof,detail;
 private ListView people;
 private PlayerAdapter adapter;
 private final Map<Integer,String> filters=new HashMap<>();
 private boolean confirmation;
 private final String[] pageSearch=new String[TITLES.length];
 protected abstract void checkUpdates(boolean manual);
 private int dp(int v){return Math.round(v*getResources().getDisplayMetrics().density);}
 private GradientDrawable frost(int radius){return bg(BLUE,radius);}
 private String version(){try{String name=getPackageManager().getPackageInfo(getPackageName(),0).versionName;return name==null?"":name;}catch(Exception e){return "";}}
 private boolean has(JSONObject owner,String key,String permission){
    JSONArray keys=owner==null?null:owner.optJSONArray(key);
    for(int i=0;keys!=null&&i<keys.length();i++)if(permission.equals(keys.optString(i)))return true;
    return false;
 }
 private boolean has(String key){return has(me,"granted",key);}
 private boolean canAppeal(){return "owner".equals(s(me,"role"))||member()&&has("appeal.submit");}
 private boolean member(){return "member".equals(s(me,"role"));}
 private boolean platform(){return "platform".equals(s(me,"role"));}
 private boolean allowed(int n){
    boolean owner="owner".equals(s(me,"role")),center=me.optBoolean("platform");
    boolean assigned=!rows(me.opt("servers")).isEmpty();
    switch(n){
      case 0:return owner||center||!rows(me.opt("duties")).isEmpty();
      case 1:return !platform()&&assigned&&has("live.read");
      case 2:return allowed(1)&&has("penalty.read");
      case 3:return center||owner||assigned&&(has("penalty.read")||has("appeal.submit"));
      case 4:return center||owner||member()&&assigned;
      case 5:case 6:return center||me.optBoolean("reviewer")||owner||assigned&&has("audit.read");
      case 8:return me.optBoolean("reviewer");
      case 9:return canAppeal()||me.optBoolean("reviewer");
      case TEAM:case BRANCH:case TITLES_TAB:case GROUPBAN:case BOT:return owner;
      case ALERTS:return center||owner||has("audit.read");
      case ACCOUNTS:case SPACES:case SETTINGS:return center;
      case HISTORY:return center||owner||me.optBoolean("reviewer")||assigned&&has("penalty.read");
      case COMMANDS:return allowed(1);
      case RULES:return assigned&&(owner||has("rule.read")||has("rule.edit")||has("template.edit"));
      case 7:case HOME:case TOOLS:return true;
      default:return false;
    }
 }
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
     else if(index==TOOLS){for(int x:new int[]{4,12,20})c.drawCircle(x,12,1,pen);}
     else for(int x:new int[]{3,14})for(int y:new int[]{3,14})c.drawRoundRect(x,y,x+7,y+7,2,2,pen);
     c.restoreToCount(save);
   }
   public int getOpacity(){return PixelFormat.TRANSLUCENT;}
   public void setAlpha(int a){pen.setAlpha(a);}
   public void setColorFilter(ColorFilter f){pen.setColorFilter(f);}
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
 private void recordAction(LinearLayout row,JSONObject r,boolean remove){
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
        }catch(StationApi.Expired ex){ui.post(d::dismiss);throw ex;}
        catch(Exception ex){return ()->error.setText(ex instanceof IOException?"网络错误，请重试":ex.getMessage());}
        return ()->{d.dismiss();if(remove)load(true);else open(9);};
       });
     });
   });
 }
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
   Button b=new Button(this);b.setText(s);b.setAllCaps(false);b.setTextSize(14);b.setTextColor(primary?Color.WHITE:BLUE);b.setBackground(ripple(primary?0xff1262c4:SOFT,13));b.setMinWidth(0);b.setMinimumWidth(0);b.setPadding(dp(14),dp(8),dp(14),dp(8));b.setMinimumHeight(dp(48));b.setStateListAnimator(null);b.setOnClickListener(v->{b.setScaleX(.96f);b.setScaleY(.96f);b.animate().scaleX(1).scaleY(1).setDuration(150);action.run();});return add(p,b,7,false);
 }
 private EditText field(LinearLayout p,String hint,int type){
   EditText e=new EditText(this);e.setSingleLine();e.setHint(hint);e.setInputType(type);e.setHintTextColor(MUTED);e.setTextColor(INK);e.setTextSize(15);e.setBackground(bg(BG,12));e.setPadding(dp(12),dp(13),dp(12),dp(13));e.setSaveEnabled(false);return add(p,e,8,p.getOrientation()==0);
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

 private RippleDrawable ripple(int color,int radius){return new RippleDrawable(ColorStateList.valueOf(0x222f76aa),bg(color,radius),bg(Color.WHITE,radius));}
 private void toast(String message){Toast.makeText(this,message,Toast.LENGTH_SHORT).show();}
 private Button plain(LinearLayout parent,String label,Runnable action){
    Button b=button(parent,label,false,action);b.setBackground(ripple(Color.TRANSPARENT,9));b.setPadding(dp(9),0,dp(9),0);
    return b;
 }
 private void hideKeyboard(){
    View v=getCurrentFocus();
    if(v!=null)getSystemService(InputMethodManager.class).hideSoftInputFromWindow(v.getWindowToken(),0);
 }
 static void insets(View v){
    if(Build.VERSION.SDK_INT>=30)v.setOnApplyWindowInsetsListener((view,i)->{
       android.graphics.Insets safe=i.getInsets(WindowInsets.Type.systemBars()|WindowInsets.Type.displayCutout()|WindowInsets.Type.ime());
       view.setPadding(safe.left,safe.top,safe.right,safe.bottom);return WindowInsets.CONSUMED;
    });
 }
 private void layout(){
    root=box(false);root.setBackgroundColor(BG);insets(root);setContentView(root);root.requestApplyInsets();
 }
 private Object call(String path,JSONObject body)throws Exception{return api.call(path,body);}
 private JSONObject get(String path)throws Exception{return api.get(path);}
 private Object send(String path,JSONObject body,List<byte[]> files)throws Exception{return api.send(path,body,files);}
 private void error(String text){if(status!=null){status.setTextColor(RED);status.setText(text);status.setVisibility(View.VISIBLE);}}
 private void info(String text){if(status!=null){status.setTextColor(MUTED);status.setText(text);status.setVisibility(text.isEmpty()?View.GONE:View.VISIBLE);}}
 private void forget(){
    me=null;api.clear();liveSnapshot=null;editor=null;filters.clear();Arrays.fill(pageSearch,null);
    if(detail!=null)detail.dismiss();
 }
 interface Job{Runnable run()throws Exception;}
 private void run(Job job){
    if(busy||isDestroyed()||isFinishing())return;
    busy=true; final int runId=++generation;
    pool.execute(()->{
        try{
            Runnable response=job.run();
            ui.post(()->{if(runId!=generation)return;busy=false;inFlightList=false;if(!isDestroyed()&&!isFinishing())response.run();});
        }catch(Exception ex){
            ui.post(()->{
               if(runId!=generation)return;
               inFlightList=false;busy=false;confirmation=false;if(isDestroyed()||isFinishing())return;
               clearProof();
               if(ex instanceof StationApi.Expired){forget();showLogin("登录已过期，请重新登录。");return;}
               if(detail!=null)detail.dismiss();
               if(login!=null){if(!accountEntry)login.setText("登录");login.setEnabled(true);}
               if((page==1||page==2)&&adapter!=null){liveSnapshot=null;adapter.clear();}
               if(me!=null&&page==HOME&&onlineTotal!=null){onlineTotal.setText("暂无最新数据");onlineHint.setText("点刷新重试");}
               String message=ex instanceof IOException?"无法连接中心，请检查网络后重试。":ex instanceof JSONException?"中心响应不完整，请更新后重试。":ex.getMessage();
               error(message==null?"操作失败，请稍后再试。":message);
               if(otp!=null&&message!=null&&message.contains("动态码")){otp.setVisibility(View.VISIBLE);otp.requestFocus();}
            });
        }
    });
 }


 StationApi createApi(){return new StationApi();}
 @Override public void onCreate(Bundle state){
    super.onCreate(state);
    boolean dark=(getResources().getConfiguration().uiMode&48)==32;
    if(dark){
       setTheme(android.R.style.Theme_Material_NoActionBar);
       INK=0xfff5f7fa;MUTED=0xffaebacd;BLUE=0xff72b3ff;GREEN=0xff6cd5b1;WHITE=0xff20252e;
       BG=0xff11151d;SOFT=0xff253652;LINE=0xff333945;RED=0xffff857a;
    }
    getWindow().setStatusBarColor(BG);getWindow().setNavigationBarColor(BG);
    if(Build.VERSION.SDK_INT>=30){
       getWindow().setDecorFitsSystemWindows(false);
       int bars=WindowInsetsController.APPEARANCE_LIGHT_STATUS_BARS|WindowInsetsController.APPEARANCE_LIGHT_NAVIGATION_BARS;
       getWindow().getDecorView().post(()->{
          WindowInsetsController controller=getWindow().getInsetsController();
          if(controller!=null)controller.setSystemBarsAppearance(dark?0:bars,bars);
       });
    }else getWindow().getDecorView().setSystemUiVisibility(dark?0:View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR|View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR);
    api=createApi();
    roleIndex=Math.max(0,Math.min(2,getPreferences(0).getInt("role",0)));
    keep=getPreferences(0).getBoolean("remember",true);
    if(api.hasLogin())restore();else showLogin(BrowserVerification.isReturn(getIntent())?"未找到待处理的验证，请重新登录。":"");
 }
 private void restore(){
    accountEntry=false;login=null;
    layout();
    root.setGravity(Gravity.CENTER);
    LinearLayout pane=box(false);pane.setPadding(dp(24),dp(28),dp(24),dp(28));
    root.addView(pane,new LinearLayout.LayoutParams(-1,-2));
    txt(pane,"站点 1147",26,INK,true);
    status=txt(pane,"正在恢复登录…",15,MUTED,false);
    button(pane,"重新连接",true,this::restore);
    plain(pane,"切换账号",this::signOut);
    run(()->{JSONObject data=get("overview");return ()->home(data);});
 }
 @Override protected void onNewIntent(Intent intent){
    super.onNewIntent(intent);
    if(BrowserVerification.isReturn(intent))resumeProof();
 }
 @Override protected void onResume(){
    super.onResume();visible=true;ui.removeCallbacks(tick);
    resumeProof();
    ui.postDelayed(tick,900);
 }
 @Override protected void onPause(){visible=false;ui.removeCallbacks(tick);ui.removeCallbacks(checkProof);super.onPause();}
 @Override protected void onDestroy(){
    clearProof();
    if(detail!=null)detail.dismiss();
    ui.removeCallbacksAndMessages(null);pool.shutdownNow();super.onDestroy();
 }
 private final Runnable tick=new Runnable(){public void run(){
    if(!visible)return;
    if(!busy&&!confirmation&&editor==null&&detail==null&&hasWindowFocus()){
       if(me!=null){
          if(page==HOME&&(allowed(1)||me.optBoolean("platform"))||page==1||page==0)load(false);
          else if(keep&&SystemClock.elapsedRealtime()-renewed>=3600000)PlayerActivity.this.run(()->{renew();return ()->{};});
       }
    }
    ui.postDelayed(this,6000);
 }};
 private void renew()throws Exception{
    if(call("native-renew",new JSONObject())==null)keep=false;
    renewed=SystemClock.elapsedRealtime();
 }
 private void signOut(){
    if(busy)return;
    new AlertDialog.Builder(this).setTitle("退出此设备？").setMessage("下次使用需要重新登录。")
      .setNegativeButton("取消",null).setPositiveButton("退出",(d,w)->run(()->{
        boolean ok=true;
        try{call("/workspace/logout",new JSONObject());}catch(Exception e){ok=false;}
        String msg=ok?"":"本机已退出，中心未确认。请在其他设备核对登录设备。";
        return ()->{forget();showLogin(msg);};
      })).show();
 }
 private void showLogin(String hint){
    accountEntry=false;page=HOME;layout();screen=null;adapter=null;people=null;
    ScrollView outer=add(root,new ScrollView(this),0,true);outer.setFillViewport(true);
    LinearLayout center=box(false);center.setGravity(Gravity.CENTER);outer.addView(center);
    LinearLayout pane=box(false);pane.setPadding(dp(20),dp(22),dp(20),dp(18));
    center.addView(pane,new LinearLayout.LayoutParams(-1,-2));
    center.addOnLayoutChangeListener((v,l,t,r,b,ol,ot,or,ob)->{
       int max=Math.min(dp(490),r-l);if(max>0&&pane.getLayoutParams().width!=max){pane.getLayoutParams().width=max;pane.requestLayout();}
    });
    LinearLayout brand=add(pane,box(true),0,false);
    ImageView logo=new ImageView(this);
    logo.setImageResource(getApplicationInfo().icon);
    brand.addView(logo,dp(38),dp(38));
    TextView name=txt(brand,"  站点 1147",19,INK,true);name.setLayoutParams(new LinearLayout.LayoutParams(0,-2,1));
    plain(brand,version(),()->checkUpdates(true)).setContentDescription("检查更新 "+version());
    txt(pane,"登录管理中心",26,INK,true).setPadding(0,dp(23),0,dp(16));
    LinearLayout form=card(pane,WHITE);
    LinearLayout tabs=add(form,box(true),0,false);
    tabs.setPadding(dp(3),dp(3),dp(3),dp(3));tabs.setBackground(bg(BG,13));
    for(int i=0;i<NAMES.length;i++){
       final int index=i;
       Button item=plain(tabs,NAMES[i],()->{roleIndex=index;paintRoles(tabs);});
       item.setPadding(0,0,0,0);item.setTextSize(14);
       item.setLayoutParams(new LinearLayout.LayoutParams(0,dp(44),1));
    }
    txt(form,"邮箱账号",13,MUTED,false).setPadding(0,dp(19),0,0);
    email=field(form,"填写邮箱",InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_VARIATION_EMAIL_ADDRESS);
    email.setAutofillHints(View.AUTOFILL_HINT_EMAIL_ADDRESS);
    txt(form,"密码",13,MUTED,false).setPadding(0,dp(15),0,0);
    LinearLayout pwd=add(form,box(true),8,false);pwd.setBackground(bg(BG,12));
    password=field(pwd,"填写密码",InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_VARIATION_PASSWORD);
    password.setAutofillHints(View.AUTOFILL_HINT_PASSWORD);
    password.setImeOptions(EditorInfo.IME_ACTION_DONE);
    password.setOnEditorActionListener((v,action,e)->{if(action!=EditorInfo.IME_ACTION_DONE)return false;begin();return true;});
    Button reveal=plain(pwd,"显示",()->{});
    reveal.setOnClickListener(v->{
       boolean show=password.getTransformationMethod() instanceof PasswordTransformationMethod;
       password.setTransformationMethod(show?null:PasswordTransformationMethod.getInstance());
       reveal.setText(show?"隐藏":"显示");password.setSelection(password.length());
    });
    invite=field(form,"服主邀请码（选填）",InputType.TYPE_CLASS_TEXT);
    paintRoles(tabs);
    otp=field(form,"动态码或备用码",InputType.TYPE_CLASS_TEXT);otp.setVisibility(View.GONE);
    remember=add(form,new CheckBox(this),7,false);remember.setChecked(keep);
    remember.setText("保持登录  ·  30 天未使用后过期");remember.setTextColor(MUTED);remember.setTextSize(13);
    remember.setButtonTintList(ColorStateList.valueOf(BLUE));remember.setMinHeight(dp(44));
    status=txt(form,"",14,MUTED,false);info(hint);
    login=button(form,"登录",true,this::begin);login.setTextSize(16);login.setBackground(ripple(0xff1262c4,13));
    plain(form,"使用动态码或备用码",()->{otp.setVisibility(otp.isShown()?View.GONE:View.VISIBLE);if(otp.isShown())otp.requestFocus();});
    LinearLayout help=add(pane,box(true),10,false);help.setGravity(Gravity.CENTER);
    plain(help,"注册账号",()->accountForm(false));
    plain(help,"忘记密码",()->accountForm(true));
    plain(help,"申诉指引",this::contacts);
    plain(pane,"检查客户端更新",()->checkUpdates(true)).setTextColor(MUTED);
 }
 private void paintRoles(LinearLayout tabs){
    for(int i=0;i<tabs.getChildCount();i++){
       Button b=(Button)tabs.getChildAt(i);
       b.setSelected(i==roleIndex);b.setBackground(ripple(b.isSelected()?WHITE:Color.TRANSPARENT,10));
       b.setTextColor(b.isSelected()?BLUE:MUTED);
    }
    invite.setVisibility(roleIndex==1?View.VISIBLE:View.GONE);
 }

 interface Verified {Runnable submit(String verifier)throws Exception;}
 private BrowserVerification pending;
 private final Runnable checkProof=this::resumeProof;
 private void clearProof(){
    ui.removeCallbacks(checkProof);
    pending=null;
    if(proof!=null){proof.dismiss();proof=null;}
 }
 private void cancelProof(String message){
    clearProof();
    if(login!=null)login.setEnabled(true);
    info(message);
 }
 private void openBrowser(){
    if(pending==null)return;
    if(pending.expired()){cancelProof("验证已过期，请重新提交。");return;}
    ui.removeCallbacks(checkProof);
    try{startActivity(pending.open());}
    catch(ActivityNotFoundException|SecurityException e){cancelProof("无法打开浏览器，请设置可用的默认浏览器后重试。");}
 }
 private void waitForProof(BrowserVerification request){
    if(!visible){login.setEnabled(true);info("请重新提交");return;}
    pending=request;
    info("");
    proof=new AlertDialog.Builder(this).setTitle("请在浏览器完成人机验证")
       .setMessage("通过后浏览器会尝试打开站点 1147。若未自动返回，手动切回应用即可继续。")
       .setNegativeButton("取消验证",(d,w)->cancelProof("验证已取消"))
       .setPositiveButton("重新打开浏览器",null)
       .setOnCancelListener(d->cancelProof("验证已取消")).show();
    proof.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(v->openBrowser());
    openBrowser();
 }
 private void resumeProof(){
    ui.removeCallbacks(checkProof);
    BrowserVerification request=pending;
    if(request==null||!visible||busy)return;
    if(request.expired()){cancelProof("验证已过期，请重新提交。");return;}
    run(()->{
       boolean ready;
       try{
          JSONObject result=(JSONObject)call("/workspace/native/status",obj("verifier",request.verifier));
          ready=result.getBoolean("ready");
       }catch(Exception e){
          return ()->{if(request==pending)cancelProof("暂时无法确认验证结果，请检查网络后重新提交。");};
       }
       return ()->{
          if(request!=pending||!visible)return;
          if(request.expired()){cancelProof("验证已过期，请重新提交。");return;}
          if(!ready){ui.postDelayed(checkProof,1800);return;}
          clearProof();
          info("验证通过，正在提交…");
          run(()->request.task.submit(request.verifier));
       };
    });
 }
 private void guarded(String kind,Verified task){
    if(busy||proof!=null)return;
    hideKeyboard();login.setEnabled(false);info("正在连接中心…");
    run(()->{
       JSONObject cfg=get("/workspace/site-profile").getJSONObject("captcha");
       if(!cfg.optBoolean(kind.startsWith("recovery")?"login":kind))return task.submit("");
       if(!cfg.optBoolean("ready"))throw new Exception("验证服务暂不可用");
       BrowserVerification request=new BrowserVerification(kind,task);
       return ()->waitForProof(request);
    });
 }
 private void begin(){
    if(busy||login==null)return;
    String mail=email.getText().toString().trim(),pwd=password.getText().toString();
    if(mail.isEmpty()){email.setError("请填写邮箱");return;}
    if(pwd.isEmpty()){password.setError("请填写密码");return;}
    keep=remember.isChecked();
    String code=otp.isShown()?otp.getText().toString().trim():"";
    String entry=roleIndex==1?invite.getText().toString().trim():"";
    int selected=roleIndex;
    guarded("login",verifier->{
       call("/workspace/native/login",obj("email",mail,"password",pwd,"role",ROLES[selected],"entry",entry,
            "otp",code,"verifier",verifier,"remember",keep));
       if(!api.hasLogin())throw new Exception("登录会话未保存，请重新登录");
       getPreferences(0).edit().putInt("role",selected).putBoolean("remember",keep).apply();
       renewed=SystemClock.elapsedRealtime();
       return ()->{password.setText("");otp.setText("");restore();};
    });
 }
 private boolean accountEntry;
 private void accountForm(boolean recovery){
    if(busy)return;
    if(!recovery&&roleIndex==2){error("中心管理员请使用已获授权的账号登录");return;}
    String previous=email.getText().toString();
    accountEntry=true;layout();
    ScrollView outer=add(root,new ScrollView(this),0,true);
    LinearLayout form=box(false);form.setPadding(dp(22),dp(22),dp(22),dp(22));outer.addView(form);
    plain(form,"〈  返回登录",()->{if(!busy)showLogin("");});
    txt(form,recovery?"重设密码":"注册"+NAMES[roleIndex]+"账号",24,INK,true);
    email=field(form,"邮箱地址",InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_VARIATION_EMAIL_ADDRESS);
    email.setText(previous);
    EditText code=field(form,"邮箱验证码",InputType.TYPE_CLASS_TEXT);
    EditText name=recovery?null:field(form,"显示名称",InputType.TYPE_CLASS_TEXT);
    EditText entry=!recovery&&roleIndex==1?field(form,"服主邀请码（选填）",InputType.TYPE_CLASS_TEXT):null;
    password=field(form,"新密码",InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_VARIATION_PASSWORD);
    otp=null;
    String[] sent={"",""};
    button(form,"获取验证码",false,()->{
       String mail=email.getText().toString().trim(),access=entry==null?"":entry.getText().toString().trim();
       if(mail.isEmpty()){email.setError("请填写邮箱");return;}
       guarded(recovery?"recoverySend":"sendCode",verifier->{
          JSONObject response=(JSONObject)call(recovery?"/workspace/recovery/send":"/workspace/send-code",
             obj("email",mail,"entry",access,"role",ROLES[roleIndex],"verifier",verifier));
          return ()->{login.setEnabled(true);sent[0]=mail;sent[1]=response.optString("challenge");
             info(recovery?"若邮箱已登记，请查收重置验证码":"请查收验证码并在 "+response.optInt("expiresMinutes")+" 分钟内填写");};
       });
    });
    status=txt(form,"",14,MUTED,false);
    login=button(form,recovery?"保存新密码":"创建账号",true,()->{
       String mail=email.getText().toString().trim(),pwd=password.getText().toString(),pin=code.getText().toString().trim();
       String nick=recovery?"":name.getText().toString().trim(),access=entry==null?"":entry.getText().toString().trim();
       if(!recovery&&!sent[0].equals(mail)){error("请先向当前邮箱发送验证码");return;}
       if(mail.isEmpty()||pin.isEmpty()||pwd.isEmpty()||!recovery&&nick.isEmpty()){error("请填写完整信息");return;}
       guarded(recovery?"recoveryReset":"signup",verifier->{
          if(recovery)call("/workspace/recovery/reset",obj("email",mail,"password",pwd,"token",pin,"verifier",verifier));
          else call("/workspace/signup",obj("email",mail,"password",pwd,"verifier",verifier,"role",ROLES[roleIndex],
             "challenge",sent[1],"name",nick,"code",pin,"entry",access,"remember",false));
          return ()->{if(recovery){showLogin("密码已更新，请重新登录");email.setText(mail);}else restore();};
       });
    });
 }
 private void contacts(){
    run(()->{
       JSONObject p=get("/workspace/site-profile");
       String ways=s(p,"appealContacts"),mail=s(p,"supportEmail");
       String list=ways+(mail.isEmpty()||ways.contains(mail)?"":"\n邮箱  "+mail);
       return ()->{
          String draft="玩家 UID\n事发服务器\n处罚时间\n申诉原因\n证据说明";
          new AlertDialog.Builder(this).setTitle("封禁申诉")
             .setMessage("提供玩家 UID、事发服、处罚时间及证据。全局封禁由中心复核，也可以请服主或授权管理员代交。\n\n"+
                (list.trim().isEmpty()?"站点暂未公布联系方式，请联系服主。":list.trim()))
             .setPositiveButton("知道了",null).setNeutralButton("复制申诉模板",(d,w)->copy(draft))
             .setNegativeButton("复制联系方式",(d,w)->copy(list.trim())).show();
       };
    });
 }
 private void copy(String text){
    if(text.isEmpty())return;
    getSystemService(android.content.ClipboardManager.class).setPrimaryClip(ClipData.newPlainText("站点 1147",text));toast("已复制");
 }


 private static final int TEAM=12,ALERTS=13,BRANCH=14,TITLES_TAB=15,ACCOUNTS=16,SPACES=17,SETTINGS=18,GROUPBAN=19,BOT=20,HISTORY=21,COMMANDS=22,RULES=23;
 private int parentPage;
 private void home(JSONObject model){
    accountEntry=false;me=model;password=email=otp=invite=null;login=null;
    layout();
    LinearLayout title=add(root,box(true),0,false);
    title.setPadding(dp(14),dp(6),dp(8),dp(6));
    heading=txt(title,"",22,INK,true);heading.setSingleLine();heading.setEllipsize(TextUtils.TruncateAt.END);
    heading.setLayoutParams(new LinearLayout.LayoutParams(0,-2,1));
    plain(title,"刷新",()->{if(!busy)load(false);});
    Button more=plain(title,"我的",this::accountMenu);
    more.setContentDescription("我的账号和更新");
    screen=add(root,box(false),0,true);
    screen.setPadding(dp(15),0,dp(15),0);
    dock=add(root,box(true),0,false);dock.setBackgroundColor(WHITE);
    dock.setPadding(dp(4),dp(6),dp(4),dp(5));dock.setElevation(dp(2));
    open(HOME);
 }
 private void accountMenu(){
    if(busy||me==null)return;
    ArrayList<String> labels=new ArrayList<>(Arrays.asList("登录设备","检查更新   "+version(),"退出登录"));
    if(member()&&!rows(me.opt("choices")).isEmpty())labels.add(0,"切换管理空间");
    new AlertDialog.Builder(this).setTitle(s(me,"name")).setItems(labels.toArray(new String[0]),(d,i)->{
      String label=labels.get(i);
      if(label.startsWith("检查"))checkUpdates(true);
      else if(label.startsWith("切换"))spaces();
      else if(label.startsWith("退出"))signOut();else open(7);
    }).show();
 }
 private void spaces(){
    List<JSONObject> spaces=rows(me.opt("choices"));
    String[] names=new String[spaces.size()];
    for(int i=0;i<names.length;i++)names[i]=s(spaces.get(i),"name");
    new AlertDialog.Builder(this).setTitle("选择管理空间").setItems(names,(d,i)->run(()->{
       call("context",obj("context",s(spaces.get(i),"id")));
       JSONObject switched=get("overview");return ()->{filters.clear();Arrays.fill(pageSearch,null);home(switched);};
    })).show();
 }
 private void drawDock(){
    dock.removeAllViews();
    int[] candidates={HOME,1,2,3,0,7};
    List<Integer> tabs=new ArrayList<>();
    for(int k:candidates)if(allowed(k)&&tabs.size()<4)tabs.add(k);
    tabs.add(TOOLS);
    for(int k:tabs){
       boolean selected=k==page||k==TOOLS&&!tabs.contains(page);
       String text=k==1?"玩家":k==2?"目录":k==3?"封禁":k==7?"设备":TITLES[k];
       Button b=button(dock,text,false,()->{if(k!=page)open(k);});
       b.setPadding(0,dp(6),0,dp(5));b.setTextSize(12);
       b.setSelected(selected);b.setContentDescription(TITLES[k]);b.setSingleLine();
       b.setTextColor(selected?BLUE:MUTED);
       b.setBackground(ripple(selected?SOFT:Color.TRANSPARENT,15));
       b.setCompoundDrawables(null,new Glyph(k,selected?BLUE:MUTED),null,null);
       b.setCompoundDrawablePadding(dp(2));
       b.setLayoutParams(new LinearLayout.LayoutParams(0,dp(60),1));
    }
 }
 private void open(int n){
    if(me==null||!allowed(n))return;
    if(busy){if(inFlightList){generation++;busy=false;inFlightList=false;}else{toast("正在提交，请稍候");return;}}
    hideKeyboard();
    if(searchLater!=null)ui.removeCallbacks(searchLater);
    parentPage=n==HOME||n==TOOLS?HOME:page==TOOLS?TOOLS:HOME;
    page=n;term=pageSearch[n]==null?"":pageSearch[n];scope="";offset=0;days=7;banFilter="";
    liveSnapshot=null;adapter=null;people=null;screen.removeAllViews();
    heading.setText(n==9&&me.optBoolean("reviewer")?"申诉工单":TITLES[n]);
    drawDock();
    options=add(screen,box(false),0,false);
    status=txt(screen,"",12,MUTED,false);info("");
    if(n==1||n==2){
       playerPage();return;
    }
    scroll=add(screen,new ScrollView(this),0,true);content=box(false);
    content.setPadding(0,0,0,dp(18));scroll.addView(content);
    if(n==TOOLS){tools();return;}
    if(n==HOME){dashboard();load(true);return;}
    if(n==3||n==4||n==6&&member()){
       query(()->{
          List<JSONObject> choices=n==6?rows(me.opt("servers")):rows(call("community?view=servers&for="+(n==4?"staffRank":"bans"),null));
          LinkedHashMap<String,String> names=new LinkedHashMap<>();
          for(JSONObject r:choices){
             if(n==4&&!"classified".equals(s(r,"game_kind")))continue;
             names.put("server="+s(r,"id"),s(r,"name"));
             if(n==3&&!s(r,"branch_id").isEmpty())names.put("branch="+s(r,"branch_id"),"分服组 · "+s(r,"branch_name"));
          }
          return ()->{
             if(names.isEmpty()){info("暂无可查看的服务器");return;}
             LinearLayout line=add(options,box(true),0,false);
             String[] ids=names.keySet().toArray(new String[0]);scope=ids[0];
             onChoice(choose(line,names.values().toArray(new String[0]),0),i->{scope=ids[i];offset=0;load(true);});
             if(n==3)onChoice(choose(line,new String[]{"全部状态","有效","已到期","已解除"},0),i->{banFilter=new String[]{"","active","expired","revoked"}[i];offset=0;load(true);});
             if(n==4)onChoice(choose(line,new String[]{"近 1 天","近 7 天","近 30 天"},1),i->{days=new int[]{1,7,30}[i];load(true);});
             search();
          };
       });return;
    }
    if(n==TITLES_TAB||n==COMMANDS||n==RULES){
       List<JSONObject> servers=rows(me.opt("servers"));
       servers.removeIf(r->!"classified".equals(s(r,"game_kind")));
       if(servers.isEmpty()){info("暂无可用的游戏服");return;}
       String[] labels=new String[servers.size()];
       for(int i=0;i<labels.length;i++)labels[i]=s(servers.get(i),"name");
       scope=s(servers.get(0),"id");
       onChoice(choose(options,labels,0),i->{scope=s(servers.get(i),"id");load(true);});
    }
    search();
 }
 private void search(){
    if(page==0||page==3||page==5||page==6||page==8||page==ACCOUNTS||page==SPACES||page==TITLES_TAB||page==HISTORY){
       LinearLayout line=add(options,box(true),0,false);
       EditText text=field(line,page==0?"服务器名称":page==5||page==6?"完整玩家 UID":page==ACCOUNTS?"账号或邮箱":"昵称或 UID",InputType.TYPE_CLASS_TEXT);
       text.setBackground(bg(WHITE,13));text.setText(term);
       Runnable go=()->{if(!busy){hideKeyboard();term=text.getText().toString().trim();pageSearch[page]=term;offset=0;load(true);}};
       button(line,"查询",true,go);
       text.setImeOptions(EditorInfo.IME_ACTION_SEARCH);text.setOnEditorActionListener((v,action,e)->{go.run();return true;});
    }
    load(true);
 }
 private void section(String label){
    txt(content,label,15,MUTED,true).setPadding(dp(3),dp(19),0,dp(2));
 }
 private void link(String label,String hint,Runnable click){
    LinearLayout line=add(content,box(true),4,false);line.setPadding(dp(15),dp(12),dp(14),dp(12));
    line.setBackground(ripple(WHITE,14));line.setMinimumHeight(dp(54));
    LinearLayout left=add(line,box(false),8,true);
    txt(left,label,16,INK,true);
    if(!hint.isEmpty())txt(left,hint,13,MUTED,false);
    txt(line,"›",21,MUTED,false);
    line.setOnClickListener(v->click.run());
 }
 private void feature(int id,String hint){if(allowed(id))link(TITLES[id],hint,()->open(id));}
 private TextView onlineTotal,onlineHint;
 private void dashboard(){
    content.removeAllViews();
    JSONObject workspace=me.optJSONObject("workspace");
    String name=val(workspace,"name",me.optBoolean("platform")?"站点中心":s(me,"name"));
    LinearLayout intro=card(content,WHITE);
    txt(intro,name,19,INK,true);
    txt(intro,s(me,"name")+"  ·  "+(member()?"管理成员":platform()?"中心运维":"服主"),14,MUTED,false);
    if(member()&&!rows(me.opt("choices")).isEmpty())plain(intro,"切换管理空间",this::spaces);
    onlineTotal=txt(intro,"",27,BLUE,true);
    onlineHint=txt(intro,"",13,MUTED,false);
    onlineTotal.setText(rows(me.opt("servers")).size()+" 个授权服");
    onlineHint.setText(allowed(1)?"正在读取在线名单…":"可在下方查看当前授权功能");
    if(allowed(1))intro.setOnClickListener(v->open(1));
    section("常用功能");
    feature(1,"筛选在线名单、查看档案与处理违规");
    feature(2,"搜索昵称、曾用名或 UID");
    feature(0,"节点状态与进程控制");
    feature(3,"查询处罚、核对范围与提交申诉");
    if(me.optBoolean("reviewer")){feature(8,"查看提案与证据");feature(9,"复核申诉");}
    feature(13,"查看需要处理的事件");
    feature(TOOLS,"");
 }
 private void tools(){
    content.removeAllViews();
    section("玩家与治理");
    for(int i:new int[]{1,2,3,HISTORY,COMMANDS,9,8,GROUPBAN})feature(i,"");
    section("服务器与团队");
    for(int i:new int[]{0,ALERTS,TEAM,4,BRANCH,TITLES_TAB,RULES,5,6,BOT})feature(i,"");
    if(me.optBoolean("platform")){section("中心管理");feature(ACCOUNTS,"");feature(SPACES,"");feature(SETTINGS,"");}
    section("我的");
    feature(7,"");link("申诉联系方式","",this::contacts);
    link("检查更新",version(),()->checkUpdates(true));link("退出登录","",this::signOut);
 }
 @Override public void onBackPressed(){
    if(accountEntry){if(!busy)showLogin("");return;}
    if(me!=null&&page!=HOME){open(parentPage);return;}
    super.onBackPressed();
 }
 private int generation;
 private boolean inFlightList;
 private void query(Job job){if(busy)return;inFlightList=true;run(job);}
 private void load(boolean top){
    if(me==null||busy)return;
    if(page==TOOLS){open(TOOLS);return;}
    final int current=page;
    if(current==HOME&&!allowed(1)&&!me.optBoolean("platform")){
       if(!top)refreshModel();return;
    }
    if(current==HOME&&me.optBoolean("platform")){
       query(()->{
         JSONObject r=get("/api/platform/overview");return ()->{
            onlineTotal.setText(rows(r.opt("servers")).size()+" 个逻辑服");
            JSONObject counts=r.optJSONObject("totals");
            onlineHint.setText("待审核 "+val(counts,"proposals","0")+" 项    待处理申诉 "+val(counts,"appeals","0")+" 项");
         };
       });return;
    }
    if(top)info("正在读取…");
    String q=Uri.encode(term);
    String[] paths={"v2/fleet","v2/live","v2/players?q="+q+"&offset="+offset+"&server="+Uri.encode(filters.getOrDefault(2,""))+"&status="+directoryStatus,
       "community?view=bans&status="+banFilter+"&"+scope+"&q="+q+"&page="+offset,
       "community?view=rank&"+scope+"&days="+days,"game-logs?player="+q,"audit?player="+q+"&"+scope,"sessions","/api/reviews?q="+q,
       me.optBoolean("reviewer")?"/api/appeals":"ban-appeals","v2/live","overview","overview","alerts","branches","/api/servers/"+scope+"/identity",
       "accounts?q="+q+"&page="+offset,"/api/platform/workspaces?q="+q+"&page="+offset,"site-settings","ban-groups","community?view=keys","player-directory?q="+q,
       "/api/servers/"+scope+"/live","/api/servers/"+scope+(has("rule.read")||has("rule.edit")?"/rules":"/templates")};
    String path=paths[current];
    query(()->{
       if(keep&&SystemClock.elapsedRealtime()-renewed>=3600000)renew();
       long sent=SystemClock.elapsedRealtime();
       Object result=call(path,null);
       if(current==RULES){
          boolean rules=path.endsWith("/rules");
          Object templates=!rules?result:has("template.edit")||has("penalty.read")?call("/api/servers/"+scope+"/templates",null):null;
          result=obj("rules",rules?result:null,"templates",templates);
       }
       final Object payload=result;
       return ()->{
          if(current==HOME||current==1){
             liveSnapshot=(JSONObject)payload;requestTime=sent;renderPlayers(top);
          }else if(current==2)renderDirectory((JSONObject)payload);
          else if(current>=TEAM)renderTools(payload);
          else render(payload);
          if(top&&current!=1&&current!=2)scroll.scrollTo(0,0);
       };
    });
 }
 private void refreshModel(){query(()->{JSONObject x=get("overview");return ()->home(x);});}


 private String directoryStatus="";
 private Button next,prev;
 private TextView pageInfo;
 private Runnable searchLater;
 private void playerPage(){
    LinearLayout bar=add(options,box(true),0,false);
    EditText search=field(bar,page==1?"昵称、UID、角色或房间":"昵称、曾用名或 UID",InputType.TYPE_CLASS_TEXT);
    search.setBackground(bg(WHITE,12));search.setText(term);search.setImeOptions(EditorInfo.IME_ACTION_SEARCH);
    plain(bar,"清空",()->search.setText(""));
    LinearLayout selects=add(options,box(true),0,false);
    List<JSONObject> servers=rows(me.opt("servers"));
    String[] names=new String[servers.size()+1];names[0]="全部授权服";int at=0;
    for(int i=0;i<servers.size();i++){names[i+1]=s(servers.get(i),"name");if(s(servers.get(i),"id").equals(filters.get(page)))at=i+1;}
    if(at==0)filters.remove(page);
    onChoice(choose(selects,names,at),i->{
       filters.put(page,i==0?"":s(servers.get(i-1),"id"));offset=0;
       if(page==1)renderPlayers(true);else load(true);
    });
    if(page==2){
       String[] states={"","online","offline","unknown"};
       onChoice(choose(selects,new String[]{"全部状态","在线","离线","状态未知"},Arrays.asList(states).indexOf(directoryStatus)),
          i->{directoryStatus=states[i];offset=0;load(true);});
    }
    people=add(screen,new ListView(this),2,true);
    people.setDivider(new android.graphics.drawable.ColorDrawable(BG));people.setDividerHeight(dp(7));
    people.setPadding(0,dp(5),0,dp(8));people.setClipToPadding(false);
    people.setVerticalScrollBarEnabled(false);adapter=new PlayerAdapter();
    people.setAdapter(adapter);
    people.setOnItemClickListener((p,v,i,id)->{if(!busy||inFlightList)profile(adapter.getItem(i));});
    people.setOnTouchListener(new View.OnTouchListener(){
       float start=-1;
       public boolean onTouch(View v,MotionEvent e){
         if(e.getActionMasked()==MotionEvent.ACTION_DOWN)start=v.canScrollVertically(-1)?-1:e.getY();
         if(start>=0&&e.getActionMasked()==MotionEvent.ACTION_UP&&e.getY()-start>=dp(84)&&!busy){start=-1;info("正在刷新…");load(false);}
         return false;
       }
    });
    if(page==2){
       LinearLayout pager=add(screen,box(true),2,false);
       prev=plain(pager,"上一页",()->{if(!busy){offset=Math.max(0,offset-Math.max(1,elapsedPage));load(true);}});
       pageInfo=txt(pager,"",13,MUTED,false);pageInfo.setGravity(Gravity.CENTER);
       pageInfo.setLayoutParams(new LinearLayout.LayoutParams(0,-2,1));
       next=plain(pager,"下一页",()->{if(!busy){elapsedPage=adapter.getCount();offset+=elapsedPage;load(true);}});
       prev.setEnabled(false);next.setEnabled(false);
    }
    searchLater=()->{if(page==2&&detail==null){
       if(inFlightList){generation++;busy=inFlightList=false;}
       offset=0;load(true);
    }};
    search.addTextChangedListener(new TextWatcher(){
       public void beforeTextChanged(CharSequence s,int start,int count,int after){}
       public void onTextChanged(CharSequence s,int start,int before,int count){}
       public void afterTextChanged(Editable e){
          term=e.toString().trim();pageSearch[page]=term;
          if(page==1)renderPlayers(true);
          else{
             if(inFlightList){generation++;inFlightList=false;busy=false;}
             ui.removeCallbacks(searchLater);ui.postDelayed(searchLater,320);
          }
       }
    });
    search.setOnEditorActionListener((v,a,e)->{hideKeyboard();ui.removeCallbacks(searchLater);if(page==2)searchLater.run();return true;});
    load(true);
 }
 private int elapsedPage=25;
 private static class Person {
    final JSONObject record,server;
    final long expires;
    Person(JSONObject p,JSONObject host,long expiry){record=p;server=host;expires=expiry;}
    boolean current(){return server!=null&&SystemClock.elapsedRealtime()<expires;}
 }
 private final class PlayerAdapter extends BaseAdapter {
    final ArrayList<Person> items=new ArrayList<>();
    public int getCount(){return items.size();}
    public Person getItem(int i){return items.get(i);}
    public long getItemId(int i){return i;}
    void clear(){items.clear();notifyDataSetChanged();}
    void replace(ArrayList<Person> list,boolean top){
       int pos=people.getFirstVisiblePosition(),y=people.getChildCount()==0?0:people.getChildAt(0).getTop();
       Person before=pos>=0&&pos<items.size()?items.get(pos):null;
       items.clear();items.addAll(list);notifyDataSetChanged();
       if(top){people.setSelection(0);return;}
       if(before!=null)for(int i=0;i<items.size();i++){
          Person after=items.get(i);
          if(s(after.record,"uid").equals(s(before.record,"uid"))&&s(after.server,"id").equals(s(before.server,"id"))){
            people.setSelectionFromTop(i,y-people.getPaddingTop());break;
          }
       }
    }
    public View getView(int i,View recycled,ViewGroup parent){
       Person person=getItem(i);JSONObject p=person.record,server=person.server;
       LinearLayout card;TextView[] fields;
       if(recycled==null){
          card=box(true);card.setPadding(dp(14),dp(12),dp(12),dp(12));card.setBackground(ripple(WHITE,15));
          LinearLayout main=add(card,box(false),4,true);
          fields=new TextView[]{txt(main,"",17,INK,true),txt(main,"",13,MUTED,false),txt(main,"",13,MUTED,false),txt(card,"",13,BLUE,true)};
          fields[0].setMaxLines(2);fields[0].setEllipsize(TextUtils.TruncateAt.END);
          fields[3].setGravity(Gravity.END);fields[3].setMaxWidth(dp(94));
          card.setTag(fields);
       }else{card=(LinearLayout)recycled;fields=(TextView[])card.getTag();}
       fields[0].setText(val(p,"nickname","未命名玩家"));
       String state=s(p,"status");
       fields[1].setText("UID "+s(p,"uid")+"    "+(server==null?s(p,"server_name"):s(server,"name")));
       fields[2].setText(server==null?"警告 "+p.optInt("warnings")+"    封禁 "+p.optInt("bans")+"    "+date(p,"last_seen"):
          String.join("  ·  ",val(p,"role",val(p,"team","角色未知")),val(p,"location","位置未知"))+
          (p.isNull("latencyMs")?"":"  "+p.optInt("latencyMs")+" ms"));
       fields[3].setTextColor(server!=null&&p.optBoolean("isProtected")?MUTED:BLUE);
       fields[3].setText(server==null?("online".equals(state)?"在线":"offline".equals(state)?"离线":"未知")+"  ›":
          (p.optBoolean("isProtected")?"管理保护":p.optBoolean("ambiguous")?"多会话":"详情")+"  ›");
       return card;
    }
 }
 private void renderPlayers(boolean top){
    if(liveSnapshot==null)return;
    ArrayList<Person> list=new ArrayList<>();
    int valid=0,count=0,total=0;
    long now=SystemClock.elapsedRealtime();
    for(JSONObject server:rows(liveSnapshot.opt("servers"))){
       String filter=page==1?filters.getOrDefault(1,""):"";
       if(!filter.isEmpty()&&!filter.equals(s(server,"id")))continue;
       total++;
       long expires=requestTime+server.optLong("ttl");
       if(expires<=now||server.isNull("seen"))continue;
       valid++;
       for(JSONObject p:rows(server.opt("players"))){
          count++;
          if(page==1&&match(player(p)+s(server,"name")+s(p,"team")+s(p,"role")+s(p,"location")))
             list.add(new Person(p,server,expires));
       }
    }
    String summary="名单 "+valid+" / "+total+" 服";
    if(page==HOME){
       onlineTotal.setText(valid==0?"暂无实时名单":count+" 人在线");
       onlineHint.setText(summary+"    查看玩家  ›");
       info("");
    }else{
       adapter.replace(list,top);
       info((valid==0?"暂无有效名单":list.isEmpty()?"没有匹配的玩家":list.size()+" 人")+"    "+summary+"    "+clock());
    }
 }
 private String clock(){return java.time.LocalTime.now().format(java.time.format.DateTimeFormatter.ofPattern("HH:mm:ss"));}
 private void renderDirectory(JSONObject data){
    ArrayList<Person> entries=new ArrayList<>();
    for(JSONObject r:rows(data.opt("rows")))entries.add(new Person(r,null,0));
    adapter.replace(entries,true);
    next.setEnabled(data.optBoolean("more")&&!entries.isEmpty());prev.setEnabled(offset>0);
    pageInfo.setText(entries.isEmpty()?"暂无记录":(offset+1)+" – "+(offset+entries.size()));
    info(entries.isEmpty()?"没有匹配的玩家":"点击玩家查看档案");
 }
 private void profile(Person row){
    if(inFlightList){generation++;inFlightList=false;busy=false;}
    if(busy||detail!=null)return;
    hideKeyboard();
    JSONObject p=row.record;
    String uid=s(p,"uid");
    ScrollView pane=new ScrollView(this);
    LinearLayout box=box(false);box.setPadding(dp(20),dp(6),dp(20),dp(14));pane.addView(box);
    txt(box,"UID "+uid,15,INK,true).setTextIsSelectable(true);
    txt(box,row.server!=null?s(row.server,"name")+"  ·  "+s(p,"role")+"  "+s(p,"location"):s(p,"server_name"),14,MUTED,false);
    if(row.server!=null){
       if(!row.current()||p.optBoolean("ambiguous")||s(p,"session").isEmpty())txt(box,"会话不可用，请关闭并刷新名单。",14,MUTED,false);
       else if(p.optBoolean("isProtected"))txt(box,"管理保护中，无法执行处罚",14,MUTED,false);
       else{
         LinearLayout actions=add(box,box(true),8,false);
         String[] names={"警告","踢出","封禁"},keys={"warning.issue","live.kick","ban.issue"};
         for(int i=0;i<3;i++)if(has(liveSnapshot,"permissions",keys[i])){
            final int op=i;
            Button b=button(actions,names[i],false,()->{if(!busy)moderate(row,op);});
            if(i>0)b.setTextColor(RED);
            b.setLayoutParams(new LinearLayout.LayoutParams(0,dp(48),1));
         }
       }
    }
    TextView stats=txt(box,"",14,MUTED,false);stats.setPadding(0,dp(16),0,dp(12));
    detail=new AlertDialog.Builder(this).setTitle(val(p,"nickname","玩家档案")).setView(pane)
       .setPositiveButton("关闭",null).setNeutralButton("复制 UID",(d,w)->copy(uid)).create();
    detail.setOnDismissListener(d->{detail=null;if(inFlightList){generation++;busy=inFlightList=false;}});detail.show();
    if(!has("penalty.read")||uid.isEmpty())return;
    String path="v2/players/"+Uri.encode(uid);
    LinearLayout items=box(true);strip(box,items);
    LinearLayout history=add(box,box(false),2,false);
    for(String section:new String[]{"sessions","warning","ban"}){
       plain(items,section.equals("sessions")?"进出服":section.equals("warning")?"警告记录":"封禁记录",()->{
          if(busy)return;
          query(()->{
             JSONObject list=get(section.equals("sessions")?path+"?section=sessions":"player-archive?game=classified&kind="+section+"&player="+Uri.encode(uid));
             return ()->{history.removeAllViews();
                for(JSONObject r:rows(list.opt("rows"))){
                   txt(history,val(r,"server",s(r,"server_name"))+"  "+date(r,section.equals("sessions")?"entered":"at"),13,MUTED,false);
                   txt(history,section.equals("sessions")?(r.optBoolean("current")?"在线":"离开  "+date(r,"exited")):s(r,"original"),14,INK,false);
                }
                if(history.getChildCount()==0)txt(history,"暂无记录",14,MUTED,false);
             };
          });
       });
    }
    stats.setText("正在读取档案…");
    query(()->{
       JSONObject data=get(path),summary=data.getJSONObject("summary");
       return ()->stats.setText("警告 "+summary.optInt("warnings")+" 次     封禁 "+summary.optInt("bans")+" 次\n首次出现  "+date(summary,"first_seen")+"\n最近出现  "+date(summary,"last_seen"));
    });
 }
 private void moderate(Person row,int op){
    if(!row.current()){toast("名单已过期，请先刷新");return;}
    String action=new String[]{"warning","kick","ban"}[op],label=new String[]{"警告","踢出","封禁"}[op];
    String base="/api/servers/"+s(row.server,"id");
    String actor=s(liveSnapshot,"actor");
    detail.dismiss();confirmation=true;
    run(()->{
       JSONObject range=op==2?get(base+"/ban-scope"):null;
       return ()->{
          LinearLayout form=box(false);form.setPadding(dp(20),0,dp(20),0);
          txt(form,s(row.server,"name")+"   UID "+s(row.record,"uid"),14,MUTED,false);
          String warning=op==1?"玩家将立即断开连接":op==0?"警告可能触发自动处罚":"封禁会对该服生效";
          if(range!=null&&range.optJSONArray("branches")!=null&&range.optJSONArray("branches").length()>0)
             warning="同步范围  "+range.optJSONArray("branches").toString();
          txt(form,warning,14,RED,true);
          EditText why=field(form,"填写"+label+"原因",InputType.TYPE_CLASS_TEXT);
          EditText time=op==1?null:field(form,"时长，如 30m、1d 或永久",InputType.TYPE_CLASS_TEXT);
          String request=UUID.randomUUID().toString();
          AlertDialog dialog=new AlertDialog.Builder(this).setTitle(label+" · "+s(row.record,"nickname")).setView(form)
             .setNegativeButton("取消",null).setPositiveButton("确认"+label,null).create();
          dialog.setOnDismissListener(d->confirmation=false);
          dialog.show();
          dialog.getButton(-1).setOnClickListener(v->{
             String reason=why.getText().toString().trim(),duration=time==null?"":time.getText().toString().trim();
             if(reason.isEmpty()||reason.length()>180){why.setError("请填写 1 至 180 字");return;}
             if(time!=null&&!duration.matches("永久|[0-9]+|([0-9]+[dhms])+")){time.setError("请填写有效时长");return;}
             if(!row.current()){dialog.dismiss();toast("名单已过期，请刷新后核对玩家");load(true);return;}
             dialog.dismiss();
             run(()->{
                JSONObject data=obj("kind",action,"requestId",request,"player",s(row.record,"uid"),"boot",s(row.server,"boot"),
                   "session",s(row.record,"session"),"expectedActor",actor);
                if(op==1)data.put("message",reason);else data.put("original",reason).put("duration",duration);
                if(range!=null)data.put("branchStamp",s(range,"branchStamp"));
                call(base+(op==1?"/live":"/penalties"),data);
                return ()->{toast(label+"已提交，请核对执行回执");load(false);};
             });
          });
       };
    });
 }


 private interface Written { Job submit(String text); }
 private void prompt(String title,String hint,String context,Written submit){
    if(busy)return;
    LinearLayout form=box(false);form.setPadding(dp(20),dp(6),dp(20),dp(4));
    txt(form,context,14,MUTED,false);
    EditText text=field(form,hint,InputType.TYPE_CLASS_TEXT);
    text.setSingleLine(false);text.setMaxLines(4);
    AlertDialog dialog=new AlertDialog.Builder(this).setTitle(title).setView(form)
        .setNegativeButton("取消",null).setPositiveButton("继续",null).create();
    confirmation=true;dialog.setOnDismissListener(d->confirmation=false);dialog.show();
    dialog.getButton(-1).setOnClickListener(v->{
       String value=text.getText().toString().trim();
       if(value.isEmpty()){text.setError(hint);return;}
       new AlertDialog.Builder(this).setTitle("确认"+title+"？").setMessage(context+"\n\n"+value)
          .setNegativeButton("返回修改",null).setPositiveButton("确认",(d,w)->{
             if(busy)return;
             dialog.dismiss();run(submit.submit(value));
          }).show();
    });
 }
 private Runnable saved(){return ()->{toast("中心已接收");load(false);};}

 private void banActions(LinearLayout row,JSONObject r,boolean active){
    List<JSONObject> copies=rows(r.opt("records"));
    if(copies.size()>1){
       button(row,"选择批次 ("+copies.size()+")",false,()->{
          String[] labels=new String[copies.size()];
          for(int i=0;i<labels.length;i++)labels[i]="第 "+(i+1)+" 批   "+date(copies.get(i),"at");
          new AlertDialog.Builder(this).setTitle(player(r)).setItems(labels,(d,i)->{
             try{
                JSONObject selected=new JSONObject(r.toString()),entry=copies.get(i);
                selected.put("id",entry.get("id")).put("server_id",entry.get("server")).put("at",entry.get("at"));
                row.removeAllViews();
                plain(row,"重选批次",()->{row.removeAllViews();banActions(row,r,active);});
                txt(row,labels[i],13,MUTED,true);
                singleBan(row,selected,active);
             }catch(JSONException ex){toast("请刷新后重新选择");}
          }).show();
       });
    }else singleBan(row,r,active);
 }
 private void singleBan(LinearLayout row,JSONObject r,boolean active){
    boolean global=!r.isNull("proposal_id"),center=me.optBoolean("platform");
    if(active&&global){
       if(canAppeal())recordAction(row,r,false);
       if(me.optBoolean("reviewer"))button(row,"登记申诉",false,()->caseForm(r,null,true));
    }
    if(active&&!global&&r.isNull("ban_group_id")){
       if(has("proposal.submit"))button(row,"提交全局封禁",false,()->caseForm(r,null,false));
       if(has("ban.revoke")||center)button(row,"解封",false,()->{
          String impact=r.isNull("branch_batch")?"仅解除选中的本服封禁。":"解除当前可同步分服的这一批封禁。其他批次仍会生效。";
          prompt("解封","请填写解封原因",player(r)+"   "+date(r,"at")+"\n"+impact,reason->()->{
             String server=s(r,"server_id");
             JSONObject payload=obj("penaltyId",s(r,"id"),"player",s(r,"player"),"reason",reason);
             if(center)call("community",payload.put("action","ban.revoke").put("server",server));
             else call("/api/servers/"+server+"/revoke",payload);
             return saved();
          });
       });
    }
    if(center)recordAction(row,r,true);
 }
 private void caseForm(JSONObject record,List<JSONObject> sources,boolean intake){
    if(busy||editor!=null)return;
    boolean direct=sources!=null;
    if(direct&&sources.isEmpty()){toast("暂无可选事发服");return;}
    String title=intake?"登记申诉":direct?"新增全局封禁":"提交全局封禁";
    ScrollView pane=new ScrollView(this);LinearLayout form=box(false);pane.addView(form);
    form.setPadding(dp(20),dp(5),dp(20),dp(16));
    String[] names=new String[direct?sources.size():0];
    if(direct)for(int i=0;i<names.length;i++)names[i]=s(sources.get(i),"name")+"  ·  "+s(sources.get(i),"game_kind");
    if(!direct)txt(form,player(record)+"\n"+s(record,"original"),15,INK,true);
    Spinner server=direct?choose(form,names,0):null;
    EditText player=direct?field(form,"玩家 UID 或游戏账号",InputType.TYPE_CLASS_TEXT):null;
    EditText channel=intake?field(form,"申诉来源，例如 QQ 群",InputType.TYPE_CLASS_TEXT):null;
    EditText days=intake?null:field(form,"封禁天数（1 至 24855）",InputType.TYPE_CLASS_NUMBER);
    CheckBox permanent=new CheckBox(this);
    if(!intake){
       permanent.setText("永久封禁");permanent.setTextColor(INK);add(form,permanent,4,false);
       permanent.setOnCheckedChangeListener((v,b)->days.setEnabled(!b));
    }
    EditText reason=field(form,intake?"申诉内容":direct?"封禁理由":"提交说明",InputType.TYPE_CLASS_TEXT);
    reason.setSingleLine(false);reason.setMinLines(2);reason.setMaxLines(6);
    Evidence evidence=new Evidence(form);editor=evidence;
    if(!intake)txt(form,"需提供 1 至 10 张截图",13,MUTED,true);
    TextView hint=txt(form,direct?"确认后立即在该游戏的所有服生效。":"提交后由中心审核。",14,direct?RED:MUTED,false);
    AlertDialog dialog=new AlertDialog.Builder(this).setTitle(title).setView(pane)
       .setPositiveButton("核对信息",null).setNegativeButton("取消",null).create();
    dialog.setOnDismissListener(d->{if(editor==evidence)editor=null;});
    dialog.setCanceledOnTouchOutside(false);dialog.show();
    String request=UUID.randomUUID().toString();
    dialog.getButton(-1).setOnClickListener(v->{
       if(busy)return;
       int idx=server==null?-1:server.getSelectedItemPosition();
       String source=direct?s(sources.get(idx),"id"):s(record,"server_id");
       String uid=direct?player.getText().toString().trim():s(record,"player");
       String text=reason.getText().toString().trim(),origin=intake?channel.getText().toString().trim():"";
       if(uid.isEmpty()){if(direct)player.setError("请填写玩家 UID");return;}
       if(intake&&origin.isEmpty()){channel.setError("请填写来源");return;}
       String amount=intake||permanent.isChecked()?"":days.getText().toString().trim();
       if(!intake&&!permanent.isChecked()&&(!amount.matches("[1-9][0-9]{0,4}")||Integer.parseInt(amount)>24855)){days.setError("请填写有效天数或勾选永久封禁");return;}
       if(text.isEmpty()||text.length()>(intake?2000:1000)){reason.setError("请填写有效说明");return;}
       if(!intake&&evidence.files.isEmpty()){hint.setText("请先添加截图");return;}
       List<byte[]> files=new ArrayList<>(evidence.files);
       String message=uid+"\n"+(direct?names[idx]+" 同游戏全部服，立即执行\n":"")+
          (intake?origin:amount.isEmpty()?"永久封禁":amount+" 天")+"\n"+text+"\n截图 "+files.size()+" 张";
       new AlertDialog.Builder(this).setTitle("确认"+title+"？").setMessage(message)
        .setNegativeButton("继续修改",null).setPositiveButton("确认提交",(d,w)->{
           if(busy)return;
           hint.setText("正在提交…");dialog.setCancelable(false);dialog.getButton(-2).setEnabled(false);
           run(()->{
              try{
                 JSONObject payload=obj("requestId",request);
                 if(intake)payload.put("penaltyId",s(record,"id")).put("source",origin).put("body",text);
                 else{
                    payload.put("description",text).put("seconds",amount.isEmpty()?JSONObject.NULL:Integer.parseInt(amount)*86400L);
                    if(direct)payload.put("serverId",source).put("player",uid);else payload.put("localBanId",s(record,"id"));
                 }
                 send(intake?"/api/appeals":direct?"/api/platform/global-bans":"/api/servers/"+source+"/proposals",payload,files);
                 return ()->{dialog.dismiss();toast(direct?"已执行全局封禁":"已提交中心复核");load(true);};
              }catch(StationApi.Expired expired){ui.post(dialog::dismiss);throw expired;}
              catch(Exception ex){return ()->{dialog.setCancelable(true);dialog.getButton(-2).setEnabled(true);hint.setText(ex instanceof IOException?"网络异常，请核对记录后重试":ex.getMessage());};}
           });
        }).show();
    });
 }
 private void ticket(LinearLayout row,JSONObject r){
    if(!me.optBoolean("reviewer")||!"pending".equals(s(r,"status")))return;
    if(r.optBoolean("conflicted")){txt(row,"需其他审核员复核",13,MUTED,false);return;}
    for(boolean revoke:new boolean[]{false,true}){
       if(revoke&&(r.isNull("proposal_id")||!r.isNull("revoked")))continue;
       String label=revoke?"改判并解封":"维持原处罚";
       plain(row,label,()->prompt(label,"请填写复核意见",player(r)+"\n"+s(r,"original"),reason->()->{
          call("/api/appeals/decision",obj("appealId",s(r,"id"),"reason",reason,"outcome",revoke?"revoke":"uphold"));return saved();
       }));
    }
 }
 private void review(JSONObject r){
    LinearLayout row=item(player(r),s(r,"description")+"\n"+date(r,"created"),r.isNull("revoked")?s(r,"status"):"已解除");
    String id=s(r,"id");
    button(row,"查看提案",false,()->run(()->{
       JSONObject data=get("/api/reviews/"+id);
       return ()->reviewDialog(data);
    }));
 }
 private void reviewDialog(JSONObject data){
    String path="/api/reviews/"+s(data,"id");
    ScrollView pane=new ScrollView(this);LinearLayout box=box(false);pane.addView(box);
    box.setPadding(dp(20),dp(6),dp(20),dp(10));
    txt(box,s(data,"server_name")+"   "+s(data,"submitter_name"),14,MUTED,false);
    txt(box,s(data,"description"),16,INK,false).setTextIsSelectable(true);
    txt(box,val(data,"final_original",s(data,"reason")),14,MUTED,false);
    AlertDialog dialog=new AlertDialog.Builder(this).setTitle(player(data)).setView(pane).setNegativeButton("关闭",null).create();
    if(data.isNull("evidence_removed_at"))for(int i=0;i<Math.min(10,data.optInt("evidence_count",1));i++){
       final int index=i;
       plain(box,"查看证据 "+(i+1),()->run(()->{
          byte[] image=api.evidence(path+"/evidence?index="+index);
          return ()->{if(dialog.isShowing())preview(image);};
       }));
    }
    if("Pending".equals(s(data,"status"))){
       if(data.optBoolean("own"))txt(box,"本人提案，需交其他审核员处理",14,MUTED,false);
       else if(!s(data,"handler").isEmpty()&&!data.optBoolean("mine"))txt(box,s(data,"handler")+" 正在审核",14,MUTED,false);
       else {
          boolean mine=data.optBoolean("mine");
          plain(box,mine?"释放提案":"领取提案",()->{
             if(busy)return;
             dialog.dismiss();
             run(()->{call(path+"/claim",obj("action",mine?"release":"claim"));
                JSONObject updated=get(path);return ()->reviewDialog(updated);});
          });
          plain(box,"驳回提案",()->{
             dialog.dismiss();
             prompt("驳回提案","填写审核意见",player(data),reason->()->{
                call("/api/reviews/decision",obj("action","reject","proposalId",s(data,"id"),"reason",reason,"original",s(data,"description"),"custom",""));
                return saved();
             });
          });
          plain(box,"批准并封禁",()->{
             dialog.dismiss();
             prompt("批准并封禁","填写审核意见",player(data)+"\n"+s(data,"description")+"\n执行建议期限  "+
                (data.isNull("suggested_seconds")?"永久":s(data,"suggested_seconds")+" 秒")+"，该游戏全部服生效。",reason->()->{
                call("/api/reviews/decision",obj("action","approve","proposalId",s(data,"id"),"reason",reason,
                  "original",s(data,"description"),"seconds",data.opt("suggested_seconds"),"custom",""));return saved();
             });
          });
       }
    }
    if(!data.isNull("ban_id")&&data.isNull("revoked")){
       plain(box,"解除全局封禁",()->{
          dialog.dismiss();
          prompt("解除全局封禁","填写解除理由",player(data)+"\n仅解除选中的全局封禁。",reason->()->{
             call("/api/reviews/revoke",obj("banId",s(data,"ban_id"),"reason",reason));return saved();
          });
       });
    }
    dialog.show();
 }
 private void renderTools(Object result){
    JSONObject data=result instanceof JSONObject?(JSONObject)result:new JSONObject();
    List<JSONObject> entries=rows(result);
    content.removeAllViews();info("更新于 "+clock());
    switch(page){
      case TEAM:{
        List<JSONObject> groups=rows(data.opt("groups"));
        if(!groups.isEmpty())button(content,"分配成员权限组",true,()->{
           String[] names=new String[groups.size()];
           for(int i=0;i<names.length;i++)names[i]=s(groups.get(i),"name");
           new AlertDialog.Builder(this).setTitle("选择权限组").setItems(names,(dlg,i)->
              prompt("分配权限组","成员邮箱","目标权限组  "+names[i],mail->()->{
                 call("member",obj("action","assign","email",mail,"group",s(groups.get(i),"id")));return saved();
              })).show();
        });
        section("管理成员  "+rows(data.opt("members")).size());
        for(JSONObject r:rows(data.opt("members")))item(s(r,"email"),s(r,"group_name"),"");
        section("权限组  "+groups.size());
        for(JSONObject r:groups)item(s(r,"name"),strings(r.optJSONArray("permissions")),"");
        break;
      }
      case ALERTS:
        for(JSONObject r:entries){
           boolean ack=!r.isNull("acknowledged_at");
           LinearLayout row=actionRow(val(r,"subject",s(r,"code")),s(r,"code")+"\n"+date(r,"seen"),ack?"已确认":"待处理");
           if(me.optBoolean("platform")||"owner".equals(s(me,"role"))){
              String path="alerts/"+s(r,"alert_key")+"/acknowledgment";
              confirm(row,ack?"恢复待处理":"确认告警",s(r,"subject"),path,()->{
                 call(path,obj("action",ack?"reopen":"acknowledge","occurrence",s(r,"occurrence")));return saved();
              });
           }
        }break;
      case BRANCH:
        for(JSONObject group:rows(data.opt("groups"))){
           LinearLayout row=item(s(group,"name"),strings(group.optJSONArray("features")),group.optBoolean("enabled")?"正在同步":"已暂停");
           for(JSONObject r:rows(data.opt("servers")))if(s(group,"id").equals(s(r,"branch_id")))
              txt(row,(s(group,"leader").equals(s(r,"id"))?"主服    ":"分服    ")+s(r,"name"),15,INK,false);
        }break;
      case TITLES_TAB:{
         JSONObject delivery=data.optJSONObject("delivery");
         if(delivery!=null)info(delivery.optBoolean("confirmed")?"插件已确认":delivery.optBoolean("issued")?"已下发，待插件确认":"等待节点拉取");
         titleList(data);break;
      }
      case ACCOUNTS:
        for(JSONObject r:rows(data.opt("accounts")))item(s(r,"name"),val(r,"email",s(r,"id")),r.isNull("disabled_at")?"启用":"停用");
        morePages(data);break;
      case SPACES:
        for(JSONObject r:rows(data.opt("workspaces")))item(s(r,"name"),"服主  "+s(r,"owner_name")+"\n管理成员  "+r.optInt("members")+" 人","在线 "+r.optInt("connected")+" / "+r.optInt("instances")+" 服");
        morePages(data);break;
      case SETTINGS:{
         JSONObject policy=data.optJSONObject("policy");
         if(policy==null)break;
         item(s(policy,"siteName"),s(policy,"siteDescription"),policy.optBoolean("maintenance")?"维护中":"正常运行");
         for(String key:new String[]{"loginAnnouncement","supportEmail"}){
            String name=key.equals("loginAnnouncement")?"登录公告":"支持邮箱";
            LinearLayout box=item(name,val(policy,key,"未填写"),"");
            plain(box,"修改"+name,()->prompt("修改"+name,"请输入"+name,"当前  "+val(policy,key,"未填写"),value->()->{
               JSONObject copy=new JSONObject(policy.toString());copy.put(key,value);
               call("site-settings",obj("revision",data.get("revision"),"policy",copy));return saved();
            }));
         }
         button(content,"查看申诉渠道",false,this::contacts);break;
      }
      case GROUPBAN:
        for(JSONObject group:entries)link(s(group,"name"),"查看本组处罚",()->run(()->{
           List<JSONObject> penalties=rows(call("ban-groups/"+s(group,"id")+"/penalties",null));
           return ()->{
              StringBuilder details=new StringBuilder();
              for(JSONObject r:penalties)details.append(player(r)).append("   ").append(s(r,"original")).append("\n").append(date(r,"at")).append("\n\n");
              new AlertDialog.Builder(this).setTitle(s(group,"name")).setMessage(details.length()==0?"本组没有处罚":details).setPositiveButton("关闭",null).show();
           };
        }));break;
      case BOT:
        item("群助手",entries.isEmpty()?"尚未生成密钥":"密钥尾号  "+s(entries.get(0),"suffix"),entries.isEmpty()?"":date(entries.get(0),"created"));
        link("复制查询地址",StationApi.SITE+"/bot/v1/query",()->copy(StationApi.SITE+"/bot/v1/query"));break;
      case HISTORY:
        for(JSONObject r:rows(data.opt("rows"))){
          LinearLayout row=actionRow(player(r),"警告 "+r.optInt("warnings")+" 次   封禁 "+r.optInt("bans")+" 次",date(r,"at"));
          plain(row,"详情",()->run(()->{
             JSONObject archive=get("player-archive?player="+Uri.encode(s(r,"player"))+"&game="+Uri.encode(s(r,"game_kind")));
             return ()->{
                StringBuilder details=new StringBuilder();
                for(JSONObject record:rows(archive.opt("rows")))details.append(s(record,"server_name")).append("   ").append(date(record,"at")).append("\n")
                   .append("ban".equals(s(record,"kind"))?"封禁  ":"警告  ").append(s(record,"original")).append("\n\n");
                new AlertDialog.Builder(this).setTitle(player(r)).setMessage(details.length()==0?"暂无记录":details).setPositiveButton("关闭",null).show();
             };
          }));
        }break;
      case COMMANDS:{
        JSONObject snapshot=data.optJSONObject("snapshot");
        if(has("live.broadcast")&&snapshot!=null&&snapshot.optBoolean("current")){
           String server=scope;
           button(content,"发送全服广播",true,()->prompt("发送广播","输入广播内容","当前所选服务器的所有在线玩家都可见。",text->()->{
              call("/api/servers/"+server+"/live",obj("kind","broadcast","message",text,"requestId",UUID.randomUUID().toString()));return saved();
           }));
        }
        section("最近指令");
        for(JSONObject r:rows(data.opt("commands")))item(s(r,"kind")+"  "+val(r,"nickname",s(r,"target")),date(r,"created"),s(r,"status"));
        if(rows(data.opt("commands")).isEmpty())txt(content,"暂无回执",14,MUTED,false);break;
      }
      case RULES:
        for(JSONObject r:rows(data.opt("rules")))item("累计警告 "+s(r,"threshold")+" 次",s(r,"action"),r.optBoolean("enabled")?"已启用":"停用");
        for(JSONObject r:rows(data.opt("templates")))item(val(r,"tag","处罚模板"),s(r,"body"),"");break;
    }
    if(content.getChildCount()==0)txt(content,"暂无记录",15,MUTED,false);
 }
 private String strings(JSONArray list){
    List<String> values=new ArrayList<>();
    if(list!=null)for(int i=0;i<list.length();i++)values.add(list.optString(i));
    return TextUtils.join("、",values);
 }
 private void morePages(JSONObject data){
    if(offset>0)button(content,"上一页",false,()->{if(!busy){offset--;load(true);}});
    if(data.optBoolean("hasMore")||data.optBoolean("more"))button(content,"下一页",false,()->{if(!busy){offset++;load(true);}});
 }
 private void titleList(JSONObject data){
    String[] sources={"members","groups","nativeTitles","inherited"};
    String[] labels={"个人","身份组","原生","继承"};
    for(int i=0;i<sources.length;i++)for(JSONObject r:rows(data.opt(sources[i]))){
       boolean group=i==1;
       String name=group?s(r,"name"):player(r);
       Object title=r.opt(group?"title":"effective_title");
       if(title instanceof String)try{title=new JSONArray((String)title);}catch(JSONException ignored){}
       StringBuilder value=new StringBuilder();
       for(JSONObject part:rows(title))value.append(s(part,"text"));
       if(!match(name+value))continue;
       LinearLayout row=actionRow(name,value.length()==0?"暂无称号":value.toString(),labels[i]+"  "+s(r,"group_name"));
       if(i==0&&!r.isNull("revision")){
          String server=scope;
          plain(row,"编辑",()->prompt("设置个人称号","填写 1 至 48 字",name+"\n替换为单色称号，权限不变。已开启同步的主服会同步到分服。",text->()->{
             if(text.codePointCount(0,text.length())>48)throw new Exception("称号最多 48 字");
             call("/api/servers/"+server+"/identity",obj("action","title.set","mode","personal","uid",s(r,"uid"),"revision",r.get("revision"),
                "title",new JSONArray().put(obj("text",text,"color","#FFFFFF"))));return saved();
          }));
       }
    }
 }

 private String player(JSONObject r){String uid=val(r,"uid",s(r,"player"));return s(r,"nickname").isEmpty()?uid:s(r,"nickname")+"    ·    "+uid;}

 private void fleetActions(LinearLayout tile,JSONObject server,JSONObject fleet){
    String id=s(server,"id"),name=s(server,"name");
    String actor=s(fleet,"actor");
    boolean owner="owner".equals(s(me,"role"));
    boolean center=me.optBoolean("platform");
    JSONObject plugin=fleet.optJSONObject("plugin"),offer=server.optJSONObject("offer");
    boolean panel=server.optBoolean("mcsm");
    if(owner&&offer!=null&&offer.optBoolean("ready")&&plugin!=null&&!server.optBoolean("center_locked")){
       String version=s(server,"plugin_version")+" → "+s(plugin,"latest");
       String effect=panel||server.optBoolean("plugin_online")||"running".equals(s(server,"process_status"))?
          "可能会停止并重启游戏，在线玩家会断开。":"游戏将保持停止，下次启动时核对版本。";
       String risk=server.optBoolean("panel_http")?"\n面板使用 HTTP，密钥和插件将明文传输。":"";
       button(tile,"更新插件   "+version,false,()->{
          if(busy)return;
          confirmation=true;
          AlertDialog dialog=new AlertDialog.Builder(this).setTitle("确认更新插件？")
             .setMessage(name+"   "+version+"\n"+effect+risk).setNegativeButton("取消",null)
             .setPositiveButton("更新",(d,w)->run(()->{
                JSONObject request=obj("actor",actor,"current",s(server,"plugin_version"),"digest",plugin.get("digest"),
                   "revision",server.get("revision"),"credential",server.get("credential_revision"));
                if(panel)request.put("panelStamp",server.get("panel_stamp")).put("boot",server.opt("plugin_boot"))
                     .put("resume",server.optBoolean("plugin_online")).put("allowHttp",server.optBoolean("panel_http"));
                call("v2/fleet/"+id+"/plugin-update",request);return saved();
             })).create();
          dialog.setOnDismissListener(d->confirmation=false);dialog.show();
       });
    }
    if(server.optBoolean("center_locked")||server.optBoolean("update_only")||(!owner&&!center)
       ||!"classified".equals(s(server,"game_kind"))||(!server.optBoolean("issued")&&!panel))return;
    LinearLayout actions=box(true);strip(tile,actions);
    plain(actions,"文件管理",()->desk(server,actor,"list","",0));
    if(center&&server.optBoolean("issued"))plain(actions,"主机进程",()->desk(server,actor,"processes","",0));
    if(panel)plain(actions,"实例状态",()->desk(server,actor,"info","",0));
 }
 private void desk(JSONObject server,String actor,String action,String path,int index){
    if(busy)return;
    String url="v2/fleet/"+s(server,"id")+"/desk";
    run(()->{
       JSONObject data=(JSONObject)call(url,obj("actor",actor,"action",action,"page",index,"path",path));
       return ()->{
          if(data==null){error("节点没有返回数据");return;}
          AlertDialog.Builder dialog=new AlertDialog.Builder(this).setTitle(s(server,"name")).setNegativeButton("关闭",null);
          if(action.equals("info")){
             dialog.setMessage("实例状态  "+s(data,"status")+"\nPID  "+val(data,"pid","—")+"\n自动启动  "+(data.optBoolean("auto")?"开":"关")+"\n自动重启  "+(data.optBoolean("restart")?"开":"关")).show();
             return;
          }
          String parent=path.contains("/")?path.substring(0,path.lastIndexOf('/')):"";
          if(action.equals("read")){
             ScrollView scroller=new ScrollView(this);LinearLayout file=box(false);scroller.addView(file);
             file.setPadding(dp(16),0,dp(16),dp(8));txt(file,path,14,MUTED,true);
             EditText edit=field(file,"文本内容",InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_FLAG_MULTI_LINE);
             edit.setSingleLine(false);edit.setHorizontallyScrolling(false);edit.setTypeface(Typeface.MONOSPACE);edit.setTextSize(13);
             String original=s(data,"text");edit.setText(original);
             boolean writable=!path.toLowerCase(Locale.ROOT).endsWith(".log")&&!s(data,"hash").isEmpty();
             if(!writable){edit.setKeyListener(null);edit.setTextIsSelectable(true);}
             dialog.setView(scroller).setNeutralButton("上级目录",(d,w)->desk(server,actor,"list",parent,index));
             if(writable)dialog.setPositiveButton("保存",null);
             AlertDialog editor=dialog.show();editor.setCanceledOnTouchOutside(false);
             if(writable)editor.getButton(-1).setOnClickListener(v->{
                String text=edit.getText().toString();
                if(original.equals(text)){toast("文件没有修改");return;}
                new AlertDialog.Builder(this).setTitle("确认保存？").setMessage("将覆盖 "+s(server,"name")+" 的 "+path)
                  .setNegativeButton("继续编辑",null).setPositiveButton("保存",(d,w)->{
                    if(busy)return;
                    editor.setCancelable(false);editor.getButton(-1).setEnabled(false);editor.getButton(-2).setEnabled(false);editor.getButton(-3).setEnabled(false);
                    run(()->{
                       try{
                         call(url,obj("action","save","actor",actor,"path",path,"text",text,"hash",data.get("hash")));
                         return ()->{editor.dismiss();toast("已保存");desk(server,actor,"list",parent,index);};
                       }catch(StationApi.Expired ex){ui.post(editor::dismiss);throw ex;}
                       catch(Exception ex){return ()->{
                          editor.setCancelable(true);editor.getButton(-1).setEnabled(true);editor.getButton(-2).setEnabled(true);editor.getButton(-3).setEnabled(true);
                          toast(ex instanceof IOException?"网络异常，请核对后重试":ex.getMessage());
                       };}
                    });
                  }).show();
             });
             return;
          }
          boolean processes=action.equals("processes");
          List<JSONObject> entries=rows(data.opt("items"));
          String[] names=new String[entries.size()];
          for(int i=0;i<names.length;i++){
             JSONObject row=entries.get(i);
             names[i]=processes?val(row,"pid","—")+"   "+s(row,"name"):
                  (row.optBoolean("folder")?"目录    ":row.optBoolean("readable")?"文本    ":"文件    ")+s(row,"name");
          }
          dialog.setTitle(processes?"主机进程":s(server,"name")+"   /"+path);
          if(names.length==0)dialog.setMessage("暂无内容");
          else dialog.setItems(names,(d,i)->{
             if(processes)return;
             JSONObject entry=entries.get(i);
             if(!entry.optBoolean("folder")&&!entry.optBoolean("readable")){toast("此文件不支持文本预览");return;}
             String file=(path.isEmpty()?"":path+"/")+s(entry,"name");
             desk(server,actor,entry.optBoolean("folder")?"list":"read",file,entry.optBoolean("folder")?0:index);
          });
          if(index>0)dialog.setNeutralButton("上一页",(d,w)->desk(server,actor,action,path,index-1));
          else if(!path.isEmpty())dialog.setNeutralButton("上级目录",(d,w)->desk(server,actor,action,parent,0));
          if(!processes&&(index+1)*50<data.optInt("total"))dialog.setPositiveButton("下一页",(d,w)->desk(server,actor,action,path,index+1));
          dialog.show();
       };
    });
 }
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
 private boolean match(String x){return x.toLowerCase(Locale.ROOT).contains(term.toLowerCase(Locale.ROOT));}
 private void render(Object result){
   JSONObject data=result instanceof JSONObject?(JSONObject)result:null;
   List<JSONObject> a=rows(data==null?result:data.opt("rows"));
   content.removeAllViews();int count=0,online=0,total=0;
   if(page==8&&me.optBoolean("platform"))button(content,"新增全局封禁",true,()->run(()->{
      List<JSONObject> sources=rows(call("/api/platform/global-bans/sources",null));
      return ()->caseForm(null,sources,false);
   }));
   for(JSONObject r:a){
     if(page==0){
       if(!r.isNull("retired_at"))continue;
       total++;online+=r.optInt("players");
       if(!match(s(r,"name")+s(r,"workspace")+s(r,"id")))continue;
       boolean managed="managed".equals(s(r,"process_owner"));
       String host=managed?"节点守护 "+val(r,"node_version","—"):r.optBoolean("mcsm")?"MCSManager":"外部托管";
       LinearLayout l=item(s(r,"name"),host+"    插件 "+val(r,"plugin_version","—")+"\n最近回报 "+date(r,"plugin_seen")+(s(r,"startup_hint").isEmpty()?"":"\n"+s(r,"startup_hint")),round(r)+"    ·    "+val(r,"players","—")+" 人");
       if(!"observer".equals(s(r,"duty")))fleetActions(l,r,data);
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
     if(page==3){
       String state=r.isNull("expires")?"永久":"至 "+date(r,"expires");
       try{if(java.time.Instant.parse(s(r,"expires")).isBefore(java.time.Instant.now()))state="已到期";}catch(Exception ignored){}
       LinearLayout row=actionRow(player(r),(r.isNull("proposal_id")?"":"全局  ·  ")+s(r,"original")+"\n"+s(r,"actor_name")+"   "+date(r,"at"),!r.isNull("revoked")?"已解除":state);
       banActions(row,r,"active".equals(s(r,"state")));
     }
     if(page==4){long sec=r.optLong("seconds");item((count+1)+"   "+val(r,"label",val(r,"nickname",s(r,"uid"))),"UID "+s(r,"uid"),sec/3600+" 小时 "+sec%3600/60+" 分 "+sec%60+" 秒");}
     if(page==5||page==6)item(val(r,"kind",s(r,"operation"))+"    ·    "+val(r,"server_name","中心"),page==5?player(r)+(s(r,"other_player").isEmpty()?"":" → "+val(r,"other_nickname",s(r,"other_player"))):val(r,"actor_name",s(r,"actor"))+"   "+s(r,"reason"),date(r,"at"));
     if(page==7){
       LinearLayout l=item(val(r,"client_label","未命名设备"),date(r,"created_at")+" 登录\n"+date(r,"expires")+" 到期",r.optBoolean("current")?"本机":"");
       if(!r.optBoolean("current")){String url="sessions/"+s(r,"session_id")+"/revoke";confirm(l,"撤销会话",s(r,"client_label"),url,()->{call(url,new JSONObject());return ()->load(false);});}
     }
     if(page==9){
       LinearLayout row=item(player(r),date(r,"created")+"    "+s(r,"body")+"\n"+s(r,"decision"),"pending".equals(s(r,"status"))?"待复核":"已处理");
       ticket(row,r);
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
     if(page==8)review(r);
     count++;
   }
   if(count==0)txt(content,"暂无符合条件的记录",15,MUTED,false);
   if(page==3&&data!=null)morePages(data);
   String now=java.time.LocalTime.now().format(java.time.format.DateTimeFormatter.ofPattern("HH:mm:ss"));
   info((page==0?"在用 "+total+" 服    在线 "+online+" 人    ":page==1?"有效名单 "+total+" / "+a.size()+"    在线 "+online+" 人    ":"")+"更新于 "+now);
 }
}
