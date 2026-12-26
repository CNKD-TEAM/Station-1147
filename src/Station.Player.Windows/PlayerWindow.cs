// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Drawing;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using System.Threading.Tasks;

static class MainProgram
{
    [STAThread]
    static void Main()
    {
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new PlayerWindow());
    }
}

sealed class PlayerWindow : Form
{
    readonly HttpClient http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
    readonly JavaScriptSerializer json = new JavaScriptSerializer();
    readonly TextBox endpoint = new TextBox { Width = 310, Text = "https://station.example.org" };
    readonly TextBox credential = new TextBox { Width = 230, UseSystemPasswordChar = true, MaxLength = 64 };
    readonly Button connect = new Button { Text = "登录 / 刷新", AutoSize = true };
    readonly Button exit = new Button { Text = "退出登录", AutoSize = true };
    readonly Label notice = new Label { Dock = DockStyle.Bottom, Height = 28, Padding = new Padding(8, 4, 0, 0) };
    readonly TextBox history = Reader();
    readonly TextBox servers = Reader();
    readonly TextBox appeals = Reader();
    readonly ComboBox targets = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
    readonly TextBox reason = new TextBox { Dock = DockStyle.Top, Multiline = true, Height = 70, MaxLength = 2000 };
    readonly Button send = new Button { Text = "提交申诉", Dock = DockStyle.Top, Enabled = false };
    Uri center;
    string token;
    Guid pendingId;
    string pendingKey;

