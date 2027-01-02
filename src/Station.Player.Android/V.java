// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: Apache-2.0
package com.station1147.player;

import java.util.*;
import org.json.*;
import android.net.Uri;
import java.time.OffsetDateTime;
import java.time.ZoneId;
import java.time.format.DateTimeFormatter;

// Typed JSON boundary. Screens use the same field names on both platforms.
final class V {
    final Object data;
    V(){data=new JSONObject();}
    V(Object raw){data=raw==JSONObject.NULL?null:raw;}
    static Object raw(Object value){return value instanceof V?((V)value).data:value;}
    Object at(String k){return data instanceof JSONObject?new V(((JSONObject)data).opt(k)).data:null;}
    V sub(String k){return new V(at(k));}
    String val(){return data==null?"":String.valueOf(data);}
    String s(String k){return sub(k).val();}
    String s(String k,String d){String t=s(k);return t.isEmpty()?d:t;}
    int n(String k){return data instanceof JSONObject?((JSONObject)data).optInt(k):0;}
    boolean b(String k){return data instanceof JSONObject&&((JSONObject)data).optBoolean(k);}
    boolean has(String k){return at(k)!=null;}
    V put(String k,Object v){
        try{Object x=raw(v);((JSONObject)data).put(k,x==null?JSONObject.NULL:x);}
        catch(JSONException e){throw new IllegalArgumentException(k,e);}
        return this;
    }
    V[] all(){
        if(!(data instanceof JSONArray))return new V[0];
        JSONArray a=(JSONArray)data;V[] out=new V[a.length()];
        for(int i=0;i<out.length;i++)out[i]=new V(a.opt(i));
        return out;
    }
    V[] arr(String k){return sub(k).all();}
    String[] keys(){
        ArrayList<String> keys=new ArrayList<>();
        if(data instanceof JSONObject)((JSONObject)data).keys().forEachRemaining(keys::add);
        return keys.toArray(new String[0]);
    }
    static String describe(Object value){return String.valueOf(value);}
    static String platform(){return "android";}
    static String hash(String raw){
        try {
            byte[] hash=java.security.MessageDigest.getInstance("SHA-256").digest(raw.getBytes(java.nio.charset.StandardCharsets.UTF_8));
            StringBuilder out=new StringBuilder();
            for(byte b:hash)out.append(String.format(Locale.ROOT,"%02X",b&255));
            return out.toString();
        }catch(java.security.NoSuchAlgorithmException ex){throw new IllegalStateException(ex);}
    }
    static V parse(String s){try{return new V(new JSONTokener(s).nextValue());}catch(Exception e){return new V();}}
    static V colors(V fields,V previous){
        String s=fields.s("label"),style=fields.s("style"),a=fields.s("first"),b=fields.s("last");
        V[] old=previous.all();StringBuilder orig=new StringBuilder();
        for(V t:old)orig.append(t.s("text"));
        if(style.equals("keep")&&orig.toString().equals(s))return old.length>0?previous:array();
        V result=array();int[] chars=s.codePoints().toArray();
        for(int i=0;i<chars.length;i++){
            String color=a;
            if(style.equals("keep")&&old.length>0)color=old[Math.min(i,old.length-1)].s("color",a);
            if(style.equals("mix")&&i%2!=0)color=b;
            if(style.equals("gradient")&&chars.length>1&&a.matches("#[0-9a-fA-F]{6}")&&b.matches("#[0-9a-fA-F]{6}")){
                color="#";for(int j=1;j<7;j+=2){
                    int x=Integer.parseInt(a.substring(j,j+2),16),y=Integer.parseInt(b.substring(j,j+2),16);
                    color+=String.format(Locale.ROOT,"%02x",Math.round(x+(y-x)*(double)i/(chars.length-1)));
                }
            }
            result.add(new V().put("text",new String(Character.toChars(chars[i]))).put("color",color));
        }return result;
    }
    static boolean older(String a,String b){
        if(!a.matches("[0-9]+(\\.[0-9]+){1,3}")||!b.matches("[0-9]+(\\.[0-9]+){1,3}"))return false;
        String[] x=split(a,"."),y=split(b,".");
        for(int i=0;i<4;i++){int n=i<x.length?number(x[i]):0,m=i<y.length?number(y[i]):0;if(n!=m)return n<m;}return false;
    }
    static V array(){return new V(new JSONArray());}
    V add(Object x){((JSONArray)data).put(raw(x));return this;}
    boolean contains(String key){for(V v:all())if(key.equals(v.val()))return true;return false;}
    static String url(String s){return Uri.encode(s);}
    static String id(){return UUID.randomUUID().toString();}
    static String[] split(String s,String sep){return s.split(java.util.regex.Pattern.quote(sep),-1);}
    static int number(String s){try{return Integer.parseInt(s.trim());}catch(Exception ex){return 0;}}
    static boolean match(String a,String q){return a.toLowerCase(Locale.ROOT).contains(q.toLowerCase(Locale.ROOT));}
    static String time(String s){
        if(s.isEmpty())return "—";
        try{return OffsetDateTime.parse(s).atZoneSameInstant(ZoneId.systemDefault()).format(DateTimeFormatter.ofPattern("yyyy/MM/dd HH:mm:ss"));}
        catch(Exception ex){return s;}
    }
    static boolean past(String s){
        try{return OffsetDateTime.parse(s).isBefore(OffsetDateTime.now());}catch(Exception ex){return false;}
    }
    static long clock(){return android.os.SystemClock.elapsedRealtime();}
}
