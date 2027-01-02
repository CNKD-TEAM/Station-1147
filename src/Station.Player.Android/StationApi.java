// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: Apache-2.0
package com.station1147.player;

import android.webkit.CookieManager;
import java.net.*;
import java.io.*;
import java.util.*;
import java.nio.charset.StandardCharsets;
import org.json.*;

// Only talk to the configured center. Keep the existing app's cookie jar across upgrades.
class StationApi {
 static final String SITE="https://station.example.org";
 private static final String COOKIE="__Host-station1147=";
 private final CookieManager jar=CookieManager.getInstance();
 static final class Expired extends IOException {}
 private static byte[] bytes(String s){return s.getBytes(StandardCharsets.UTF_8);}
 static String val(JSONObject r,String k,String fallback){return r==null||r.isNull(k)||r.optString(k).isEmpty()?fallback:r.optString(k);}
 private String session(){
   String list=jar.getCookie(SITE+"/");
   if(list!=null)for(String part:list.split(";"))if(part.trim().startsWith(COOKIE))return part.trim();
   return "";
 }
 boolean hasLogin(){return !session().isEmpty();}
 void clear(){
   jar.setCookie(SITE+"/",COOKIE+"; Secure; HttpOnly; SameSite=Strict; Path=/; Max-Age=0");
   jar.flush();
 }
 private void accept(HttpURLConnection h){
   for(Map.Entry<String,List<String>> e:h.getHeaderFields().entrySet()){
     if(!"Set-Cookie".equalsIgnoreCase(e.getKey()))continue;
     for(String cookie:e.getValue())if(cookie.startsWith(COOKIE)){
       jar.setCookie(SITE+"/",cookie);
       jar.flush();
     }
   }
 }
 byte[] evidence(String path)throws Exception{
   if(!path.matches("/api/reviews/[0-9a-fA-F-]{36}/evidence[?]index=[0-9]"))throw new IOException();
   HttpURLConnection h=(HttpURLConnection)new URL(SITE+path).openConnection();
   try{
     h.setInstanceFollowRedirects(false);h.setUseCaches(false);h.setConnectTimeout(12000);h.setReadTimeout(18000);
     h.setRequestProperty("X-Station-Workspace","1");h.setRequestProperty("Cookie",session());
     int code=h.getResponseCode();
     if(code==401)throw new Expired();
     if(code!=200||h.getContentType()==null||!h.getContentType().startsWith("image/"))throw new Exception("无法读取证据");
     try(InputStream in=h.getInputStream();ByteArrayOutputStream out=new ByteArrayOutputStream()){
        int n;byte[] buf=new byte[16384];
        while((n=in.read(buf))!=-1){if(out.size()+n>2097152)throw new IOException();out.write(buf,0,n);}
        return out.toByteArray();
     }
   }finally{h.disconnect();}
 }
 Object call(String path,JSONObject body)throws Exception{return send(path,body,null);}
 Object send(String path,JSONObject body,List<byte[]> files)throws Exception{
   HttpURLConnection h=(HttpURLConnection)new URL(SITE+(path.startsWith("/")?path:"/workspace/admin/"+path)).openConnection();
   try{
     h.setInstanceFollowRedirects(false);h.setUseCaches(false);h.setConnectTimeout(12000);h.setReadTimeout(18000);
     h.setRequestProperty("X-Station-Workspace","1");h.setRequestProperty("User-Agent","Station-Android/6.7");
     String cookie=session();
     if(!cookie.isEmpty()&&!path.startsWith("/downloads/"))h.setRequestProperty("Cookie",cookie);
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
     if(status==401&&!path.startsWith("/workspace/")&&!path.equals("native-renew"))throw new Expired();
     if(status>=200&&status<300)accept(h);
     if(status==401&&path.equals("native-renew"))return null;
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
 void download(String path,JSONObject body,File file)throws Exception{
   String url=path.startsWith("/")?path:"/workspace/admin/"+path;
   if(!url.startsWith("/workspace/admin/"))throw new IOException();
   HttpURLConnection h=(HttpURLConnection)new URL(SITE+url).openConnection();
   try{
     h.setInstanceFollowRedirects(false);h.setUseCaches(false);h.setConnectTimeout(12000);h.setReadTimeout(90000);
     h.setRequestProperty("X-Station-Workspace","1");h.setRequestProperty("Cookie",session());
     if(body!=null){
       h.setDoOutput(true);h.setRequestMethod("POST");h.setRequestProperty("Content-Type","application/json");
       try(OutputStream os=h.getOutputStream()){os.write(bytes(body.toString()));}
     }
     int code=h.getResponseCode();if(code==401)throw new Expired();
     String type=h.getContentType();
     if(code!=200||type==null||type.contains("html")||type.contains("json"))throw new Exception("中心未返回下载文件 ("+code+")，请刷新状态");
     try(InputStream in=h.getInputStream();OutputStream out=new FileOutputStream(file)){
        byte[] buf=new byte[65536];int n,total=0;
        while((n=in.read(buf))!=-1){total+=n;if(total>536870912)throw new IOException();out.write(buf,0,n);}
        if(total==0||h.getContentLengthLong()>0&&total!=h.getContentLengthLong())throw new IOException();
     }
   }finally{h.disconnect();}
 }
 JSONObject get(String p)throws Exception{return (JSONObject)call(p,null);}
}
