using System.IO.Pipes;
using System.Security.Principal;
using System.Runtime.InteropServices;

sealed class NativeRam
{
    internal static bool ValidColors(Dictionary<int,uint> values)=>
        values!=null && values.All(x=>x.Key is 0 or 1 && x.Value<=0xffffff);
    internal static uint Pack(Color c)=>(uint)(c.R|(c.G<<8)|(c.B<<16));
    internal record Job(Dictionary<int,byte[]> Target,Dictionary<int,byte[]> Expected,Dictionary<int,Strip> Motion,bool Screen=false);
    internal record Result(Dictionary<int,byte[]> Before,string Error);
    static byte[] State(uint rgb)=>[1,..Ene.Frame(rgb)];
    static bool States(Dictionary<int,byte[]> map)=>map!=null && map.All(x=>x.Key is 0 or 1 && x.Value?.Length==25 && x.Value[0]<=1);
    internal static bool Valid(Job j)=>j!=null && States(j.Target) && j.Target.Count>0 && States(j.Expected)
        && j.Motion!=null && (!j.Screen || j.Motion.Count==2) && j.Expected.Keys.All(j.Target.ContainsKey)
        && j.Motion.All(x=>x.Value?.Valid==true && x.Value.Mode!=1 && j.Target.TryGetValue(x.Key,out var b) && b.SequenceEqual(State(x.Value.Rgb)));
    static string Name=>"BraBor.Ddr5."+Process.GetCurrentProcess().SessionId;
    [DllImport("kernel32.dll")]
    static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe,out uint id);
    static void Send(Stream pipe,object message)
    {
        var bytes=JsonSerializer.SerializeToUtf8Bytes(message);
        pipe.Write(BitConverter.GetBytes(bytes.Length));
        pipe.Write(bytes);
    }
    static async Task<T> Receive<T>(Stream pipe,CancellationToken cancel)
    {
        var header=new byte[4];
        await pipe.ReadExactlyAsync(header,cancel);
        int size=BitConverter.ToInt32(header);
        if(size is <1 or >4096)throw new InvalidDataException();
        var bytes=new byte[size];
        await pipe.ReadExactlyAsync(bytes,cancel);
        return JsonSerializer.Deserialize<T>(bytes)??throw new InvalidDataException();
    }
    internal static int Worker()
    {
        try
        {
            using var pipe=new NamedPipeClientStream(".",Name,PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Identification);
            pipe.Connect(5000);
            if(!GetNamedPipeServerProcessId(pipe.SafePipeHandle,out var id))return 2;
            using var owner=Process.GetProcessById((int)id);
            if(owner.SessionId!=Process.GetCurrentProcess().SessionId ||
               !string.Equals(owner.MainModule.FileName,Environment.ProcessPath,StringComparison.OrdinalIgnoreCase))return 2;
            using var timeout=new CancellationTokenSource(5000);
            var job=Receive<Job>(pipe,timeout.Token).GetAwaiter().GetResult();
            if(!Valid(job))return 2;
            bool started=false;
            try
            {
                if(Process.GetProcessesByName("OpenRGB").Length!=0)throw new IOException("Закройте OpenRGB");
                using var device=new Ene();
                var before=device.Apply(job.Target,job.Expected);
                Send(pipe,new Result(before,null));
                started=true;
                if(job.Motion.Count>0)
                {
                    if(job.Screen)
                    {
                        var feed=new Feed();
                        device.Animate(job.Motion,feed.Read(pipe),feed);
                        device.Apply(before,job.Target);
                    }
                    else device.Animate(job.Motion,pipe.ReadAsync(new byte[1].AsMemory()).AsTask());
                    if(pipe.IsConnected)pipe.WriteByte(1);
                }
                return 0;
            }
            catch(Exception e){if(!started)Send(pipe,new Result(null,e.Message));return 4;}
        }
        catch{return 3;}
    }

    readonly SemaphoreSlim gate=new(1,1);
    readonly Dictionary<int,byte[]> original=[],sent=[];
    Dictionary<int,Strip> active=[];
    NamedPipeServerStream live;
    Task<int> ended;
    internal Action Failed;
    internal void Close()=>Interlocked.Exchange(ref live,null)?.Dispose();
    async Task MonitorWorker(NamedPipeServerStream server,Task<int> exit)
    {
        try{await exit;}catch(IOException){}
        if(Interlocked.CompareExchange(ref live,null,server)==server)
        {
            server.Dispose();
            Failed?.Invoke();
        }
    }
    internal sealed class Feed
    {
        internal volatile byte[] Pair;
        internal async Task Read(Stream pipe)
        {
            var tag=new byte[1];
            while(await pipe.ReadAsync(tag)==1 && tag[0]==2)
            {
                var rgb=new byte[6];
                await pipe.ReadExactlyAsync(rgb);
                Pair=rgb;
            }
        }
    }
    internal void ScreenFrame(Color a,Color b)
    {
        var pipe=live??throw new IOException("Нет соединения с DDR5");
        pipe.Write([2,a.R,a.G,a.B,b.R,b.G,b.B]);
    }
    internal async Task Screen(bool start,Color[] colors=null)
    {
        await gate.WaitAsync();
        try
        {
            if(start)
            {
                var motion=new Dictionary<int,Strip>{[0]=new(Pack(colors[3]),2),[1]=new(Pack(colors[4]),2)};
                await Run(new(motion.ToDictionary(x=>x.Key,x=>State(x.Value.Rgb)),new(sent),motion,true));
            }
            else await Stop();
        }
        finally
        {
            try
            {
                if(live==null && active.Count>0)await Run(new(new(sent),new(sent),active));
            }
            finally{gate.Release();}
        }
    }
    async Task Stop()
    {
        using(var last=Interlocked.Exchange(ref live,null))
        {
            if(last!=null)
            {
                last.WriteByte(1);
                if(await ended.WaitAsync(TimeSpan.FromSeconds(4))!=1)throw new IOException("DDR5 не ответила");
            }
        }
    }
    async Task<Result> Run(Job job)
    {
        if(!Valid(job))throw new InvalidDataException();
        await Stop();
        var server=new NamedPipeServerStream(Name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
        bool keep=false;
        try
        {
            using var timeout=new CancellationTokenSource(12000);
            dynamic scheduler=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            scheduler.Connect();
            dynamic task=scheduler.GetFolder("\\").GetTask(MemoryTask.Name);
            task.Run(null);
            await server.WaitForConnectionAsync(timeout.Token);
            Send(server,job);
            var result=await Receive<Result>(server,timeout.Token);
            if(result.Error!=null)throw new IOException(result.Error);
            if(!States(result.Before)||!job.Target.Keys.All(result.Before.ContainsKey))throw new InvalidDataException();
            if(job.Motion.Count>0)
            {
                ended=server.ReadAsync(new byte[1].AsMemory()).AsTask();
                live=server;keep=true;
                _=MonitorWorker(server,ended);
            }
            return result;
        }
        finally{if(!keep)server.Dispose();}
    }
    internal async Task<string> Apply(Dictionary<int,uint> target=null,Strip style=null,Dictionary<int,Strip> saved=null)
    {
        if(!await gate.WaitAsync(0))throw new IOException("Память занята");
        try
        {
            var undo=target==null;
            if(undo && original.Count==0)return "Нет активного цвета";
            var data=undo?new Dictionary<int,byte[]>(original):target.ToDictionary(x=>x.Key,x=>State(x.Value));
            var motion=new Dictionary<int,Strip>(active);
            foreach(var i in data.Keys)
            {
                motion.Remove(i);
                if(!undo && (saved?.GetValueOrDefault(i)??style) is {Mode:not 1} s)motion[i]=s;
            }
            foreach(var i in motion.Keys)data.TryAdd(i,State(motion[i].Rgb));
            var expected=sent.Where(x=>data.ContainsKey(x.Key)).ToDictionary();
            var response=await Run(new(data,expected,motion));
            active=motion;
            if(undo){sent.Clear();original.Clear();return "Память восстановлена";}
            foreach(var (i,value) in data){original.TryAdd(i,response.Before[i]);sent[i]=value;}
            return "Память подтверждена";
        }
        finally{gate.Release();}
    }
}

partial class Shell
{
    async Task ResumeMemory()
    {
        ram.Failed=()=>Dispatcher.InvokeAsync(()=>{Audit.Write("DDR5 · эффект остановлен");Toast("Эффект памяти остановлен");});
        if(cfg.MemoryColors.Count==0)return;
        var colors=new Dictionary<int,uint>(cfg.MemoryColors);
        var styles=new Dictionary<int,Strip>(cfg.MemoryEffects);
        try{Audit.Write("DDR5 запуск · "+await Task.Run(()=>ram.Apply(colors,null,styles)));}
        catch(Exception ex){Audit.Write("DDR5 запуск · "+ex.Message);}
    }
}

