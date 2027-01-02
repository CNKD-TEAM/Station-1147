// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: Apache-2.0
package com.station1147.player;

import android.app.AlertDialog;
import android.content.Intent;
import android.net.Uri;
import android.os.Looper;
import android.view.View;
import android.view.ViewGroup;
import android.webkit.WebView;
import android.widget.*;
import java.util.*;
import org.json.*;
import org.junit.*;
import org.junit.runner.RunWith;
import org.robolectric.*;
import org.robolectric.android.controller.ActivityController;
import org.robolectric.annotation.Config;
import org.robolectric.shadows.ShadowAlertDialog;
import static org.junit.Assert.*;

@RunWith(RobolectricTestRunner.class)
@Config(sdk=34,manifest=Config.NONE,qualifiers="w360dp-h740dp")
public class NativeScreensTest {
    private ActivityController<Screen> controller;
    private Screen app;
    private static String role;
    private static boolean fresh,expired,delayed,offline;
    private static volatile boolean signedIn,approved;
    private static volatile int checks,submits;
    private static volatile String challenge;
    static final class Fixtures extends StationApi {
        public boolean hasLogin(){return signedIn;}
        public void clear(){}
        public Object send(String path,JSONObject body,List<byte[]> images)throws Exception{
            if(path.equals("market")||path.startsWith("market/voice/")){
                String view=new String(java.nio.file.Files.readAllBytes(java.nio.file.Paths.get("../../src/Station.Voice.Classified/market/android.json")),java.nio.charset.StandardCharsets.UTF_8);
                if(path.equals("market"))return new JSONObject("{plugins:[{name:'Voice',version:'1.0.0'}],servers:[{id:'s1',name:'Test Server',installed:true,connected:true}],hashes:{android:'"+V.hash(view)+"'}}");
                assertEquals("market/voice/s1/android",path);
                return new JSONObject().put("raw",view).put("grants",new JSONArray("[\"view\",\"file\",\"record\"]"));
            }
            if(path.equals("/workspace/site-profile"))return new JSONObject("{captcha:{ready:true,login:true}}");
            if(path.equals("/workspace/native/status")){
                assertEquals(1,body.length());
                assertEquals(challenge,digest(body.getString("verifier")));
                checks++;
                return new JSONObject().put("ready",approved);
            }
            if(path.equals("/workspace/native/login")){
                assertTrue(approved);
                assertEquals(challenge,digest(body.getString("verifier")));
                submits++;signedIn=true;
                return new JSONObject();
            }
            if(path.equals("native-renew"))return new JSONObject();
            if(body!=null&&path.equals("/api/servers/s1/identity")&&body.optString("action").equals("member.save")){
                assertEquals("a1",body.getString("accountId"));assertEquals("g1",body.getString("groupId"));
                assertEquals("team-a",body.getString("teamId"));assertEquals("Senior",body.getJSONArray("title").getJSONObject(0).getString("text"));
                submits++;return new JSONObject();
            }
            if(body!=null)throw new AssertionError("Unexpected write: "+path);
            if(path.equals("overview"))return new JSONObject("{role:'"+role+"',platform:"+"platform".equals(role)+",reviewer:"+"platform".equals(role)+",name:'TEST',workspace:{name:'Demo',owns:"+"owner".equals(role)+"},servers:[{id:'s1',name:'Test Server',game_kind:'classified'}],granted:['live.read','penalty.read','live.kick','appeal.submit','warning.issue','ban.issue','audit.read','proposal.submit','rule.read']}");
            if(path.equals("/api/platform/overview"))return new JSONObject("{servers:[],totals:{proposals:2,appeals:1}}");
            if(path.equals("audit"))return new JSONObject("{rows:[]}");
            if(path.equals("v2/live")){
                if(delayed)Thread.sleep(180);
                if(offline)throw new java.io.IOException("offline");
                if(expired)throw new Expired();
                return new JSONObject("{permissions:['live.kick','ban.issue'],servers:[{id:'s1',seen:'2026-01-01',ttl:"+(fresh?20000:0)+",name:'Test Server',players:[{uid:'12345',nickname:'Nova',session:'s',team:'red',location:'LC',role:'Guard'},{uid:'12346',nickname:'Orion',session:'o',isProtected:true}]}]}");
            }
            if(path.startsWith("v2/players?")&&path.contains("q=missing"))return new JSONObject("{rows:[],more:false}");
            if(path.startsWith("v2/players?")&&path.contains("q=group")){
                if(path.contains("offset=25"))return new JSONObject("{rows:[{uid:'12346',nickname:'Vega'}],more:false}");
                return new JSONObject("{rows:[{uid:'12347',nickname:'Luna'}],more:true}");
            }
            if(path.startsWith("v2/players?"))return new JSONObject("{rows:[{uid:'12345',server_name:'Test Server',nickname:'Nova',status:'online'}],more:false}");
            if(path.startsWith("v2/players/"))return new JSONObject("{summary:{warnings:2,bans:1},rows:[]}");
            if(path.startsWith("community?view=servers"))return new JSONArray("[{id:'s1',name:'Test Server',game_kind:'classified'}]");
            if(path.startsWith("community?view=bans"))return new JSONObject("{rows:[{proposal_id:'g',id:'r',server_id:'s1',player:'12345',original:'Demo case',state:'active'}]}");
            if(path.startsWith("/api/reviews?"))return new JSONArray("[{player:'12345',status:'Pending',description:'Example'}]");
            if(path.startsWith("player-directory?")||path.startsWith("player-archive?")){
                assertTrue("Missing server scope "+path,"platform".equals(role)||path.contains("server=s1"));
                if(path.startsWith("player-directory?"))return new JSONObject("{rows:[{player:'12345',nickname:'Juno',game_kind:'classified'}]}");
            }
            if(path.startsWith("player-archive?"))return new JSONObject("{rows:[{original:'Sample reason',server_name:'Test Server'}]}");
            if(path.equals("v2/fleet"))return new JSONObject("{rows:[{id:'s1',name:'Test Server',game_kind:'classified',process_owner:'managed',process_status:'running',issued:true}]}");
            if(path.equals("/api/servers/s1/identity"))return new JSONObject("{accounts:[{account:'a1',account_name:'Nova',team:'team-a'}],groups:[{id:'g1',name:'Group'}],members:[{uid:'12345',bound_account:'a1',group_id:'g1',revision:2,custom_title:[{text:'Senior'}],effective_title:[{text:'Senior'}]}]}");
            throw new AssertionError("Unexpected request "+path);
        }
        @Override byte[] evidence(String path){throw new AssertionError("unexpected evidence request");}
    }
    public static class Screen extends PlayerActivity{
        @Override StationApi createApi(){return new Fixtures();}
        @Override protected void checkUpdates(boolean manual){throw new AssertionError("unexpected update request");}
    }
    @Before public void start(){role="member";fresh=signedIn=true;expired=delayed=offline=approved=false;checks=submits=0;challenge=null;}
    @After public void end(){if(controller!=null)controller.pause().stop().destroy();}
    private void open(String identity)throws Exception{
        role=identity;controller=Robolectric.buildActivity(Screen.class).setup();app=controller.get();
        await("快速访问");
    }
    private View root(){return app.getWindow().getDecorView();}
    private static String digest(String value)throws Exception{
        byte[] data=java.security.MessageDigest.getInstance("SHA-256").digest(value.getBytes("UTF-8"));
        StringBuilder b=new StringBuilder();
        for(byte x:data)b.append(String.format(Locale.ROOT,"%02X",x));
        return b.toString();
    }
    private Intent callback(){return new Intent(Intent.ACTION_VIEW,Uri.parse(BrowserVerification.RETURN_URI));}
    private void collect(View node,List<EditText> fields){
        if(node instanceof EditText)fields.add((EditText)node);
        if(node instanceof ViewGroup)for(int i=0;i<((ViewGroup)node).getChildCount();i++)collect(((ViewGroup)node).getChildAt(i),fields);
    }
    private void beginVerification()throws Exception{
        signedIn=false;
        controller=Robolectric.buildActivity(Screen.class).setup();app=controller.get();
        List<EditText> fields=new ArrayList<>();
        collect(root(),fields);
        fields.get(0).setText("fixture@example.test");
        fields.get(1).setText("fixture-value");
    }
    private Button loginButton(View view){
        if(view instanceof Button&&"登录".contentEquals(((Button)view).getText()))return (Button)view;
        if(view instanceof ViewGroup)for(int i=0;i<((ViewGroup)view).getChildCount();i++){
            Button hit=loginButton(((ViewGroup)view).getChildAt(i));if(hit!=null)return hit;
        }
        return null;
    }
    private void awaitBrowser()throws Exception{
        loginButton(root()).performClick();
        Intent page=null;
        for(int i=0;i<100&&page==null;i++){
            Shadows.shadowOf(Looper.getMainLooper()).idle();
            page=Shadows.shadowOf(app).getNextStartedActivity();Thread.sleep(10);
        }
        assertNotNull(page);
        assertEquals(Intent.ACTION_VIEW,page.getAction());
        assertEquals(StationApi.SITE+"/native-verify.html?app=android&purpose=login",page.getDataString().split("#")[0]);
        challenge=page.getData().getFragment();
        assertTrue(challenge.matches("[0-9A-F]{64}"));
        assertNull(page.getExtras());
        controller.pause();
    }
    @Test public void automaticReturnOnlyFinishesOnce()throws Exception{
        beginVerification();awaitBrowser();approved=true;
        controller.newIntent(callback()).resume();
        app.onNewIntent(callback());await("快速访问");
        assertEquals(1,submits);assertEquals(1,checks);
        app.onNewIntent(callback());tap("实时玩家");await("Nova");
        assertNull(Shadows.shadowOf(app).getNextStartedActivity());
    }
    @Test public void manualReturnCompletesPendingOperation()throws Exception{
        beginVerification();awaitBrowser();approved=true;
        controller.resume();await("快速访问");assertEquals(1,submits);
    }
    @Test public void unfinishedReturnCanCancelAndRetry()throws Exception{
        beginVerification();awaitBrowser();String first=challenge;
        controller.newIntent(callback()).resume();
        for(int i=0;i<100&&checks==0;i++){Shadows.shadowOf(Looper.getMainLooper()).idle();Thread.sleep(10);}
        assertEquals(1,checks);assertEquals(0,submits);
        ShadowAlertDialog.getLatestAlertDialog().cancel();await("验证已取消");
        app.onNewIntent(callback());assertEquals(0,submits);
        awaitBrowser();assertNotEquals(first,challenge);approved=true;
        controller.resume();await("快速访问");assertEquals(1,submits);
    }
    @Test public void timeoutAndColdStartNeverSubmit()throws Exception{
        signedIn=false;
        controller=Robolectric.buildActivity(Screen.class,callback()).setup();app=controller.get();
        await("未找到待处理的验证");assertEquals(0,checks);
        controller.pause().stop().destroy();
        beginVerification();awaitBrowser();approved=true;
        org.robolectric.shadows.ShadowSystemClock.advanceBy(java.time.Duration.ofMinutes(4));
        controller.newIntent(callback()).resume();await("验证已过期");
        assertEquals(0,submits);assertEquals(0,checks);assertTrue(loginButton(root()).isEnabled());
    }
    private View find(View view,String label){
        if(view.getVisibility()!=View.VISIBLE)return null;
        assertFalse(view instanceof WebView);
        if(view instanceof TextView&&((TextView)view).getText().toString().contains(label))return view;
        if(view instanceof ViewGroup)for(int i=0;i<((ViewGroup)view).getChildCount();i++){
           View hit=find(((ViewGroup)view).getChildAt(i),label);if(hit!=null)return hit;
        }
        return null;
    }
    private View await(String label)throws Exception{
        for(int i=0;i<120;i++){
            Shadows.shadowOf(Looper.getMainLooper()).idle();
            View v=find(root(),label);if(v!=null)return v;
            Thread.sleep(15);
        }
        throw new AssertionError("not found "+label+" on "+Shadows.shadowOf(root()).innerText());
    }
    private void tap(String text)throws Exception{
        View v=await(text);
        while(v!=null&&!v.isClickable())v=(View)v.getParent();
        assertNotNull(v);assertTrue(v.performClick());
    }
    @Test public void liveDirectoryAndBackStayInApp()throws Exception{
        open("member");tap("实时玩家");await("Nova");await("Orion");
        assertNotNull(find(root(),"管理保护"));assertTrue(hasAction(root(),"踢出"));
        assertFalse(hasAction(root(),"警告"));assertEquals(1,buttons(root(),"踢出"));
        tap("踢出");await("踢出原因");app.onBackPressed();await("实时名单");
        tap("全部功能");tap("玩家目录");await("Nova");app.onBackPressed();await("快速访问");
        assertNull(Shadows.shadowOf(app).getNextStartedActivity());
    }
    private boolean clickButton(View v,String name){
        if(v instanceof Button&&name.contentEquals(((Button)v).getText()))return v.performClick();
        if(v instanceof ViewGroup)for(int i=0;i<((ViewGroup)v).getChildCount();i++)if(clickButton(((ViewGroup)v).getChildAt(i),name))return true;
        return false;
    }
    private int buttons(View v,String name){
        int count=v instanceof Button&&name.contentEquals(((Button)v).getText())?1:0;
        if(v instanceof ViewGroup)for(int i=0;i<((ViewGroup)v).getChildCount();i++)count+=buttons(((ViewGroup)v).getChildAt(i),name);
        return count;
    }
    private boolean hasAction(View view,String label){
        if(view instanceof Button&&label.contentEquals(((Button)view).getText()))return true;
        if(view instanceof ViewGroup)for(int i=0;i<((ViewGroup)view).getChildCount();i++)
            if(hasAction(((ViewGroup)view).getChildAt(i),label))return true;
        return false;
    }
    @Test public void failedPageClearsPreviousActionsAndAllowsRetry()throws Exception{
        open("member");offline=true;tap("实时玩家");await("加载未完成，请点刷新重试。");
        assertNull(find(root(),"快速访问"));assertNull(find(root(),"踢出"));
        offline=false;tap("刷新");await("Nova");await("查询");assertNull(find(root(),"加载未完成，请点刷新重试。"));
    }
    @Test public void staleRosterHasNoTargets()throws Exception{
        fresh=false;open("member");tap("实时玩家");await("实时名单");await("0 / 1");
        assertNull(find(root(),"Nova"));
    }
    @Test public void expiredSessionStaysLocal()throws Exception{
        open("member");expired=true;tap("实时玩家");await("登录已过期");
        assertNotNull(find(root(),"登录管理中心"));assertNull(Shadows.shadowOf(app).getNextStartedActivity());
    }
    @Test public void memberAppealsAndPermissions()throws Exception{
        open("member");tap("封禁管理");await("提交申诉");assertNull(find(root(),"删除误判记录"));
        tap("提交申诉");await("添加截图");app.onBackPressed();tap("全部功能");assertNull(find(root(),"站点管理"));assertNull(find(root(),"团队与权限"));
    }
    @Test public void ownerCanSeeNativeTitles()throws Exception{
        open("owner");tap("全部功能");tap("称号管理");await("Senior");
    }
    @Test public void reviewerGetsCaseListWithoutMemberLiveTab()throws Exception{
        open("platform");await("待审核提案");assertNull(find(root(),"实时玩家"));tap("全局封禁");await("Example");
    }
    @Test public void switchingDuringRefreshDoesNotReopenPlayers()throws Exception{
        open("member");delayed=true;tap("实时玩家");tap("全部功能");tap("玩家目录");
        await("Nova");await("玩家目录");assertNull(find(root(),"Orion"));
        assertNull(Shadows.shadowOf(app).getNextStartedActivity());
    }
    @Test public void serverControlsStayInOwnerWorkspace()throws Exception{
        open("owner");tap("全部功能");tap("接入与下载");await("Test Server");
        assertTrue(hasAction(root(),"接入与下载"));clickButton(root(),"接入与下载");await("安全重启");assertNull(find(root(),"下发插件更新"));
        tap("接入与更换凭据");await("更换凭据并下载完整包");app.onBackPressed();await("运行与守护");
    }
    @Test public void searchEmptyThenPageAndReset()throws Exception{
        open("member");tap("玩家目录");await("Nova");
        List<EditText> fields=new ArrayList<>();collect(root(),fields);
        fields.get(0).setText("missing");tap("查询");await("当前筛选下没有玩家");
        assertNull(find(root(),"下一页"));assertNull(find(root(),"上一页"));assertNull(find(root(),"Nova"));
        fields.clear();collect(root(),fields);fields.get(0).setText("group");tap("查询");await("Luna");
        tap("下一页");await("Vega");assertNull(find(root(),"下一页"));tap("上一页");await("Luna");
        tap("重置");await("Nova");assertNull(find(root(),"下一页"));
    }
    @Test public void pluginPageOnlyShowsGrantedActions()throws Exception{
        open("member");tap("全部功能");tap("插件市场");tap("打开管理页");
        await("选择音频文件");await("录制语音 / 结束");await("试听");
        assertNull(find(root(),"按住喊话"));assertNull(find(root(),"文字转语音"));
        assertNull(find(root(),"管理组权限"));assertNull(Shadows.shadowOf(app).getNextStartedActivity());
    }
    @Test public void directoryHistoryUsesArchiveForPenalties()throws Exception{
        open("member");tap("玩家目录");
        await("Nova");tap("查看档案");await("首次出现");tap("警告记录");await("Sample reason");
        assertNull(Shadows.shadowOf(app).getNextStartedActivity());
    }
    @Test public void memberHistoryDefaultsToAuthorizedScope()throws Exception{
        open("member");tap("全部功能");tap("处罚档案");await("Juno");tap("全局档案");await("详情");
        assertNull(Shadows.shadowOf(app).getNextStartedActivity());
    }
    @Test public void identityEditPreservesExistingBindingAndTitle()throws Exception{
        open("owner");tap("全部功能");tap("称号管理");await("Senior");tap("身份设置");await("保存");
        assertTrue(clickButton(root(),"保存"));await("Senior");
        for(int i=0;i<80&&submits==0;i++){Shadows.shadowOf(Looper.getMainLooper()).idle();Thread.sleep(15);}
        assertEquals(1,submits);
    }
}
