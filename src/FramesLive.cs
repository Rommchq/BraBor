using System.IO.Pipes;
using System.Globalization;
using System.Security.Cryptography;
using System.Security.Principal;

static class FramesLive
{
    internal const string Digest="809C339627136CB618B1C702A330045614D90BED42A9A4C74F0D817D8142845A";
    static string Pipe(Guid id)=>"Brenido.Frames."+id.ToString("N");
    internal static async Task Capture(uint pid,Action<string> receive,CancellationToken cancel)
    {
        Guid id=Guid.NewGuid();
        using var pipe=new NamedPipeServerStream(Pipe(id),PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
        using var worker=await Task.Run(()=>Process.Start(new ProcessStartInfo(Environment.ProcessPath,$"--frames {pid} {id:N}"){UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden}));
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        await pipe.WaitForConnectionAsync(timeout.Token);
        using var reader=new StreamReader(pipe);
        while(await reader.ReadLineAsync(cancel) is string s)receive(s);
    }
    internal static async Task<int> Worker(uint pid,Guid id)
    {
        try{
            if(pid<=4)return 1;
            var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Brenido");
            if(!string.Equals(Path.Combine(folder,"Brenido.exe"),Environment.ProcessPath,StringComparison.OrdinalIgnoreCase))return 2;
            var pm=Path.Combine(folder,"PresentMon.exe");
            using var input=File.OpenRead(pm);
            if(Convert.ToHexString(SHA256.HashData(input))!=Digest)return 3;
            using var pipe=new NamedPipeClientStream(".",Pipe(id),PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Identification);
            await pipe.ConnectAsync(5000);
            using var writer=new StreamWriter(pipe){AutoFlush=true};
            using var process=Process.GetProcessById((int)pid);
            if(process.SessionId!=Process.GetCurrentProcess().SessionId)return 4;
            string session="Brenido"+id.ToString("N");
            Process Launch(string args)=>Process.Start(new ProcessStartInfo(pm,args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=folder});
            using var tool=Launch($"--process_id {pid} --output_stdout --v1_metrics --no_track_input --no_console_stats --session_name {session} --terminate_on_proc_exit --timed 21600 --terminate_after_timed");
            var gone=pipe.ReadAsync(new byte[1].AsMemory()).AsTask();
            var ended=process.WaitForExitAsync();
            _=tool.StandardError.ReadToEndAsync();
            try{
                int col=-1,chain=-1;
                var groups=new Dictionary<string,List<double>>();
                var time=Stopwatch.StartNew();
                while(true){
                    var line=tool.StandardOutput.ReadLineAsync();
                    if(await Task.WhenAny(line,gone,ended)!=line||gone.IsCompleted||ended.IsCompleted)break;
                    string text=await line;if(text==null)break;
                    var row=text.Split(',');
                    if(col<0){col=FrameStats.Column(row,"MsBetweenPresents","FrameTime","MsBetweenDisplayChange");chain=FrameStats.Column(row,"SwapChainAddress");continue;}
                    if(row.Length<=Math.Max(col,chain)||!double.TryParse(row[col],NumberStyles.Float,CultureInfo.InvariantCulture,out double ms)||ms<=0||!double.IsFinite(ms))continue;
                    string key=chain<0?"":row[chain];
                    if(!groups.TryGetValue(key,out var samples))groups[key]=samples=[];
                    samples.Add(ms);
                    if(time.ElapsedMilliseconds>=500){
                        await writer.WriteLineAsync(JsonSerializer.Serialize(groups.Values.MaxBy(x=>x.Count)));
                        groups.Clear();time.Restart();
                    }
                }
            }finally{
                if(!tool.HasExited){
                    using var stop=Launch($"--terminate_existing_session --session_name {session}");
                    stop.WaitForExit(2500);if(!tool.WaitForExit(3000))tool.Kill();
                }
            }
            return 0;
        }catch{return 5;}
    }
}
