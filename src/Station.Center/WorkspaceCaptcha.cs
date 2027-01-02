// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Text.Json;

sealed class WorkspaceCaptcha(HttpClient client,IConfiguration configuration,IHostEnvironment environment)
{
    string? RawEndpoint=>configuration["Workspace:Cap:ApiEndpoint"];
    string? Secret=>configuration["Workspace:Cap:Secret"];
    bool Enabled=>configuration.GetValue("Workspace:Cap:Required",false)||
        !string.IsNullOrWhiteSpace(RawEndpoint)||!string.IsNullOrWhiteSpace(Secret);

    public string? Endpoint
    {
        get
        {
            if(!Uri.TryCreate(RawEndpoint,UriKind.Absolute,out var uri)||uri.UserInfo.Length>0||
                uri.Query.Length>0||uri.Fragment.Length>0||!uri.AbsolutePath.EndsWith('/'))return null;
            return uri.Scheme==Uri.UriSchemeHttps||
                environment.IsDevelopment()&&uri.IsLoopback&&uri.Scheme==Uri.UriSchemeHttp?uri.AbsoluteUri:null;
        }
    }
    public bool Configured=>Endpoint!=null&&!string.IsNullOrWhiteSpace(Secret);

    public bool LoginRequired(SitePolicy site)=>Enabled&&site.CapLogin;
    public object PublicSettings(SitePolicy site)=>new{
        endpoint=Enabled?Endpoint:null,ready=Configured,login=Enabled&&site.CapLogin,
        sendCode=Enabled&&site.CapSendCode,signup=Enabled&&site.CapSignup
    };

    public async Task Verify(bool protectedRoute,JsonElement body,CancellationToken cancellation,string? nativePurpose=null)
    {
        if(!Enabled||!protectedRoute)return;
        if(!Configured)throw new Problem(503,"人机验证暂不可用，请联系站点管理员");
        if(nativePurpose!=null && body.TryGetProperty("verifier",out _)){
            NativeSessions.Consume(body,nativePurpose);
            return;
        }
        var responseToken=Input.Text(body,"capToken",2048,false).Trim();
        if(responseToken.Length==0)throw new Problem(400,"请先勾选人机验证");
        try{
            using var response=await client.PostAsJsonAsync(Endpoint+"siteverify",
                new{secret=Secret,response=responseToken},cancellation);
            if((int)response.StatusCode>=500||(int)response.StatusCode<200||
                (int)response.StatusCode is >=300 and <400)
                throw new Problem(503,"人机验证服务暂时无法连接，请稍后重试");
            var outcome=await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken:cancellation);
            if(outcome.ValueKind!=JsonValueKind.Object)throw new Problem(503,"人机验证服务返回异常");
            if(response.IsSuccessStatusCode&&outcome.TryGetProperty("success",out var result)&&result.ValueKind==JsonValueKind.True)return;
            var error=outcome.TryGetProperty("error",out var detail)&&detail.ValueKind==JsonValueKind.String?
                detail.GetString():null;
            if(error?.Contains("secret",StringComparison.OrdinalIgnoreCase)==true)
                throw new Problem(503,"人机验证服务暂不可用，请联系站点管理员");
            throw new Problem(400,error?.Contains("expir",StringComparison.OrdinalIgnoreCase)==true?
                "人机验证已过期，请重新勾选": "人机验证无效、已使用或已过期，请重新勾选");
        }catch(Exception error) when(error is HttpRequestException or IOException or OperationCanceledException or JsonException){
            throw new Problem(503,"人机验证服务暂时无法连接，请稍后重试");
        }
    }
}