    public PlayerWindow()
    {
        Text = "站点1147 玩家服务";
        ClientSize = new Size(860, 540);
        MinimumSize = new Size(650, 420);
        Font = new Font("Microsoft YaHei UI", 10);
        http.Timeout = TimeSpan.FromSeconds(8);
        http.MaxResponseContentBufferSize = 1024 * 1024;
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8) };
        toolbar.Controls.AddRange(new Control[] { new Label { Text = "中心 HTTPS 地址", AutoSize = true }, endpoint, credential, connect, exit });
        var tabs = new TabControl { Dock = DockStyle.Fill };
        var historyTab = new TabPage("我的处罚"); historyTab.Controls.Add(history);
        var serverTab = new TabPage("服务器"); serverTab.Controls.Add(servers);
        var appealTab = new TabPage("申诉");
        appealTab.Controls.AddRange(new Control[] { appeals, send, reason, targets });
        tabs.TabPages.AddRange(new[] { historyTab, serverTab, appealTab });
        Controls.AddRange(new Control[] { tabs, notice, toolbar });
        connect.Click += async (s, e) => await Run(LoginOrRefresh);
        exit.Click += (s, e) => ClearSession();
        send.Click += async (s, e) => await Run(Submit);
        targets.SelectedIndexChanged += (s, e) => { if (connect.Enabled) send.Enabled = center != null && targets.SelectedItem != null; };
        FormClosed += (s, e) => http.Dispose();
    }

    async Task LoginOrRefresh()
    {
        if (center == null)
        {
            Uri address;
            if (!Uri.TryCreate(endpoint.Text.Trim(), UriKind.Absolute, out address) || address.Scheme != "https" ||
                address.UserInfo.Length > 0 || address.Query.Length > 0 || address.Fragment.Length > 0 ||
                address.AbsolutePath != "/") throw new InvalidOperationException("请输入中心 HTTPS 根地址");
            string key = credential.Text.Trim();
            if (key.Length != 64) throw new InvalidOperationException("请输入 64 位玩家凭据");
            try { await Refresh(address, key); }
            catch { ClearSession(); throw; }
            center = address; token = key; credential.Clear();
            endpoint.Enabled = credential.Enabled = false;
        }
        else await Refresh(center, token);
    }

    async Task<object> Api(Uri address, string key, string resource, object body)
    {
        using (var request = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, new Uri(address, "/api/player/" + resource)))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            if (body != null) request.Content = new StringContent(json.Serialize(body), Encoding.UTF8, "application/json");
            using (var response = await http.SendAsync(request))
            {
                string text = await response.Content.ReadAsStringAsync();
                if (!response.IsSuccessStatusCode)
                {
                    if (response.StatusCode == HttpStatusCode.Unauthorized) throw new InvalidOperationException("登录凭据无效");
                    string error = "中心返回 " + (int)response.StatusCode;
                    try { error = Value((Dictionary<string, object>)json.DeserializeObject(text), "error"); }
                    catch (ArgumentException) { }
                    throw new InvalidOperationException(error);
                }
                return json.DeserializeObject(text);
            }
        }
    }

    async Task Refresh(Uri address, string key)
    {
        var profile = (Dictionary<string, object>)await Api(address, key, "profile", null);
        var roster = (object[])await Api(address, key, "servers", null);
        var open = new HashSet<string>();
        var appealLines = new StringBuilder("申诉渠道 · " + Value(profile, "appealGroup") + "\r\n");
        foreach (Dictionary<string, object> appeal in (object[])profile["appeals"])
        {
            bool pending = Value(appeal, "status") == "pending";
            if (pending) open.Add(Value(appeal, "penalty_id"));
            appealLines.AppendLine().AppendLine(pending ? "待处理" : "已处理").AppendLine(Value(appeal, "body"));
            if (!pending) appealLines.AppendLine(Value(appeal, "decision"));
        }
        var lines = new StringBuilder(Value(profile, "player") + "\r\n");
        targets.Items.Clear();
        foreach (Dictionary<string, object> penalty in (object[])profile["history"])
        {
            string kind = Value(penalty, "kind") == "warning" ? "警告" : (bool)penalty["global"] ? "全局封禁" : "本服封禁";
            string status = Value(penalty, "status");
            string original = Value(penalty, "original");
            lines.AppendLine().AppendLine(kind + " · " + Value(penalty, "server") + " · " + (status == "active" ? "有效" : status == "expired" ? "已到期" : "已撤销"));
            lines.AppendLine(original);
            string english = Value(penalty, "english");
            if (english.Length != 0) lines.AppendLine("【机器自动翻译，仅供参考】").AppendLine(english);
            string id = Value(penalty, "id");
            if (!open.Contains(id)) targets.Items.Add(new Target(id, kind + " · " + original));
        }
        if (targets.Items.Count > 0) targets.SelectedIndex = 0;
        var serverLines = new StringBuilder();
        if (profile.ContainsKey("announcements"))
            foreach (Dictionary<string, object> noticeItem in (object[])profile["announcements"])
                serverLines.AppendLine(Value(noticeItem, "title")).AppendLine(Value(noticeItem, "body")).AppendLine();
        foreach (Dictionary<string, object> row in roster) serverLines.AppendLine(Value(row, "name") + " · " + ((bool)row["online"] ? "在线" : "离线"));
        history.Text = lines.ToString();
        servers.Text = serverLines.ToString();
        appeals.Text = appealLines.ToString();
        notice.Text = "最后同步 " + DateTime.Now.ToString("g");
    }

    async Task Submit()
    {
        var target = targets.SelectedItem as Target;
        if (target == null || string.IsNullOrWhiteSpace(reason.Text)) throw new InvalidOperationException("请选择处罚并填写申诉说明");
        string key = target.Id + reason.Text;
        if (pendingKey != key) { pendingKey = key; pendingId = Guid.NewGuid(); }
        await Api(center, token, "appeals", new { penaltyId = target.Id, reason = reason.Text, requestId = pendingId });
        pendingKey = null;
        reason.Clear();
        await Refresh(center, token);
        notice.Text = "申诉已提交";
    }

    async Task Run(Func<Task> action)
    {
        bool success = false;
        connect.Enabled = exit.Enabled = send.Enabled = false;
        try { await action(); success = true; }
        catch (Exception error) { notice.Text = error is HttpRequestException || error is TaskCanceledException ? "中心连接失败，当前页面保留已显示的信息。" : error.Message; }
        finally { connect.Enabled = exit.Enabled = true; send.Enabled = success && center != null && targets.SelectedItem != null; }
    }

    void ClearSession()
    {
        center = null; token = pendingKey = null; credential.Clear(); reason.Clear();
        history.Clear(); servers.Clear(); appeals.Clear(); targets.Items.Clear(); notice.Text = "";
        endpoint.Enabled = credential.Enabled = true; send.Enabled = false;
    }

    static string Value(Dictionary<string, object> row, string name)
    {
        object value;
        return row.TryGetValue(name, out value) && value != null ? value.ToString() : "";
    }

    static TextBox Reader()
    {
        return new TextBox { Dock = DockStyle.Fill, ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical, BackColor = Color.White };
    }

    sealed class Target
    {
        public readonly string Id;
        readonly string title;
        public Target(string id, string title) { Id = id; this.title = title; }
        public override string ToString() { return title; }
    }
}

