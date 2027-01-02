// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Diagnostics;
using System.Text;
using System.Buffers.Binary;

static class VoiceAudio
{
    static readonly SemaphoreSlim Slots=new(2,2);
    static int ReadInt(byte[] b,int at)=>BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(at,4));
    static short ReadShort(byte[] b,int at)=>BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(at,2));
    static byte[]? Wave(byte[] b)
    {
        if(b.Length<44||!b.AsSpan(0,4).SequenceEqual("RIFF"u8)||!b.AsSpan(8,4).SequenceEqual("WAVE"u8))return null;
        int rate=0,channels=0;
        for(int i=12;i<=b.Length-8;){
            int n=ReadInt(b,i+4),start=i+8;
            if(n<0)return null;
            if(b.AsSpan(i,4).SequenceEqual("data"u8)&&rate>0){
                n=Math.Min(n,b.Length-start);
                int samples=n/(channels*2);
                if(samples<1||samples>rate*60)throw new Problem(400,"音频最长 60 秒");
                var result=new byte[2*(int)((long)samples*8000/rate)];
                for(int j=0;j<result.Length/2;j++){
                    int first=(int)((long)j*rate/8000),end=(int)((long)(j+1)*rate/8000),total=0;
                    for(int s=first;s<end;s++)for(int c=0;c<channels;c++)total+=ReadShort(b,start+2*(s*channels+c));
                    BinaryPrimitives.WriteInt16LittleEndian(result.AsSpan(j*2),(short)(total/((end-first)*channels)));
                }
                return result;
            }
            if(n>b.Length-start)break;
            if(b.AsSpan(i,4).SequenceEqual("fmt "u8)&&n>=16){
                if(ReadShort(b,start)!=1||ReadShort(b,start+14)!=16)return null;
                channels=ReadShort(b,start+2);rate=ReadInt(b,start+4);
                if(channels is <1 or >2||rate is <8000 or >192000)return null;
            }
            i=start+n+(n&1);
        }
        return null;
    }
    public static async Task<byte[]> Prepare(string? speech,byte[]? file,CancellationToken cancel)
    {
        if(!await Slots.WaitAsync(0,cancel))throw new Problem(429,"音频处理繁忙");
        try{
            if(speech!=null){
                if(OperatingSystem.IsWindows()){
                    const string script="""
                        $ErrorActionPreference='Stop'
                        Add-Type -AssemblyName System.Speech
                        $voice=New-Object System.Speech.Synthesis.SpeechSynthesizer
                        $stream=New-Object IO.MemoryStream
                        $voice.SetOutputToWaveStream($stream)
                        $voice.Speak([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String([Console]::In.ReadToEnd())))
                        $voice.Dispose()
                        $bytes=$stream.ToArray()
                        [Console]::OpenStandardOutput().Write($bytes,0,$bytes.Length)
                        """;
                    file=await Run("powershell.exe",["-NoProfile","-NonInteractive","-Command",script],Encoding.ASCII.GetBytes(Convert.ToBase64String(Encoding.UTF8.GetBytes(speech))),6300000,cancel);
                }else{
                    file=await Run("espeak-ng",["--stdin","--stdout","-v",speech.Any(ch=>ch>127)?"cmn":"en"],Encoding.UTF8.GetBytes(speech),6300000,cancel);
                }
            }
            if(file==null||file.Length<10)throw new Problem(400,"未收到可播放音频");
            var result=Wave(file);
            if(result==null){
                string format=Encoding.ASCII.GetString(file,0,4) switch{
                    "RIFF"=>"wav","OggS"=>"ogg","fLaC"=>"flac",_=>Encoding.ASCII.GetString(file,4,4)=="ftyp"?"mov":
                    (file[0]==255&&(file[1]&246)==240)?"aac":(file[0]==255&&file[1]>=224||file[0]==73&&file[1]==68&&file[2]==51)?"mp3":
                    throw new Problem(400,"请上传 WAV、MP3、M4A、AAC、OGG 或 FLAC 音频")};
                result=await Run(Environment.GetEnvironmentVariable("STATION_FFMPEG")??"ffmpeg",
                    ["-v","error","-nostdin","-protocol_whitelist","pipe","-threads","1","-f",format,"-i","pipe:0","-vn","-t","60.1","-ac","1","-ar","8000","-f","s16le","pipe:1"],file,960000,cancel);
            }
            if(result.Length<800||result.Length%2!=0)throw new Problem(400,"音频损坏或太短");
            return result;
        }finally{Slots.Release();}
    }
    static async Task<byte[]> Run(string file,string[] options,byte[] data,int limit,CancellationToken cancel)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        deadline.CancelAfter(10000);
        var info=new ProcessStartInfo(file){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var arg in options)info.ArgumentList.Add(arg);
        using var process=new Process{StartInfo=info};
        try{process.Start();}catch(System.ComponentModel.Win32Exception){throw new Problem(503,file=="espeak-ng"?"中心未安装 espeak-ng":"中心缺少解码器，请使用 16 位 PCM WAV");}
        try{
            var ct=deadline.Token;
            var sink=process.StandardError.BaseStream.CopyToAsync(Stream.Null,ct);
            async Task Supply(){await process.StandardInput.BaseStream.WriteAsync(data,ct);process.StandardInput.Close();}
            var input=Supply();
            using var output=new MemoryStream();
            byte[] buffer=new byte[16384];int n;
            while((n=await process.StandardOutput.BaseStream.ReadAsync(buffer,ct))>0){
                if(output.Length+n>limit)throw new Problem(400,"音频最长 60 秒");
                output.Write(buffer,0,n);
            }
            await Task.WhenAll(input,sink,process.WaitForExitAsync(ct));
            if(process.ExitCode!=0)throw new Problem(400,"无法解码，请转换为 PCM WAV 后重试");
            return output.ToArray();
        }catch(Exception e)when(e is IOException or OperationCanceledException){throw new Problem(400,"音频处理失败或超时");}
        finally{if(!process.HasExited)process.Kill(true);}
    }
    public static byte[] Encode(byte[] pcm){
        if(pcm.Length%2!=0)throw new Problem(400,"语音采样无效");
        var packed=new byte[pcm.Length/2];
        for(int i=0;i<packed.Length;i++){
            int val=ReadShort(pcm,2*i);
            int magnitude=Math.Min(32635,Math.Abs(val))+132;
            int exponent=7;
            for(int bit=16384;exponent>0&&(magnitude&bit)==0;bit>>=1)exponent--;
            packed[i]=(byte)~((val<0?128:0)|(exponent<<4)|((magnitude>>(exponent+3))&15));
        }
        return packed;
    }
}
