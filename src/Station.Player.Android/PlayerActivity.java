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

public abstract class PlayerActivity extends Activity implements Port {
 private NativeDesk desk;
 private int roleIndex,generation;
 private boolean dark,loadingPage;
 private String pendingDownload;
 private JSONObject pendingPayload;
 private int INK=0xff1d1d1f,MUTED=0xff646469,BLUE=0xff0066cc,GREEN=0xff00785e,WHITE=0xffffffff,BG=0xfff5f5f7,SOFT=0xffe6f1ff,LINE=0xffdedee3,RED=0xffbe3223;
 private static final String[] ROLES={"owner","member","platform"};
 private static final String[] NAMES={"服主","管理成员","中心运维"};
 private final Handler ui=new Handler(Looper.getMainLooper());
 private final ExecutorService pool=Executors.newSingleThreadExecutor();
 private StationApi api;
 private boolean busy,visible,keep;
 private long renewed;
 private JSONObject me;
 private LinearLayout root,content,dock;
 private TextView status;
 private ScrollView scroll;
 private EditText email,password,otp,invite;
 private CheckBox remember;
 private Button login;
 private AlertDialog proof,detail;
 private boolean confirmation;
 protected abstract void checkUpdates(boolean manual);
 private int dp(int v){return Math.round(v*getResources().getDisplayMetrics().density);}
 private GradientDrawable frost(int radius){return bg(BLUE,radius);}
 private String version(){try{String name=getPackageManager().getPackageInfo(getPackageName(),0).versionName;return name==null?"":name;}catch(Exception e){return "";}}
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
   if(code==635){if(speech!=null&&result==RESULT_OK&&intent!=null&&intent.getData()!=null)speech.file(intent.getData());return;}
   if(code==634){
      String path=pendingDownload;JSONObject body=pendingPayload;pendingDownload=null;pendingPayload=null;
      if(path==null||result!=RESULT_OK||intent==null||intent.getData()==null)return;
      Uri dest=intent.getData();info("正在下载…");
      run(()->{
         File tmp=File.createTempFile("station-export-",".tmp",getCacheDir());
         try(OutputStream out=getContentResolver().openOutputStream(dest,"wt")){
             if(out==null)throw new IOException();
             api.download(path,body,tmp);
             try(InputStream in=new FileInputStream(tmp)){
                int n;byte[] buf=new byte[65536];while((n=in.read(buf))!=-1)out.write(buf,0,n);
             }
         }finally{tmp.delete();}
         return ()->{info("文件已保存");if(body!=null&&body.optBoolean("reissue"))desk.open(desk.page);};
      });return;
   }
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
   Spinner s=new Spinner(this);ArrayAdapter<String> a=new ArrayAdapter<String>(this,android.R.layout.simple_spinner_item,choices){
     public View getView(int position,View convert,ViewGroup group){
        TextView t=(TextView)super.getView(position,convert,group);
        t.setTextColor(INK);t.setTextSize(14);t.setSingleLine();t.setEllipsize(android.text.TextUtils.TruncateAt.END);
        t.setPadding(dp(10),dp(8),dp(8),dp(8));t.setGravity(Gravity.CENTER_VERTICAL);
        Path path=new Path();path.moveTo(3,5);path.lineTo(8,10);path.lineTo(13,5);
        android.graphics.drawable.ShapeDrawable arrow=new android.graphics.drawable.ShapeDrawable(new android.graphics.drawable.shapes.PathShape(path,16,16));
        Paint stroke=arrow.getPaint();stroke.setAntiAlias(true);stroke.setStyle(Paint.Style.STROKE);
        stroke.setStrokeCap(Paint.Cap.ROUND);stroke.setStrokeJoin(Paint.Join.ROUND);stroke.setColor(MUTED);stroke.setStrokeWidth(1.65f);
        arrow.setBounds(0,0,dp(16),dp(16));t.setCompoundDrawablesRelative(null,null,arrow,null);
        return t;
     }
     public View getDropDownView(int position,View convert,ViewGroup group){
        TextView t=(TextView)super.getDropDownView(position,convert,group);
        t.setTextColor(INK);t.setTextSize(15);t.setMinHeight(dp(48));return t;
     }
   };
   a.setDropDownViewResource(android.R.layout.simple_spinner_dropdown_item);
   s.setPopupBackgroundDrawable(bg(WHITE,10));s.setBackground(outline(11,WHITE));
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
    me=null;api.clear();editor=null;desk=null;
    if(detail!=null)detail.dismiss();
 }
 interface Job{Runnable run()throws Exception;}
 private void run(Job job){
    if(busy||isDestroyed()||isFinishing())return;
    busy=true; final int runId=++generation;
    pool.execute(()->{
        try{
            Runnable response=job.run();
            ui.post(()->{if(runId!=generation)return;busy=false;loadingPage=false;if(!isDestroyed()&&!isFinishing())response.run();});
        }catch(Exception ex){
            ui.post(()->{
               if(runId!=generation)return;
               busy=false;loadingPage=false;confirmation=false;if(isDestroyed()||isFinishing())return;
               clearProof();
               if(ex instanceof StationApi.Expired){forget();showLogin("登录已过期，请重新登录。");return;}
               if(detail!=null)detail.dismiss();
               if(desk!=null)desk.loadFailed();
               if(login!=null){if(!accountEntry)login.setText("登录");login.setEnabled(true);}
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
    dark=getPreferences(0).getBoolean("dark",(getResources().getConfiguration().uiMode&48)==32);
    if(dark){
       setTheme(android.R.style.Theme_Material_NoActionBar);
       INK=0xfff5f7fa;MUTED=0xffaebacd;BLUE=0xff72b3ff;GREEN=0xff6cd5b1;WHITE=0xff1c1c1e;
       BG=0xff101011;SOFT=0xff193351;LINE=0xff363638;RED=0xffff857a;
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
 @Override protected void onPause(){if(speech!=null){speech.held=false;speech.stopPlayer();}visible=false;ui.removeCallbacks(tick);ui.removeCallbacks(checkProof);super.onPause();}
 @Override protected void onDestroy(){releaseVoice();
    clearProof();
    if(detail!=null)detail.dismiss();
    ui.removeCallbacksAndMessages(null);pool.shutdownNow();pendingDownload=null;pendingPayload=null;super.onDestroy();
 }
 private final Runnable tick=new Runnable(){public void run(){
    if(!visible)return;
    if(!busy&&!confirmation&&pendingDownload==null&&editor==null&&detail==null&&hasWindowFocus()){
       if(me!=null){
          if(desk!=null&&desk.autoRefresh&&!desk.editing&&("home".equals(desk.page)||"live".equals(desk.page))&&!(getCurrentFocus() instanceof EditText))desk.refresh();
          else if(keep&&SystemClock.elapsedRealtime()-renewed>=3600000)PlayerActivity.this.run(()->{renew();return ()->{};});
       }
    }
    ui.postDelayed(this,6000);
 }};
 private void renew()throws Exception{
    if(call("native-renew",new JSONObject())==null)keep=false;
    renewed=SystemClock.elapsedRealtime();
 }
 private void signOut(){releaseVoice();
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
    accountEntry=false;layout();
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
 public void copy(String text){
    if(text.isEmpty())return;
    getSystemService(android.content.ClipboardManager.class).setPrimaryClip(ClipData.newPlainText("站点 1147",text));toast("已复制");
 }
 private void home(JSONObject model){
    me=model;password=null;otp=null;login=null;
    desk=new NativeDesk(this,new V(me));desk.open("home");
 }
 public void request(String path,V payload,boolean images,Done success){
    if(busy){toast("请稍候");return;}
    loadingPage=payload==null;
    JSONObject body=payload==null?null:(JSONObject)payload.data;
    ArrayList<byte[]> files=images&&editor!=null?new ArrayList<>(editor.files):null;
    run(()->{
       if(keep&&SystemClock.elapsedRealtime()-renewed>=3600000)renew();
       Object value=files==null?call(path,body):send(path,body,files);
       return ()->{info("");success.accept(new V(value));};
    });
 }
 public void download(String path,V payload,String name){
    if(busy||pendingDownload!=null)return;
    pendingDownload=path;pendingPayload=payload==null?null:(JSONObject)payload.data;
    Intent choose=new Intent(Intent.ACTION_CREATE_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE)
       .setType(name.endsWith(".csv")?"text/csv":name.endsWith(".zip")?"application/zip":"application/octet-stream").putExtra(Intent.EXTRA_TITLE,name);
    try{startActivityForResult(choose,634);}catch(ActivityNotFoundException e){pendingDownload=null;pendingPayload=null;error("未找到系统文件选择器");}
 }
 public void picture(String path){
    run(()->{
       byte[] data=path.startsWith("appeal-image/")?Base64.getDecoder().decode(get(path).getString("image")):api.evidence(path);
       return ()->preview(data);
    });
 }
 public void confirm(String title,String detailText,Runnable yes){
    if(busy||confirmation)return;confirmation=true;
    AlertDialog dialog=new AlertDialog.Builder(this).setTitle(title).setMessage(detailText)
       .setNegativeButton("取消",null).setPositiveButton("确认",(d,w)->yes.run()).create();
    dialog.setOnDismissListener(d->confirmation=false);dialog.show();
 }
 public void message(String text){toast(text);}
 public void logout(){signOut();}
 public void updates(){checkUpdates(true);}
 public void theme(){getPreferences(0).edit().putBoolean("dark",!dark).apply();recreate();}
 public String read(String k){return getPreferences(0).getString(k,"");}
 public void store(String k,String value){getPreferences(0).edit().putString(k,value).apply();}
 public int images(){return editor==null?0:editor.files.size();}
 @Override public void onBackPressed(){
    if(busy){toast("请求处理中，请稍候");return;}
    if(desk!=null&&(desk.editing||!"home".equals(desk.page))){desk.back();return;}
    if(accountEntry){showLogin("");return;}
    super.onBackPressed();
 }
 private void go(Runnable action){
    if(busy&&loadingPage){generation++;busy=false;loadingPage=false;}
    if(busy){toast("请稍候");return;}hideKeyboard();action.run();
 }
 private GradientDrawable outline(int radius,int bgColor){
    GradientDrawable d=bg(bgColor,radius);d.setStroke(Math.max(1,dp(1)),LINE);return d;
 }
 private LinearLayout area(LinearLayout parent){
    LinearLayout pane=add(parent,box(false),13,false);pane.setBackground(outline(19,WHITE));
    pane.setPadding(dp(15),dp(13),dp(15),dp(13));return pane;
 }
 private void rule(LinearLayout parent){
    View line=add(parent,new View(this),8,false);line.setBackgroundColor(LINE);line.getLayoutParams().height=Math.max(1,dp(1));
 }
 private void icon(LinearLayout parent,String key,int color,int size){
    String filename="nav_"+("find".equals(key)?"directory":key).toLowerCase(Locale.ROOT);
    int res=getResources().getIdentifier(filename,"drawable",getPackageName());
    if(res==0)return;
    ImageView v=new ImageView(this);v.setImageResource(res);v.setColorFilter(color);
    parent.addView(v,dp(size),dp(size));
 }
 private TextView grow(LinearLayout parent,String label,int size,int color,boolean bold){
    TextView t=txt(parent,label,size,color,bold);t.setLayoutParams(new LinearLayout.LayoutParams(0,-2,1));return t;
 }
 private void tag(LinearLayout line,String text){
    if(text.isEmpty())return;
    boolean good=Arrays.asList("正常","运行正常","已连接","在线","已启用","同步中").contains(text);
    TextView badge=txt(line,text,12,good?GREEN:BLUE,true);badge.setBackground(bg(good?(dark?0xff123832:0xffe7f6ef):SOFT,16));
    badge.setMaxWidth(dp(145));badge.setPadding(dp(9),dp(5),dp(9),dp(5));
 }
 private void watcher(EditText input,Block item){
    input.addTextChangedListener(new TextWatcher(){
       public void beforeTextChanged(CharSequence v,int a,int b,int c){}
       public void onTextChanged(CharSequence v,int a,int b,int c){}
       public void afterTextChanged(Editable v){
           item.data.put(item.key,v.toString());
           if("search".equals(item.type))filterMenu(v.toString());
       }
    });
 }
 private final Map<View,String> links=new LinkedHashMap<>();
 private void filterMenu(String search){
    for(Map.Entry<View,String> e:links.entrySet())e.getKey().setVisibility(V.match(e.getValue(),search.trim())?View.VISIBLE:View.GONE);
    for(int i=0;i<content.getChildCount();i++){
       View pane=content.getChildAt(i);if(!(pane instanceof LinearLayout))continue;
       LinearLayout p=(LinearLayout)pane;int count=0,visibleCount=0;
       for(int j=0;j<p.getChildCount();j++)if(links.containsKey(p.getChildAt(j))){count++;if(p.getChildAt(j).getVisibility()==View.VISIBLE)visibleCount++;}
       if(count>0)p.setVisibility(visibleCount>0?View.VISIBLE:View.GONE);
    }
 }
 private boolean buttonKind(Block b){return "button".equals(b.type)||"danger".equals(b.type)||"primary".equals(b.type);}
 private Button renderButton(LinearLayout p,Block b,boolean tight){
    boolean primary=b.type.equals("primary");
    Button t=tight&&!primary?plain(p,b.title,()->go(b.action)):button(p,b.title,primary,()->go(b.action));
    if(b.type.equals("danger"))t.setTextColor(RED);
    if(tight){t.setTextSize(14);t.setPadding(dp(7),0,dp(7),0);t.setMinimumWidth(dp(44));t.setMinWidth(dp(44));}
    return t;
 }
 private void render(LinearLayout parent,Block b){
    if(b.type.equals("voice")){speech=new SpeechPanel(parent,b.data);return;}
    String kind=b.type;
    if(buttonKind(b)){renderButton(parent,b,false);return;}
    if(kind.equals("columns")){for(Block c:b.children)render(parent,c);return;}
    if(kind.equals("metrics")){
       LinearLayout area=b.action==null?parent:area(parent);
       LinearLayout line=add(area,box(true),b.action==null?14:1,false);
       for(Block item:b.children){
          if(line.getChildCount()>0){View v=new View(this);v.setBackgroundColor(LINE);line.addView(v,dp(1),dp(37));}
          LinearLayout cell=add(line,box(false),0,true);cell.setPadding(dp(9),0,dp(4),0);
          txt(cell,item.title,12,MUTED,false);TextView value=txt(cell,item.text,22,INK,true);
          value.setSingleLine();value.setAutoSizeTextTypeUniformWithConfiguration(11,22,1,android.util.TypedValue.COMPLEX_UNIT_SP);
       }
       if(b.action==null)rule(parent);else{LinearLayout bottom=add(area,box(true),2,false);bottom.setGravity(Gravity.END);plain(bottom,"节点详情 ↗",()->go(b.action));}return;
    }
    if(kind.equals("filter")&&(desk.page.equals("directory")||desk.page.equals("live"))){
       LinearLayout body=area(parent);
       LinearLayout search=add(body,box(true),6,false);
       for(Block c:b.children)if("q".equals(c.key)){
          EditText q=field(search,c.title,InputType.TYPE_CLASS_TEXT);q.setText(c.data.s(c.key));watcher(q,c);q.setBackground(outline(12,WHITE));
          q.setImeOptions(EditorInfo.IME_ACTION_SEARCH);q.setOnEditorActionListener((v,action,e)->{
             if(action!=EditorInfo.IME_ACTION_SEARCH)return false;
             go(()->{desk.f.put("offset",0);desk.refresh();});return true;
          });
       }
       for(Block c:b.children)if("primary".equals(c.type)){
          Button submit=renderButton(search,c,false);
          ((LinearLayout.LayoutParams)submit.getLayoutParams()).setMarginEnd(0);
       }
       LinearLayout line=null;int index=0;
       for(Block c:b.children)if("pick".equals(c.type)||"button".equals(c.type)){
          if(index++%2==0)line=add(body,box(true),6,false);
          LinearLayout cell=add(line,box(false),index%2==1?8:0,true);
          if(buttonKind(c))renderButton(cell,c,true);
          else{
             String[] keys=c.choices.keys(),names=new String[keys.length];
             for(int i=0;i<keys.length;i++)names[i]=c.choices.s(keys[i]);
             Spinner picker=choose(cell,names,Math.max(0,Arrays.asList(keys).indexOf(c.data.s(c.key))));
             picker.setContentDescription(c.title);
             onChoice(picker,i->{if(i>=0&&i<keys.length){c.data.put(c.key,keys[i]);desk.f.put("offset",0);go(desk::refresh);}});
          }
       }
       return;
    }
    if(kind.equals("group")||kind.equals("filter")||kind.equals("actions")){
       LinearLayout panel=area(parent);LinearLayout head=null;
       if(!b.title.isEmpty()){
          head=add(panel,box(true),0,false);grow(head,b.title,18,INK,true);tag(head,b.tag);
       }
       if(!b.text.isEmpty())txt(panel,b.text,14,MUTED,false);
       boolean rowSeen=false;int actions=0;
       for(Block c:b.children)if(buttonKind(c))actions++;
       for(Block c:b.children){
          if(head!=null&&actions==1&&buttonKind(c)&&c.title.length()<=5&&c.type.equals("button")){renderButton(head,c,true);continue;}
          if(c.type.equals("row")||c.type.equals("link")){
             if(rowSeen)rule(panel);rowSeen=true;
          }
          render(panel,c);
       }
       if(b.children.isEmpty()&&b.text.isEmpty()&&b.tag.isEmpty())txt(panel,"暂无记录",14,MUTED,false);
       return;
    }
    if(kind.equals("link")){
       LinearLayout line=add(parent,box(true),3,false);line.setMinimumHeight(dp(48));line.setBackground(ripple(WHITE,10));
       icon(line,b.icon,INK,21);LinearLayout names=add(line,box(false),0,true);names.setPadding(dp(10),dp(5),dp(5),dp(5));
       txt(names,b.title,15,INK,true);if(!b.text.isEmpty())txt(names,b.text,12,MUTED,false);
       txt(line,"›",20,MUTED,false);line.setOnClickListener(v->go(b.action));line.setFocusable(true);
       links.put(line,b.title+" "+b.text);return;
    }
    if(kind.equals("row")){
       if(!desk.editing&&b.data!=null&&(desk.page.equals("live")||desk.page.equals("directory"))){
          LinearLayout block=add(parent,box(false),7,false),top=add(block,box(true),1,false);
          String nick=b.data.s("nickname",b.data.s("uid","—"));
          TextView avatar=txt(top,nick.substring(0,nick.offsetByCodePoints(0,1)),15,BLUE,true);
          avatar.setBackground(bg(SOFT,22));avatar.setGravity(Gravity.CENTER);avatar.setLayoutParams(new LinearLayout.LayoutParams(dp(38),dp(38)));
          LinearLayout who=add(top,box(false),0,true);who.setPadding(dp(10),0,dp(4),0);
          txt(who,nick,16,BLUE,true);txt(who,"UID "+b.data.s("uid"),13,MUTED,false);
          tag(top,b.tag);LinearLayout info=add(block,box(true),9,false);
          boolean live=desk.page.equals("live");
          LinearLayout left=add(info,box(false),6,true),right=add(info,box(false),0,true);
          txt(left,live?"所在服":"最近所在服",13,MUTED,false);txt(left,live?b.key:b.data.s("server_name","—"),15,INK,false);
          txt(left,live?b.data.s("location","位置未上报"):V.time(b.data.s("last_seen")),13,MUTED,false);
          txt(right,live?"阵营 / 角色":"警告 / 封禁",13,MUTED,false);
          txt(right,live?b.data.s("team","—"):b.data.s("warnings","0")+" / "+b.data.s("bans","0"),15,INK,false);
          if(live)txt(right,b.data.s("role","—"),13,MUTED,false);
          rule(block);LinearLayout commands=add(block,box(true),2,false);commands.setGravity(Gravity.END);
          for(Block child:b.children)if(buttonKind(child)){
             if(child.title.equals("复制 UID")&&live){
                who.setOnLongClickListener(v->{child.action.run();return true;});who.setContentDescription(nick+"，长按复制 UID");continue;
             }
             Button command=renderButton(commands,child,true);
             if(live)command.setLayoutParams(new LinearLayout.LayoutParams(0,-2,1));
          }
          return;
       }
       LinearLayout panel=parent==content?area(parent):add(parent,box(false),7,false);
       LinearLayout line=add(panel,box(true),0,false);
       if(!b.icon.isEmpty())icon(line,b.icon,BLUE,21);
       LinearLayout desc=add(line,box(false),0,true);desc.setPadding(b.icon.isEmpty()?0:dp(9),0,dp(5),0);
       txt(desc,b.title,16,INK,true);if(!b.text.isEmpty())txt(desc,b.text,13,MUTED,false);
       int count=0,total=0;for(Block c:b.children)if(buttonKind(c)){count++;total+=c.title.length();}
       tag(line,b.tag);
       for(Block c:b.children)if(!buttonKind(c))render(panel,c);
       if(count>0){
          boolean side=count<=2&&total<=6&&b.tag.isEmpty()&&getResources().getConfiguration().screenWidthDp>=350;
          LinearLayout buttons=side?line:box(true);
          if(!side){
             HorizontalScrollView wrap=strip(panel,buttons);wrap.setFillViewport(true);
             buttons.setGravity(Gravity.END|Gravity.CENTER_VERTICAL);
          }
          for(Block child:b.children)if(buttonKind(child))renderButton(buttons,child,true);
       }
       return;
    }
    if(kind.equals("line")){
       LinearLayout p=add(parent,box(true),6,false);TextView label=txt(p,b.title,13,MUTED,false);label.setWidth(dp(92));
       TextView value=grow(p,b.text,14,INK,false);value.setTextIsSelectable(true);return;
    }
    if(kind.equals("title")){
       SpannableStringBuilder styled=new SpannableStringBuilder();
       for(V part:b.data.all()){
          int at=styled.length();styled.append(part.s("text"));
          try{styled.setSpan(new android.text.style.ForegroundColorSpan(Color.parseColor(part.s("color"))),at,styled.length(),Spanned.SPAN_EXCLUSIVE_EXCLUSIVE);}catch(Exception ignored){}
       }
       TextView t=txt(parent,"",15,INK,true);
       if(styled.length()==0)t.setText("未设称号");else{t.setText(styled);t.setBackground(bg(0xff202128,9));t.setPadding(dp(10),dp(8),dp(10),dp(8));}
       return;
    }
    if(kind.equals("images")){txt(parent,b.text,13,MUTED,false);editor=new Evidence(parent);return;}
    if(kind.equals("check")){
       CheckBox t=add(parent,new CheckBox(this),4,false);t.setText(b.title);t.setTextColor(INK);t.setMinimumHeight(dp(44));t.setChecked(b.data.b(b.key));
       t.setOnCheckedChangeListener((v,c)->{b.data.put(b.key,c);if(b.action!=null)go(b.action);});return;
    }
    if(!kind.equals("search"))txt(parent,b.title,13,MUTED,false).setPadding(0,dp(12),0,0);
    String value=b.data.s(b.key);
    if(kind.equals("pick")){
       String[] keys=b.choices.keys(),names=new String[keys.length];
       for(int i=0;i<keys.length;i++)names[i]=b.choices.s(keys[i]);
       Spinner spinner=choose(parent,names,Math.max(0,Arrays.asList(keys).indexOf(value)));
       spinner.setContentDescription(b.title);
       onChoice(spinner,i->{if(i>=0&&i<keys.length){b.data.put(b.key,keys[i]);if(b.action!=null)go(b.action);}});return;
    }
    boolean multi=kind.equals("memo");
    EditText input=field(parent,b.title,kind.equals("secret")?129:kind.equals("number")?InputType.TYPE_CLASS_NUMBER:multi?InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_FLAG_MULTI_LINE:InputType.TYPE_CLASS_TEXT);
    if(multi){input.setSingleLine(false);input.setHorizontallyScrolling(false);input.setMinLines(3);input.setGravity(Gravity.TOP);}
    input.setBackground(outline(12,WHITE));input.setText(value);watcher(input,b);
 }
 public void draw(Block view,boolean reset){releaseVoice();
    int y=scroll!=null&&!reset?scroll.getScrollY():0;editor=null;links.clear();hideKeyboard();layout();
    LinearLayout head=add(root,box(true),0,false);head.setBackgroundColor(WHITE);head.setPadding(dp(14),dp(7),dp(11),dp(7));
    if(desk.editing)plain(head,"‹ 返回",()->go(desk::back));else txt(head,"1147",20,INK,true);
    TextView brand=grow(head,"  │  站点 1147",16,INK,true);brand.setSingleLine();brand.setEllipsize(TextUtils.TruncateAt.END);
    Button all=plain(head,"全部功能",()->go(()->desk.open("menu")));all.setTextColor(INK);all.setBackground(outline(15,WHITE));
    View sep=add(root,new View(this),0,false);sep.setBackgroundColor(LINE);sep.getLayoutParams().height=dp(1);
    status=txt(root,"",14,MUTED,false);status.setPadding(dp(15),dp(7),dp(15),dp(7));status.setVisibility(View.GONE);
    scroll=add(root,new ScrollView(this),0,true);scroll.setFillViewport(true);
    content=box(false);content.setPadding(dp(14),dp(15),dp(14),dp(20));scroll.addView(content);content.setFocusableInTouchMode(true);content.requestFocus();
    LinearLayout title=add(content,box(true),0,false);grow(title,view.title,24,INK,true);
    if(!desk.editing&&!"loading".equals(view.type)&&desk.page.equals("live")){
       CheckBox refresh=add(title,new CheckBox(this),5,false);refresh.setText("自动刷新");refresh.setTextSize(12);
       refresh.setButtonTintList(ColorStateList.valueOf(BLUE));refresh.setTextColor(MUTED);refresh.setChecked(desk.autoRefresh);refresh.setOnCheckedChangeListener((v,checked)->desk.autoRefresh=checked);
    }
    if(!desk.editing)plain(title,"刷新",()->go(desk::refresh)).setBackground(outline(12,WHITE));
    if(!desk.editing&&!"loading".equals(view.type)&&desk.page.equals("live"))txt(content,"名单更新于 "+android.text.format.DateFormat.format("HH:mm:ss",System.currentTimeMillis()),13,MUTED,false).setGravity(Gravity.END);
    if(!view.text.isEmpty())txt(content,view.text,14,MUTED,false);
    for(Block b:view.children)render(content,b);
    if(view.children.isEmpty()&&view.text.isEmpty())txt(content,"暂无记录",14,MUTED,false);
    if(!desk.editing){
       dock=box(true);dock.setBackground(outline(35,WHITE));dock.setPadding(dp(7),dp(6),dp(7),dp(6));
       LinearLayout.LayoutParams spec=new LinearLayout.LayoutParams(-1,-2);spec.setMargins(dp(16),dp(4),dp(16),dp(10));root.addView(dock,spec);
       for(String id:desk.dock()){
          boolean active=id.equals(desk.page);
          LinearLayout tab=add(dock,box(true),0,true);tab.setGravity(Gravity.CENTER);tab.setMinimumHeight(dp(46));
          ((LinearLayout.LayoutParams)tab.getLayoutParams()).weight=active?1.9f:1;
          tab.setContentDescription(desk.dockName(id));tab.setSelected(active);tab.setFocusable(true);tab.setBackground(ripple(active?SOFT:WHITE,26));
          icon(tab,id,active?BLUE:INK,21);
          if(active)txt(tab," "+desk.dockName(id),13,BLUE,true);
          tab.setOnClickListener(v->go(()->desk.open(id)));
       }
    }
    String search=desk.f.s("q");if(desk.page.equals("menu")||desk.page.equals("find"))filterMenu(search);
    ScrollView pane=scroll;pane.post(()->pane.scrollTo(0,y));
 }

 private SpeechPanel speech;
 private void releaseVoice(){if(speech!=null){speech.close();speech=null;}}
 private final class SpeechPanel{
   final V context,labels;
   final TextView hint,preview;
   volatile boolean recording,held,closed;
   boolean speaking;
   byte[] samples;
   String mode;
   android.media.AudioTrack player;
   SpeechPanel(LinearLayout p,V data){
      context=data;labels=data.sub("labels");
      hint=txt(p,"只向已安装接收插件的玩家发送，最长 60 秒。",14,MUTED,false);
      button(p,labels.s("status"),false,()->check(false));
      if(labels.has("pushToTalk")){
          Button hold=button(p,labels.s("pushToTalk"),true,()->message("请按住按钮说话，松开即结束"));
          hold.setOnTouchListener((v,event)->{
             int action=event.getActionMasked();
             if(action==MotionEvent.ACTION_DOWN){
                v.getParent().requestDisallowInterceptTouchEvent(true);
                v.setPressed(true);begin(true);
             }else if(action==MotionEvent.ACTION_UP||action==MotionEvent.ACTION_CANCEL){
                v.getParent().requestDisallowInterceptTouchEvent(false);
                v.setPressed(false);held=false;
             }
             return true;
          });
      }
      if(labels.has("recorder"))button(p,labels.s("recorder")+" / 结束",false,()->{if(recording&&!speaking)held=false;else begin(false);});
      if(labels.has("audioFile"))button(p,labels.s("audioFile"),false,()->{
          if(blocked())return;
          Intent pick=new Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE).setType("audio/*");
          try{startActivityForResult(pick,635);}catch(ActivityNotFoundException e){message("没有可用的音频选择器");}
      });
      if(labels.has("synthesizer")){
         EditText words=field(p,"播报内容，最多 180 字",InputType.TYPE_CLASS_TEXT);
         words.setFilters(new InputFilter[]{new InputFilter.LengthFilter(180)});
         button(p,labels.s("synthesizer"),false,()->{
             String text=words.getText().toString().trim();
             if(text.length()==0){message("请先输入内容");return;}
             prepare("speech",new V().put("text",text));
         });
      }
      preview=txt(p,"可选用录音、音频文件或文字生成语音，先试听再发送。",14,MUTED,false);
      if(labels.has("audioFile")||labels.has("synthesizer")||labels.has("recorder")){
         button(p,labels.s("preview"),false,this::play);
         button(p,labels.s("submit"),true,this::submit);
      }
      if(labels.has("stop"))button(p,labels.s("stop"),false,()->check(true));
   }
   boolean blocked(){
      if(closed)return true;
      if(recording||busy){message("请先结束当前操作");return true;}
      return false;
   }
   void stopPlayer(){if(player!=null){player.release();player=null;}}
   void close(){closed=true;held=false;stopPlayer();}
   void setClip(String source,byte[] value){
      if(closed)return;
      stopPlayer();samples=value;mode=source;
      preview.setText("待发送 · "+String.format(Locale.ROOT,"%.1f",samples.length/16000.0)+" 秒");
   }
   void play(){
      if(blocked())return;
      if(samples==null){message("请先准备语音");return;}
      stopPlayer();
      try{
          player=new android.media.AudioTrack(android.media.AudioManager.STREAM_MUSIC,8000,android.media.AudioFormat.CHANNEL_OUT_MONO,android.media.AudioFormat.ENCODING_PCM_16BIT,samples.length,android.media.AudioTrack.MODE_STATIC);
          player.write(samples,0,samples.length);player.play();
      }catch(RuntimeException ex){stopPlayer();message("设备无法播放语音");}
   }
   void file(Uri uri){
      if(blocked())return;
      clearClip();
      run(()->{
          try(InputStream input=getContentResolver().openInputStream(uri)){
              if(input==null)throw new IOException("无法读取音频");
              ByteArrayOutputStream out=new ByteArrayOutputStream();
              byte[] block=new byte[8192];int n;
              while((n=input.read(block))!=-1){if(out.size()+n>2097152)throw new IOException("音频须小于等于 2 MiB");out.write(block,0,n);}
              return ()->prepare("file",new V().put("data",Base64.getEncoder().encodeToString(out.toByteArray())));
          }
      });
   }
   void clearClip(){stopPlayer();samples=null;preview.setText("请准备语音后试听");}
   void prepare(String source,V body){
      if(blocked())return;
      clearClip();
      request("voice",body.put("server",context.sub("server").s("id")).put("mode",source).put("action","prepare"),false,r->setClip(source,Base64.getDecoder().decode(r.s("data"))));
   }
   String names(V target){
      StringBuilder names=new StringBuilder();
      for(V s:context.arr("servers"))if(target.sub("servers").contains(s.s("id"))){if(names.length()>0)names.append("、");names.append(s.s("name"));}
      return names.toString();
   }
   void submit(){
      if(blocked())return;
      if(samples==null){message("请先准备语音");return;}
      stopPlayer();V target=NativeDesk.voiceRecipients(context,mode);
      if(target==null){message("当前范围内没有可接收的授权服，请刷新");return;}
      confirm("确认广播",names(target)+"\n未安装接收插件的玩家听不到。",()->{
         if(blocked())return;
         request("voice",target.put("action","start").put("mode",mode).put("data",Base64.getEncoder().encodeToString(samples)),false,r->{
            if(!closed)hint.setText("已提交，点击玩家接收情况核对播放回执。");
         });
      });
   }
   void check(boolean stop){
      if(blocked())return;
      V target=NativeDesk.voiceTargets(context);
      request("voice",target.put("action","status"),false,r->{
         if(closed)return;
         hint.setText(NativeDesk.voiceStatus(context,r));
         if(!stop)return;
         ArrayList<String> names=new ArrayList<>();ArrayList<V> jobs=new ArrayList<>();
         for(V row:r.arr("rows"))if(row.b("active"))for(V s:context.arr("servers"))if(s.s("id").equals(row.s("id"))){names.add(s.s("name"));jobs.add(row);}
         if(jobs.isEmpty()){message("没有正在播放的广播");return;}
         new AlertDialog.Builder(PlayerActivity.this).setTitle("停止哪台服的广播？").setItems(names.toArray(new String[0]),(d,i)->{
            V row=jobs.get(i);
            request("voice",new V().put("server",row.s("id")).put("job",row.s("job")).put("action","stop"),false,x->hint.setText(names.get(i)+" · 已停止"));
         }).setNegativeButton("取消",null).show();
      });
   }
   V push(V data)throws Exception{
      if(closed)throw new InterruptedException();
      return new V(api.call("voice",(JSONObject)data.data));
   }
   void begin(boolean live){
      if(blocked())return;
      if(checkSelfPermission(android.Manifest.permission.RECORD_AUDIO)!=android.content.pm.PackageManager.PERMISSION_GRANTED){
          requestPermissions(new String[]{android.Manifest.permission.RECORD_AUDIO},636);
          hint.setText("允许麦克风后，请重新按下录音或喊话。");return;
      }
      stopPlayer();if(!live)clearClip();
      V target=live?NativeDesk.voiceRecipients(context,"live"):NativeDesk.voiceTargets(context);
      if(target==null){message("当前范围内没有可接收的授权服，请刷新");return;}
      held=true;recording=true;speaking=live;
      hint.setText(live?"正在连接 · "+names(target):"正在录音，再点一次结束");
      pool.execute(()->capture(target,live));
   }
   void capture(V target,boolean live){
      android.media.AudioRecord mic=null;
      String job="";
      try{
         final int config=android.media.AudioFormat.CHANNEL_IN_MONO,format=android.media.AudioFormat.ENCODING_PCM_16BIT;
         int size=android.media.AudioRecord.getMinBufferSize(8000,config,format);
         if(size<=0)throw new IOException("设备不支持 8 kHz 录音");
         mic=new android.media.AudioRecord(android.media.MediaRecorder.AudioSource.MIC,8000,config,format,Math.max(32000,size));
         if(mic.getState()!=android.media.AudioRecord.STATE_INITIALIZED)throw new IOException("麦克风不可用");
         if(live&&held)job=push(target.put("action","start").put("mode","live")).s("job");
         if(!held)return;
         mic.startRecording();
         if(live)ui.post(()->{if(!closed)hint.setText("正在喊话，松开即结束");});
         ByteArrayOutputStream audio=new ByteArrayOutputStream();
         int offset=0;byte[] buffer=new byte[4000];
         while(held&&offset<480000){
             int n=mic.read(buffer,0,Math.min(buffer.length,960000-2*offset));
             if(n<=0)throw new IOException("录音中断");
             if(live)push(target.put("job",job).put("action","chunk").put("offset",offset).put("data",Base64.getEncoder().encodeToString(Arrays.copyOf(buffer,n))));
             else audio.write(buffer,0,n);
             offset+=n/2;
         }
         mic.release();mic=null;
         if(!live&&audio.size()<800)throw new IOException("录音时间过短");
         ui.post(()->{if(!closed){if(!live)setClip("record",audio.toByteArray());hint.setText(live?"喊话结束，可查询播放回执":"录音完成，可先试听");}});
      }catch(Exception e){ui.post(()->{if(!closed)hint.setText(e.getMessage()==null?"语音操作未完成":e.getMessage());});}
      finally{
         if(mic!=null)mic.release();
         if(!job.isEmpty()&&!closed)try{push(target.put("action","finish").put("job",job).put("data",null));}catch(Exception e){ui.post(()->{if(!closed)hint.setText("结束回执未收到，请核对状态");});}
         recording=false;
      }
   }
 }
}
