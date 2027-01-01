// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: Apache-2.0
package com.station1147.player;

import android.app.*;
import android.content.*;
import android.net.Uri;
import android.os.*;
import android.view.*;
import android.webkit.*;
import android.widget.*;
import org.json.*;
import java.io.*;
import java.util.*;
import java.util.concurrent.*;

public final class LocalActivity extends Activity {
    private static final int CHOOSE = 31, SAVE = 32;
    private WebView view;
    private String origin;
    private ValueCallback<Uri[]> selection;
    private final Set<String> assets = new HashSet<>();
    private final Set<String> pages = new HashSet<>();
    private final ExecutorService io = Executors.newSingleThreadExecutor();
    private final Files files = new Files();

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        if (Build.VERSION.SDK_INT >= 35) getWindow().setDecorFitsSystemWindows(false);
        try {
            JSONObject manifest = new JSONObject(read("client-manifest.json"));
            JSONArray list = manifest.getJSONArray("files");
            for(int i=0; i<list.length(); i++)assets.add("/"+list.getJSONObject(i).getString("path"));
            JSONArray routes = manifest.getJSONArray("routes");
            for(int i=0; i<routes.length(); i++)pages.add(routes.getString(i));
            origin = getSharedPreferences("LocalCenter",MODE_PRIVATE).getString("origin","https://station.example.org");
            view = new WebView(this);
            setContentView(view);
            if (Build.VERSION.SDK_INT >= 35) view.setOnApplyWindowInsetsListener((v,insets)->{
                android.graphics.Insets edges=insets.getInsets(WindowInsets.Type.systemBars()|WindowInsets.Type.displayCutout()|WindowInsets.Type.ime());
                v.setPadding(edges.left,edges.top,edges.right,edges.bottom);
                return WindowInsets.CONSUMED;
            });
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
            if(own(uri)&&pages.contains(uri.getEncodedPath()))return false;
            if(own(uri)&&"/".equals(uri.getEncodedPath())){w.loadUrl(origin+"/workspace.html?client=app");return true;}
            if(r.hasGesture()&&("https".equals(uri.getScheme())||"mailto".equals(uri.getScheme()))){
                try{startActivity(new Intent(Intent.ACTION_VIEW,uri));}catch(ActivityNotFoundException e){notice("未找到可打开链接的应用。");}
            }
            return true;
        }
        @Override public WebResourceResponse shouldInterceptRequest(WebView w, WebResourceRequest r){
            Uri uri=r.getUrl();
            String path=uri.getEncodedPath();
            if(own(uri)&&path!=null){
                if(assets.contains(path)&&"GET".equals(r.getMethod())&&(!r.isForMainFrame()||pages.contains(path))){
                    try{
                        Map<String,String> headers=new HashMap<>();
                        headers.put("Cache-Control","no-store");
                        headers.put("Content-Security-Policy","default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; img-src 'self' blob: data:; style-src 'self' 'unsafe-inline'; worker-src 'self' blob:; connect-src 'self' blob:; frame-src 'none'; object-src 'none'; base-uri 'none'");
                        return new WebResourceResponse(mime(path),"UTF-8",200,"OK",headers,getAssets().open(path.substring(1)));
                    }catch(IOException ignored){}
                }
                if(!r.isForMainFrame()&&(path.startsWith("/workspace/")||path.startsWith("/api/")||path.startsWith("/cap/")||path.startsWith("/downloads/Station-1147-D.")||path.equals("/downloads/client-update/android")))return null;
            }
            return new WebResourceResponse("text/plain","UTF-8",404,"Unavailable",null,new ByteArrayInputStream(new byte[0]));
        }
        @Override public void onPageFinished(WebView w,String url){CookieManager.getInstance().flush();}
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
                file=File.createTempFile("station-export-",".tmp",getCacheDir());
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
