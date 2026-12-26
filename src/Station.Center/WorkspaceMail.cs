// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Net.Sockets;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

static class WorkspaceMail
{
    public static void RequireConfiguration(IConfiguration configuration)
    {
        if(string.IsNullOrWhiteSpace(configuration["Workspace:Smtp:Host"]) ||
            !MailboxAddress.TryParse(configuration["Workspace:Smtp:From"],out _))
            throw new Problem(503,"验证邮件尚未配置");
    }

    public static Task SendVerification(IConfiguration configuration,IHostEnvironment environment,string to,string code,
        string siteName,int minutes,CancellationToken cancellation)=>Send(configuration,environment,to,
        siteName+" 邮箱验证",$"邮箱验证码为 {code}，{minutes} 分钟内有效。",cancellation);

    public static Task SendRecovery(IConfiguration configuration,IHostEnvironment environment,string to,string code,
        string siteName,int minutes,CancellationToken cancellation)=>Send(configuration,environment,to,
        siteName+" 重设密码",$"密码重设验证码为 {code}，{minutes} 分钟内有效。如果您未申请重设密码，可以忽略这封邮件。",cancellation);

    static async Task Send(IConfiguration configuration,IHostEnvironment environment,string to,string subject,string text,CancellationToken cancellation)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(12));
        using var client=new SmtpClient();
        await Connect(client,configuration,environment,deadline.Token);
        var message=new MimeMessage { Subject=subject,Body=new TextPart("plain") { Text=text } };
        message.From.Add(MailboxAddress.Parse(configuration["Workspace:Smtp:From"]!));
        message.To.Add(MailboxAddress.Parse(to));
        await client.SendAsync(FormatOptions.Default,new SmtpSendRequest(message),deadline.Token);
    }

    public static async Task Check(IConfiguration configuration,IHostEnvironment environment)
    {
        RequireConfiguration(configuration);
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(12));
        using var client=new SmtpClient();
        await Connect(client,configuration,environment,deadline.Token);
        await client.NoOpAsync(deadline.Token);
    }

    static async Task Connect(SmtpClient client,IConfiguration configuration,IHostEnvironment environment,CancellationToken cancellation)
    {
        var host=configuration["Workspace:Smtp:Host"]!;
        var port=configuration.GetValue("Workspace:Smtp:Port",587);
        var security=port==465?SecureSocketOptions.SslOnConnect:
            environment.IsDevelopment()&&host is ("127.0.0.1" or "::1")?SecureSocketOptions.None:SecureSocketOptions.StartTls;
        await client.ConnectAsync(host,port,security,cancellation);
        if(configuration["Workspace:Smtp:User"] is {Length:>0} user)
            await client.AuthenticateAsync(user,configuration["Workspace:Smtp:Password"]??"",cancellation);
    }

    public static bool IsTransportFailure(Exception error)=>error is IOException or SocketException or
        SmtpCommandException or AuthenticationException or SslHandshakeException or
        OperationCanceledException or FormatException;
}
