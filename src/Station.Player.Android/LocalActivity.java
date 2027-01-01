// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: Apache-2.0
package com.station1147.player;

import android.app.*;
import android.content.*;
import android.content.pm.PackageInfo;
import android.content.pm.PackageManager;
import android.database.Cursor;
import android.database.MatrixCursor;
import android.net.Uri;
import android.os.*;
import android.provider.OpenableColumns;
import android.provider.Settings;
import android.view.*;
import android.webkit.*;
import android.widget.*;
import org.json.*;
import java.io.*;
import java.util.*;
import java.util.concurrent.*;

public final class LocalActivity extends Activity {
    private static final int CHOOSE = 31, SAVE = 32, INSTALL_SOURCE = 33;
    private static final String CAP_ORIGIN="https://cap.example.org";
    private static final String APK_TYPE="application/vnd.android.package-archive";
    private static final String UPDATE_AUTHORITY="com.station1147.player.updates";
    private String waitingForPermission;
    private WebView view;
    private String origin;
    private ValueCallback<Uri[]> selection;
    private final Set<String> assets = new HashSet<>();
    private final Set<String> pages = new HashSet<>();
    private final ExecutorService io = Executors.newSingleThreadExecutor();
    private final Files files = new Files();

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        if(state!=null)waitingForPermission=state.getString("pendingUpdate");
        if (Build.VERSION.SDK_INT >= 30) getWindow().setDecorFitsSystemWindows(false);
        try {
            JSONObject manifest = new JSONObject(read("client-manifest.json"));
            JSONArray list = manifest.getJSONArray("files");
            for(int i=0; i<list.length(); i++)assets.add("/"+list.getJSONObject(i).getString("path"));
            JSONArray routes = manifest.getJSONArray("routes");
            for(int i=0; i<routes.length(); i++)pages.add(routes.getString(i));
            origin = getSharedPreferences("LocalCenter",MODE_PRIVATE).getString("origin","https://station.example.org");
            view = new WebView(this);
            // WebView scrolls its own viewport. Reserve the system bars outside it.
            FrameLayout frame=new FrameLayout(this);
            frame.setBackgroundColor(android.graphics.Color.WHITE);
            frame.addView(view, ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT);
            if (Build.VERSION.SDK_INT >= 30) {
                frame.setOnApplyWindowInsetsListener((v,insets)->{
                    android.graphics.Insets edges=insets.getInsets(WindowInsets.Type.systemBars()|WindowInsets.Type.displayCutout()|WindowInsets.Type.ime());
                    v.setPadding(edges.left,edges.top,edges.right,edges.bottom);
                    return WindowInsets.CONSUMED;
                });
            }
            setContentView(frame);
            if (Build.VERSION.SDK_INT >= 30) {
                int lightBars=WindowInsetsController.APPEARANCE_LIGHT_STATUS_BARS|WindowInsetsController.APPEARANCE_LIGHT_NAVIGATION_BARS;
                getWindow().getInsetsController().setSystemBarsAppearance(lightBars,lightBars);
                frame.requestApplyInsets();
            }
            WebSettings s = view.getSettings();
            s.setJavaScriptEnabled(true);
            s.setDomStorageEnabled(true);
            s.setAllowFileAccess(false);
            s.setAllowContentAccess(false);
            s.setMixedContentMode(WebSettings.MIXED_CONTENT_NEVER_ALLOW);
            s.setCacheMode(WebSettings.LOAD_NO_CACHE);
            s.setUserAgentString(s.getUserAgentString()+" StationLocal/Android");
            CookieManager.getInstance().setAcceptThirdPartyCookies(view,false);
            view.addJavascriptInterface(files,"StationFiles");
            view.setWebViewClient(new LocalClient());
            view.setWebChromeClient(new WebChromeClient(){
                @Override public boolean onShowFileChooser(WebView w,ValueCallback<Uri[]> callback,FileChooserParams params){
                    if(selection!=null)selection.onReceiveValue(null);
                    selection=callback;
                    Intent pick=new Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE);
                    pick.setType("image/*").putExtra(Intent.EXTRA_ALLOW_MULTIPLE,params.getMode()==FileChooserParams.MODE_OPEN_MULTIPLE);
                    pick.putExtra(Intent.EXTRA_MIME_TYPES,new String[]{"image/png","image/jpeg"});
                    try{startActivityForResult(pick,CHOOSE);}catch(ActivityNotFoundException e){
                        selection.onReceiveValue(null);selection=null;notice("请安装系统文件选择器。");
                    }
                    return true;
                }
            });
            view.loadUrl(origin+manifest.getString("entry")+"?client=app");
        } catch(Exception e){
            TextView message=new TextView(this);
            message.setPadding(40,80,40,40);
            message.setText("无法载入本地界面。请检查 Android System WebView，或重新安装完整客户端。");
            setContentView(message);
        }
    }
    private String read(String file) throws IOException {
        try(InputStream in=getAssets().open(file);ByteArrayOutputStream out=new ByteArrayOutputStream()){
            byte[] block=new byte[8192]; int count;
            while((count=in.read(block))!=-1)out.write(block,0,count);
            return out.toString("UTF-8");
        }
    }
    private void notice(String message){runOnUiThread(()->Toast.makeText(this,message,Toast.LENGTH_LONG).show());}
    private boolean own(Uri uri){return origin.equals(uri.getScheme()+"://"+uri.getEncodedAuthority());}
    // Resolve old player links for both navigation and asset lookup, without rewriting the URL or its hash.
    private static String pagePath(String path){
        return "/v2".equals(path)||"/v2/".equals(path)?"/v2/index.html":path;
    }
    private static String mime(String path){
        if(path.endsWith(".html"))return "text/html";
        if(path.endsWith(".js"))return "text/javascript";
        if(path.endsWith(".css"))return "text/css";
        if(path.endsWith(".svg"))return "image/svg+xml";
        if(path.endsWith(".png"))return "image/png";
        if(path.endsWith(".wasm"))return "application/wasm";
        return "application/octet-stream";
    }
    private final class LocalClient extends WebViewClient {
        @Override public boolean shouldOverrideUrlLoading(WebView w, WebResourceRequest r){
            Uri uri=r.getUrl();
            if(!r.isForMainFrame())return true;
            if(own(uri)&&pages.contains(pagePath(uri.getEncodedPath())))return false;
            if(own(uri)&&"/".equals(uri.getEncodedPath())){w.loadUrl(origin+"/workspace.html?client=app");return true;}
            if(r.hasGesture()&&("https".equals(uri.getScheme())||"mailto".equals(uri.getScheme()))){
                try{startActivity(new Intent(Intent.ACTION_VIEW,uri));}catch(ActivityNotFoundException e){notice("未找到可打开链接的应用。");}
            }
            return true;
        }
        @Override public WebResourceResponse shouldInterceptRequest(WebView w, WebResourceRequest r){
            Uri uri=r.getUrl();
            String path=r.isForMainFrame()&&own(uri)?pagePath(uri.getEncodedPath()):uri.getEncodedPath();
            if(!r.isForMainFrame()&&CAP_ORIGIN.equals(uri.getScheme()+"://"+uri.getEncodedAuthority())
                &&("POST".equals(r.getMethod())||"OPTIONS".equals(r.getMethod()))
                &&path!=null&&path.matches("/[A-Za-z0-9_-]+/(challenge|redeem)"))return null;
            if(own(uri)&&path!=null){
                if(assets.contains(path)&&"GET".equals(r.getMethod())&&(!r.isForMainFrame()||pages.contains(path))){
                    try{
                        Map<String,String> headers=new HashMap<>();
                        headers.put("Cache-Control","no-store");
                        String policy="default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; img-src 'self' blob: data:; style-src 'self' 'unsafe-inline'; worker-src 'self' blob:; connect-src 'self' blob: "+CAP_ORIGIN+"; frame-src 'none'; object-src 'none'; base-uri 'none'";
                        InputStream body;
                        if(r.isForMainFrame()&&"/workspace.html".equals(path)){
                            // Cap's srcdoc inherits the document CSP. Authorize its script for this load only.
                            byte[] random=new byte[18];
                            new java.security.SecureRandom().nextBytes(random);
                            String nonce=android.util.Base64.encodeToString(random,android.util.Base64.NO_WRAP);
                            String tag="src=\"/cap-widget-config.js\"";
                            String html=read("workspace.html").replace(tag,"nonce=\""+nonce+"\" "+tag);
                            policy=policy.replace("'wasm-unsafe-eval'","'wasm-unsafe-eval' 'nonce-"+nonce+"'");
                            body=new ByteArrayInputStream(html.getBytes(java.nio.charset.StandardCharsets.UTF_8));
                        }else body=getAssets().open(path.substring(1));
                        headers.put("Content-Security-Policy",policy);
                        return new WebResourceResponse(mime(path),"UTF-8",200,"OK",headers,body);
                    }catch(IOException ignored){}
                }
                if(!r.isForMainFrame()&&(path.startsWith("/workspace/")||path.startsWith("/api/")||path.startsWith("/cap/")||path.startsWith("/downloads/Station-1147-D.")||path.equals("/downloads/client-update/android")))return null;
            }
            return new WebResourceResponse("text/plain","UTF-8",404,"Unavailable",null,new ByteArrayInputStream(new byte[0]));
        }
        @Override public void onPageFinished(WebView w,String url){CookieManager.getInstance().flush();}
    }
    private static boolean isUpdateName(String name){
        return name!=null&&name.matches("Station-1147-D\\.[0-9]+\\.[0-9]+(?:\\.[0-9]+)?-Android\\.apk");
    }
    private static File updateFile(Context context,String name){
        if(!isUpdateName(name))throw new IllegalArgumentException("Invalid update name");
        return new File(new File(context.getCacheDir(),"updates"),name);
    }
    // Only a specific, verified update is shared with Android's package installer.
    public static final class UpdateProvider extends ContentProvider {
        @Override public boolean onCreate(){return true;}
        private File resolve(Uri uri){
            if(!UPDATE_AUTHORITY.equals(uri.getAuthority())||uri.getPathSegments().size()!=1)
                throw new IllegalArgumentException("Invalid update URI");
            return updateFile(getContext(),uri.getLastPathSegment());
        }
        @Override public String getType(Uri uri){resolve(uri);return APK_TYPE;}
        @Override public ParcelFileDescriptor openFile(Uri uri,String mode)throws FileNotFoundException{
            if(!"r".equals(mode))throw new FileNotFoundException();
            return ParcelFileDescriptor.open(resolve(uri),ParcelFileDescriptor.MODE_READ_ONLY);
        }
        @Override public Cursor query(Uri uri,String[] projection,String selection,String[] args,String sort){
            File file=resolve(uri);
            String[] columns=projection==null?new String[]{OpenableColumns.DISPLAY_NAME,OpenableColumns.SIZE}:projection;
            MatrixCursor cursor=new MatrixCursor(columns,1);
            MatrixCursor.RowBuilder row=cursor.newRow();
            for(String column:columns){
                if(OpenableColumns.DISPLAY_NAME.equals(column))row.add(file.getName());
                else if(OpenableColumns.SIZE.equals(column))row.add(file.length());
                else row.add(null);
            }
            return cursor;
        }
        @Override public Uri insert(Uri uri,ContentValues values){throw new UnsupportedOperationException();}
        @Override public int delete(Uri uri,String s,String[] args){throw new UnsupportedOperationException();}
        @Override public int update(Uri uri,ContentValues v,String s,String[] args){throw new UnsupportedOperationException();}
    }
    private void showInstaller(String name,boolean requestPermission){
        if(!updateFile(this,name).isFile()){notice("更新包已清理，请重新下载。");return;}
        try{
            if(!getPackageManager().canRequestPackageInstalls()){
                if(!requestPermission){notice("未授权安装。可以重试，或选择仅保存安装包。");return;}
                waitingForPermission=name;
                startActivityForResult(new Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES,
                    Uri.parse("package:"+getPackageName())),INSTALL_SOURCE);
                return;
            }
            Uri apk=new Uri.Builder().scheme("content").authority(UPDATE_AUTHORITY).appendPath(name).build();
            startActivity(new Intent(Intent.ACTION_VIEW).setDataAndType(apk,APK_TYPE)
                .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION));
        }catch(ActivityNotFoundException|SecurityException e){
            waitingForPermission=null;
            notice("无法打开系统安装页，请选择仅保存安装包。");
        }
    }
    @Override protected void onSaveInstanceState(Bundle state){
        super.onSaveInstanceState(state);
        if(waitingForPermission!=null)state.putString("pendingUpdate",waitingForPermission);
    }
    private final class Files {
        private File file;
        private String name;
        private long left;
        private boolean pending;
        @JavascriptInterface public synchronized boolean begin(String suggested,long bytes){
            if(file!=null||bytes<1||bytes>96L*1024*1024)return false;
            try{
                name=new File(suggested).getName().replaceAll("[\\p{Cntrl}\\\\/:*?\"<>|]","_");
                if(name.isEmpty()||name.length()>150)name="station-download.bin";
                file=File.createTempFile("station-export-",isUpdateName(name)?".apk":".tmp",getCacheDir());
                left=bytes;return true;
            }catch(IOException e){return false;}
        }
        @JavascriptInterface public synchronized boolean append(String encoded){
            if(file==null||pending||encoded==null||encoded.length()>262144)return false;
            try(FileOutputStream out=new FileOutputStream(file,true)){
                byte[] bytes=android.util.Base64.decode(encoded,android.util.Base64.NO_WRAP);
                if(bytes.length>left)throw new IOException();
                out.write(bytes);left-=bytes.length;return true;
            }catch(Exception e){clear();return false;}
        }
        @JavascriptInterface public synchronized boolean installUpdate(String expectedHash){
            if(file==null||pending||left!=0||!isUpdateName(name))return false;
            try{
                java.security.MessageDigest digest=java.security.MessageDigest.getInstance("SHA-256");
                byte[] block=new byte[65536];
                try(InputStream in=new FileInputStream(file)){
                    int n;
                    while((n=in.read(block))!=-1)digest.update(block,0,n);
                }
                StringBuilder hex=new StringBuilder();
                for(byte b:digest.digest())hex.append(String.format(Locale.ROOT,"%02x",b&255));
                if(!hex.toString().equals(expectedHash))return false;
                PackageManager pm=getPackageManager();
                PackageInfo current=pm.getPackageInfo(getPackageName(),PackageManager.GET_SIGNATURES);
                PackageInfo next=pm.getPackageArchiveInfo(file.getAbsolutePath(),PackageManager.GET_SIGNATURES);
                if(next==null||!current.packageName.equals(next.packageName)||next.versionCode<=current.versionCode||
                    !name.equals("Station-1147-"+next.versionName+"-Android.apk")||
                    current.signatures==null||current.signatures.length==0||
                    !Arrays.equals(current.signatures,next.signatures))return false;
                final String verified=name;
                File target=updateFile(LocalActivity.this,verified);
                File dir=target.getParentFile();
                if(!dir.isDirectory()&&!dir.mkdirs())return false;
                if(!file.renameTo(target))return false;
                file=null;
                File[] previous=dir.listFiles();
                if(previous!=null)for(File old:previous)
                    if(!old.equals(target)&&isUpdateName(old.getName()))old.delete();
                runOnUiThread(()->showInstaller(verified,true));
                return true;
            }catch(Exception e){return false;}
            finally{clear();}
        }
        @JavascriptInterface public synchronized void finish(){
            if(file==null||left!=0||pending)return;
            pending=true;
            runOnUiThread(()->{
                try{startActivityForResult(new Intent(Intent.ACTION_CREATE_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE)
                    .setType("application/octet-stream").putExtra(Intent.EXTRA_TITLE,name),SAVE);}
                catch(ActivityNotFoundException e){clear();notice("无法打开文件保存窗口。");}
            });
        }
        @JavascriptInterface public synchronized void cancel(){if(!pending)clear();}
        synchronized void clear(){if(file!=null)file.delete();file=null;pending=false;}
        synchronized void save(Uri uri){
            if(!pending||file==null)return;
            try(InputStream input=new FileInputStream(file);OutputStream output=getContentResolver().openOutputStream(uri,"wt")){
                byte[] buf=new byte[65536];int n;
                while((n=input.read(buf))!=-1)output.write(buf,0,n);
                notice("文件已保存");
            }catch(Exception e){notice("保存失败，请重试。");}
            finally{clear();}
        }
    }
    @Override protected void onActivityResult(int request,int result,Intent data){
        super.onActivityResult(request,result,data);
        if(request==INSTALL_SOURCE){
            String name=waitingForPermission;
            waitingForPermission=null;
            if(isUpdateName(name))showInstaller(name,false);
            return;
        }
        if(request==SAVE){
            Uri target=data==null?null:data.getData();
            if(result==RESULT_OK&&target!=null&&"content".equals(target.getScheme()))io.execute(()->files.save(target));else files.clear();
        }
        if(request!=CHOOSE||selection==null)return;
        Set<Uri> chosen=new LinkedHashSet<>();
        if(result==RESULT_OK&&data!=null){
            ClipData clip=data.getClipData();
            if(clip!=null)for(int i=0;i<clip.getItemCount()&&chosen.size()<11;i++)chosen.add(clip.getItemAt(i).getUri());
            else chosen.add(data.getData());
            chosen.removeIf(uri->uri==null||!"content".equals(uri.getScheme()));
        }
        selection.onReceiveValue(chosen.isEmpty()?null:chosen.toArray(new Uri[0]));
        selection=null;
    }
    @Override public void onBackPressed(){
        if(view==null){super.onBackPressed();return;}
        view.evaluateJavascript("(()=>{const d=document.querySelector('dialog[open]:not(#clientOffline)');if(d){d.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true}));if(d.open&&d.dispatchEvent(new Event('cancel',{cancelable:true})))d.close();return true}const a=document.querySelector('#publicAppeal[open] [data-appeal-close]');if(a){a.click();return true}return false})()",answer->{
            if("true".equals(answer)||view==null)return;
            if(view.canGoBack())view.goBack();else moveTaskToBack(true);
        });
    }
    @Override protected void onPause(){CookieManager.getInstance().flush();super.onPause();}
    @Override protected void onDestroy(){
        if(selection!=null)selection.onReceiveValue(null);
        if(view!=null){view.removeJavascriptInterface("StationFiles");view.destroy();view=null;}
        io.execute(files::clear);io.shutdown();
        super.onDestroy();
    }
}
