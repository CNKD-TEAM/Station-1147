// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

// Only the center calls Model Studio. Never forward account metadata or provider error bodies.
sealed class QwenTranslation(IHttpClientFactory clients, IHostEnvironment environment)
{
    public const string Model="qwen-mt-flash";
    public static readonly Dictionary<string,string> Languages=new(){
        ["en"]="英语", ["zh"]="简体中文", ["zh_tw"]="繁体中文", ["ru"]="俄语",
        ["ja"]="日语", ["ko"]="韩语", ["es"]="西班牙语", ["fr"]="法语",
        ["pt"]="葡萄牙语", ["de"]="德语", ["it"]="意大利语", ["th"]="泰语",
        ["vi"]="越南语", ["id"]="印度尼西亚语", ["ms"]="马来语", ["ar"]="阿拉伯语",
        ["hi"]="印地语", ["he"]="希伯来语", ["my"]="缅甸语", ["ta"]="泰米尔语",
        ["ur"]="乌尔都语", ["bn"]="孟加拉语", ["pl"]="波兰语", ["nl"]="荷兰语",
        ["ro"]="罗马尼亚语", ["tr"]="土耳其语", ["km"]="高棉语", ["lo"]="老挝语",
        ["yue"]="粤语", ["cs"]="捷克语", ["el"]="希腊语", ["sv"]="瑞典语",
        ["hu"]="匈牙利语", ["da"]="丹麦语", ["fi"]="芬兰语", ["uk"]="乌克兰语",
        ["bg"]="保加利亚语", ["sr"]="塞尔维亚语", ["te"]="泰卢固语", ["af"]="南非荷兰语",
        ["hy"]="亚美尼亚语", ["as"]="阿萨姆语", ["ast"]="阿斯图里亚斯语", ["eu"]="巴斯克语",
        ["be"]="白俄罗斯语", ["bs"]="波斯尼亚语", ["ca"]="加泰罗尼亚语", ["ceb"]="宿务语",
        ["hr"]="克罗地亚语", ["arz"]="埃及阿拉伯语", ["et"]="爱沙尼亚语", ["gl"]="加利西亚语",
        ["ka"]="格鲁吉亚语", ["gu"]="古吉拉特语", ["is"]="冰岛语", ["jv"]="爪哇语",
        ["kn"]="卡纳达语", ["kk"]="哈萨克语", ["lv"]="拉脱维亚语", ["lt"]="立陶宛语",
        ["lb"]="卢森堡语", ["mk"]="马其顿语", ["mai"]="马加希语", ["mt"]="马耳他语",
        ["mr"]="马拉地语", ["acm"]="美索不达米亚阿拉伯语", ["ary"]="摩洛哥阿拉伯语", ["ars"]="内志阿拉伯语",
        ["ne"]="尼泊尔语", ["az"]="北阿塞拜疆语", ["apc"]="北黎凡特阿拉伯语", ["uz"]="北乌兹别克语",
        ["nb"]="书面语挪威语", ["nn"]="新挪威语", ["oc"]="奥克语", ["or"]="奥里亚语",
        ["pag"]="邦阿西楠语", ["scn"]="西西里语", ["sd"]="信德语", ["si"]="僧伽罗语",
        ["sk"]="斯洛伐克语", ["sl"]="斯洛文尼亚语", ["ajp"]="南黎凡特阿拉伯语", ["sw"]="斯瓦希里语",
        ["tl"]="他加禄语", ["acq"]="塔伊兹-亚丁阿拉伯语", ["sq"]="托斯克阿尔巴尼亚语", ["aeb"]="突尼斯阿拉伯语",
        ["vec"]="威尼斯语", ["war"]="瓦莱语", ["cy"]="威尔士语", ["fa"]="西波斯语",
    };
    public sealed class Credentials
    {
        public required string Key {get;init;}
        public string Workspace {get;init;}="";
    }
    readonly string? file=Environment.GetEnvironmentVariable("STATION_QWEN_CONFIG");
    readonly string? secret=Environment.GetEnvironmentVariable("DASHSCOPE_API_KEY");
    public bool CanSave=>string.IsNullOrWhiteSpace(secret)&&!string.IsNullOrWhiteSpace(file)&&Path.IsPathFullyQualified(file);
    public Credentials? Current()
    {
        if(!string.IsNullOrWhiteSpace(secret))
            return new(){Key=secret.Trim(),Workspace=Environment.GetEnvironmentVariable("STATION_QWEN_WORKSPACE")?.Trim()??""};
        if(!CanSave||!File.Exists(file))return null;
        try{return JsonSerializer.Deserialize<Credentials>(File.ReadAllText(file));}
        catch(Exception ex) when(ex is JsonException or IOException or UnauthorizedAccessException)
        {throw new Problem(503,"无法读取百炼配置，请联系中心管理员");}
    }
    public void Save(Credentials credentials)
    {
        if(!CanSave)throw new Problem(409,"此中心由运维环境管理密钥");
        var temp=file+"."+Guid.NewGuid().ToString("N");
        try{
            var options=new FileStreamOptions{Mode=FileMode.CreateNew,Access=FileAccess.Write};
            if(!OperatingSystem.IsWindows())options.UnixCreateMode=UnixFileMode.UserRead|UnixFileMode.UserWrite;
            using(var stream=new FileStream(temp,options)){
                JsonSerializer.Serialize(stream,credentials);
                stream.Flush(true);
            }
            File.Move(temp,file!,true);
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){
            throw new Problem(503,"试译成功，但无法保存，请检查中心配置目录权限");
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    Uri Endpoint(Credentials credentials)
    {
        if(!Regex.IsMatch(credentials.Key??"","^sk-[a-zA-Z0-9_.-]{12,250}\\z"))
            throw new Problem(400,"请使用百炼北京地域的 API Key，云账号 AccessKey 无法直接调用翻译");
        var id=credentials.Workspace;
        if(id.Length!=0&&!Regex.IsMatch(id,"^[a-z0-9][a-z0-9-]{0,61}[a-z0-9]\\z"))
            throw new Problem(400,"请填写百炼业务空间 ID，无需填写网址");
        if(environment.IsDevelopment()&&Environment.GetEnvironmentVariable("STATION_QWEN_MOCK_PORT") is string port){
            if(!credentials.Key!.StartsWith("sk-test-",StringComparison.Ordinal)||!ushort.TryParse(port,out var local)||local==0)
                throw new Problem(400,"本地模拟只可使用测试凭据");
            return new Uri($"http://127.0.0.1:{local}/compatible-mode/v1/chat/completions");
        }
        var host=id.Length==0?"dashscope.aliyuncs.com":id+".cn-beijing.maas.aliyuncs.com";
        return new Uri("https://"+host+"/compatible-mode/v1/chat/completions");
    }
    public async Task<string> Run(string text,string source,string target,CancellationToken stop,Credentials? trial=null)
    {
        if((source!="auto"&&!Languages.ContainsKey(source))||!Languages.ContainsKey(target)||source==target)
            throw new Problem(400,"请选择不同的原文和译文语言");
        var credentials=trial??Current()??throw new Problem(503,"中心尚未配置百炼翻译，请联系中心管理员");
        using var client=clients.CreateClient("translator");
        using var request=new HttpRequestMessage(HttpMethod.Post,Endpoint(credentials));
        request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",credentials.Key);
        request.Content=JsonContent.Create(new{
            model=Model,messages=new[]{new{role="user",content=text}},
            translation_options=new{source_lang=source,target_lang=target}
        });
        try{
            using var response=await client.SendAsync(request,stop);
            if(!response.IsSuccessStatusCode)throw (int)response.StatusCode switch{
                401=>new Problem(502,"百炼鉴权失败，请检查 API Key 和地域"),
                402 or 403=>new Problem(502,"百炼拒绝请求，请检查模型权限、余额和额度"),
                429=>new Problem(429,"百炼请求过多或额度用尽，请稍后重试"),
                400=>new Problem(400,"百炼未接受本次翻译，请检查原文和语种"),
                _=>new Problem(502,"百炼翻译服务暂不可用")
            };
            var body=await response.Content.ReadFromJsonAsync<JsonElement>(stop);
            var first=body.GetProperty("choices")[0];
            if(first.TryGetProperty("finish_reason",out var end)&&end.GetString()!="stop")
                throw new Problem(502,"百炼未返回完整译文，请缩短文本或重试");
            var result=first.GetProperty("message").GetProperty("content").GetString()?.Trim();
            return result is {Length:>0 and <=4000}?result:throw new Problem(502,"未收到有效译文");
        }catch(OperationCanceledException)when(!stop.IsCancellationRequested){
            throw new Problem(504,"百炼翻译超时，请稍后重试");
        }catch(HttpRequestException){throw new Problem(502,"中心暂时无法连接百炼");}
        catch(Exception e)when(e is JsonException or KeyNotFoundException or IndexOutOfRangeException or InvalidOperationException){
            throw new Problem(502,"百炼返回的译文格式异常");
        }
    }
}
