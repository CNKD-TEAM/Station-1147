// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: Apache-2.0
package com.station1147.player;

import android.app.*;
import android.content.*;
import android.content.pm.*;
import android.database.*;
import android.net.Uri;
import android.os.*;
import android.provider.*;
import android.widget.*;
import java.io.*;
import java.net.*;
import java.security.MessageDigest;
import java.util.*;
import java.util.concurrent.*;
import org.json.JSONObject;

// Preserve the Android launcher component and installer URI used by previous versions.
public final class LocalActivity extends PlayerActivity {
    private static final int INSTALL_SOURCE=33, SAVE_PACKAGE=34;
    private static final String APK_TYPE="application/vnd.android.package-archive";
    private static final String UPDATE_AUTHORITY="com.station1147.player.updates";
    private String waitingForPermission, saveName;
    private final ExecutorService downloads=Executors.newSingleThreadExecutor();
    private boolean checking;
    private volatile boolean cancelled;
    private AlertDialog progress;

    @Override public void onCreate(Bundle state){
        if(state!=null){
            waitingForPermission=state.getString("pendingUpdate");
            saveName=state.getString("savePackage");
        }
        super.onCreate(state);
        if(state==null)checkUpdates(false);
    }
    @Override protected void onDestroy(){
        cancelled=true;
        downloads.shutdownNow();
        if(progress!=null)progress.dismiss();
        super.onDestroy();
    }
    private void notice(String message){
        runOnUiThread(()->{if(!isDestroyed())Toast.makeText(this,message,Toast.LENGTH_LONG).show();});
    }
    private boolean newer(String version,String current){
        String[] a=version.split("\\."), b=current.replaceFirst("^D\\.","").split("\\.");
        for(int i=0;i<3;i++){
            int x=Integer.parseInt(a[i]),y=b.length>i?Integer.parseInt(b[i]):0;
            if(x!=y)return x>y;
        }
        return false;
    }
    @Override protected void checkUpdates(boolean manual){
        if(checking){if(manual)notice("正在检查或下载更新");return;}
        checking=true;
        if(manual)notice("正在检查更新…");
        downloads.execute(()->{
            try{
                JSONObject info=new StationApi().get("/downloads/client-update/android");
                String version=info.getString("version"),tag=info.getString("tag");
                String name="Station-1147-"+tag+"-Android.apk";
                if(!isUpdateName(name)||!version.matches("[0-9]{1,5}(\\.[0-9]{1,5}){2}")||
                    !(tag.equals("D."+version)||("D."+version).equals(tag+".0"))||
                    !"android".equals(info.getString("platform"))||!("/downloads/"+name).equals(info.getString("url"))||
                    !info.getString("sha256").matches("[a-f0-9]{64}")||info.getLong("size")<1||info.getLong("size")>100663296)
                    throw new IOException();
                String current=getPackageManager().getPackageInfo(getPackageName(),0).versionName;
                boolean available=newer(version,current);
                runOnUiThread(()->{
                    checking=false;
                    if(isDestroyed()||isFinishing()||(!manual&&(!available||!hasWindowFocus()||
                       getPreferences(0).getLong("defer."+tag,0)>System.currentTimeMillis())))return;
                    AlertDialog.Builder update=new AlertDialog.Builder(this)
                        .setTitle(available?"发现新版本 "+tag:"已是最新版本")
                        .setMessage("Android  ·  当前版本 "+current+(available?
                            String.format(Locale.CHINA,"\n下载大小  %.1f KiB\n\n",info.optLong("size")/1024.0)+info.optString("notes"):""))
                        .setNegativeButton(available?"稍后提醒":"关闭",(d,w)->{
                            if(available)getPreferences(0).edit().putLong("defer."+tag,System.currentTimeMillis()+86400000L).apply();
                        });
                    if(available)update.setPositiveButton("下载并安装",(d,w)->download(info,name,true))
                        .setNeutralButton("仅保存",(d,w)->download(info,name,false));
                    update.show();
                });
            }catch(Exception ex){runOnUiThread(()->{checking=false;if(manual)notice("检查失败，请稍后重试");});}
        });
    }
    private void download(JSONObject info,String name,boolean install){
        if(checking)return;
        checking=true;cancelled=false;
        ProgressBar bar=new ProgressBar(this,null,android.R.attr.progressBarStyleHorizontal);
        bar.setMax(100);
        progress=new AlertDialog.Builder(this).setTitle("正在下载 "+info.optString("tag")).setView(bar)
            .setNegativeButton("取消",(d,w)->cancelled=true).setCancelable(false).show();
        downloads.execute(()->{
            File tmp=null;HttpURLConnection h=null;
            try{
                File target=updateFile(this,name),dir=target.getParentFile();
                if(!dir.isDirectory()&&!dir.mkdirs())throw new IOException();
                tmp=File.createTempFile("station-",".apk",dir);
                h=(HttpURLConnection)new URL(StationApi.SITE+"/downloads/"+name).openConnection();
                h.setConnectTimeout(12000);h.setReadTimeout(30000);h.setInstanceFollowRedirects(false);h.setUseCaches(false);
                if(h.getResponseCode()!=200)throw new IOException();
                MessageDigest digest=MessageDigest.getInstance("SHA-256");
                int total=info.getInt("size"),read=0,last=-1;
                try(InputStream in=h.getInputStream();OutputStream out=new FileOutputStream(tmp)){
                    byte[] buf=new byte[32768];int n;
                    while((n=in.read(buf))!=-1){
                        read+=n;
                        if(cancelled||read>total)throw new IOException();
                        digest.update(buf,0,n);out.write(buf,0,n);
                        final int percent=(int)(100L*read/total);
                        if(percent!=last){last=percent;bar.post(()->bar.setProgress(percent));}
                    }
                }
                StringBuilder hex=new StringBuilder();
                for(byte b:digest.digest())hex.append(String.format(Locale.ROOT,"%02x",b&255));
                if(read!=total||!hex.toString().equals(info.getString("sha256")))throw new IOException();
                PackageManager pm=getPackageManager();
                PackageInfo current=pm.getPackageInfo(getPackageName(),PackageManager.GET_SIGNATURES);
                PackageInfo next=pm.getPackageArchiveInfo(tmp.getAbsolutePath(),PackageManager.GET_SIGNATURES);
                if(next==null||!current.packageName.equals(next.packageName)||next.versionCode<=current.versionCode||
                    !name.equals("Station-1147-"+next.versionName+"-Android.apk")||
                    current.signatures==null||current.signatures.length==0||!Arrays.equals(current.signatures,next.signatures))
                    throw new IOException();
                if(cancelled||!tmp.renameTo(target))throw new IOException();
                runOnUiThread(()->{
                    if(cancelled||isFinishing()||isDestroyed())return;
                    if(install)showInstaller(name,true);
                    else{
                        saveName=name;
                        try{startActivityForResult(new Intent(Intent.ACTION_CREATE_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE)
                            .setType(APK_TYPE).putExtra(Intent.EXTRA_TITLE,name),SAVE_PACKAGE);}
                        catch(ActivityNotFoundException e){notice("无法打开文件选择器");}
                    }
                });
            }catch(Exception ex){if(!cancelled)notice("下载或安装包校验失败，已停止更新");}
            finally{
                if(h!=null)h.disconnect();
                if(tmp!=null)tmp.delete();
                runOnUiThread(()->{checking=false;if(progress!=null)progress.dismiss();});
            }
        });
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
        state.putString("savePackage",saveName);
        if(waitingForPermission!=null)state.putString("pendingUpdate",waitingForPermission);
    }

    @Override protected void onActivityResult(int code,int result,Intent data){
        super.onActivityResult(code,result,data);
        if(code==INSTALL_SOURCE){
            String name=waitingForPermission;waitingForPermission=null;
            if(isUpdateName(name))showInstaller(name,false);
        }
        if(code==SAVE_PACKAGE&&result==RESULT_OK&&data!=null&&data.getData()!=null&&isUpdateName(saveName)){
            File source=updateFile(this,saveName);saveName=null;
            downloads.execute(()->{
                try(InputStream in=new FileInputStream(source);OutputStream out=getContentResolver().openOutputStream(data.getData())){
                    byte[] buf=new byte[32768];int n;while((n=in.read(buf))!=-1)out.write(buf,0,n);
                    notice("安装包已保存");
                }catch(Exception e){notice("无法保存安装包");}
            });
        }
    }
}
