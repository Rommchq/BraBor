sealed class AmbientRun
{
    readonly LightSession headers;
    readonly Kd68 keys;
    readonly NativeRam ram;
    readonly Strip previous;
    internal RoomLamp[] Room;
    internal volatile AmbientOptions Options;
    internal volatile Color[] Output;
    internal volatile string Status="Подключение…";
    internal readonly CancellationTokenSource Stop=new();
    internal bool Automatic,Restoring;
    internal AmbientRun(LightSession board,Kd68 kd,NativeRam memory,Strip prior,AmbientOptions options)
    {
        headers=board;keys=kd;ram=memory;previous=prior;Options=options;
    }

    internal void Run(bool cs2)
    {
        var before=headers.Snapshot();
        bool board=false,keyboard=false,memory=false;
        var initialWrites=Room.Select(l=>l?.Writes??0).ToArray();
        long count=0,updates=0,start=Environment.TickCount64;
        var errors=new List<string>();
        GameFeed feed=null;
        try
        {
            
            var game=new GameCues();
            bool attempted=false;
            var token=Stop.Token;
            using var capture=new DesktopFrame(Options.Display);
            Color[] sample=null;
            long last=start;
            var current=Enumerable.Repeat(previous?.Color??Colors.Black,8).ToArray();
            while(!token.IsCancellationRequested)
            {
                var o=Options;
                if(o.Mode==1 && cs2 && !attempted)
                {
                    attempted=true;
                    try{feed=new GameFeed();}catch(Exception e){errors.Add("CS2 · "+e.Message);Status=errors[^1];}
                }
                else if(o.Mode!=1 && attempted){feed?.Dispose();feed=null;attempted=false;}
                long now=Environment.TickCount64;
                int period=1000/o.Rate;
                var frame=capture.Read(o.Bars);
                if(frame!=null){sample=frame;updates++;}
                if(sample==null)
                {
                    if(now-start>3000)throw new IOException("Нет изображения");
                    continue;
                }
                if(token.IsCancellationRequested)break;
                if(feed!=null && Interlocked.Exchange(ref feed.Pending,null) is {} state)game.Update(state,now);
                var cue=o.Mode==1?game.Detect(sample,now):null;
                var next=new Color[8];
                for(int i=0;i<8;i++)
                {
                    int zone=o.Zone(i);
                    next[i]=AmbientMath.Filter(current[i],cue??AmbientMath.Tone(sample[zone],o),o,Math.Clamp(now-last,period,250));
                }
                last=now;
                if(count==0)
                {
                    try{headers.Apply(Enumerable.Range(0,3).ToDictionary(i=>i,i=>Strip.From(next[i])));board=true;}
                    catch(Exception e){errors.Add("Корпус · "+e.Message);}
                    try{keys.Set(next[5],false);keyboard=true;}
                    catch(Exception e){errors.Add("KD68B · "+e.Message);}
                    try{ram.Screen(true,next).GetAwaiter().GetResult();memory=true;}
                    catch(Exception e){errors.Add("DDR5 · "+e.Message);}
                    if(Restoring && (!board || !keyboard || !memory))
                        throw new IOException(string.Join(" · ",errors));
                    if(memory)ram.ScreenFrame(next[3],next[4]);
                    if(!board&&!keyboard&&!memory&&!Room.Any(l=>l?.Enabled==true))throw new IOException(string.Join(" · ",errors));
                    Status=errors.Count==0?"Экран подключён":string.Join(" · ",errors);
                    Audit.Write("Ambient start · ARGB="+board+" KD68B="+keyboard+" DDR5="+memory+" · "+Status);
                }
                else if(!next.SequenceEqual(current)||count%40==0)
                {
                    if(memory)ram.ScreenFrame(next[3],next[4]);
                    if(board)headers.ScreenFrame(next);
                    if(keyboard)keys.ScreenFrame(next[5]);
                }
                foreach(var lamp in Room)if(lamp!=null)lamp.Screen=next;
                if(count==100 || count==200 || count==300 || count>0&&count%600==0)
                    Audit.Write("Raingel · RGB за "+count+" циклов "+string.Join("/",Room.Select((l,i)=>(l?.Writes??0)-initialWrites[i])));
                current=next;Output=next;count++;
                token.WaitHandle.WaitOne((int)Math.Max(1,period-(Environment.TickCount64-now)));
            }
        }
        finally
        {
            foreach(var lamp in Room)if(lamp!=null)lamp.Screen=null;
            feed?.Dispose();
            void Restore(Action restore)
            {
                try{restore();}catch(Exception e){errors.Add(e.Message);}
            }
            if(board)Restore(()=>{if(!headers.Restore(before))throw new IOException("Профиль платы изменился");});
            if(keyboard)Restore(()=>keys.Set(previous?.Color??Colors.Black,previous==null,previous));
            if(memory)Restore(()=>ram.Screen(false).GetAwaiter().GetResult());
            Status=errors.Count==0?"Предыдущий свет восстановлен":string.Join(" · ",errors);
            Audit.Write($"Ambient stop · {count} ticks, {updates} frames, {Environment.TickCount64-start} ms · {Status}");
        }
    }
}

partial class Shell
{
    AmbientRun ambient;
    string ambientMessage="Основной экран · DirectX";
    bool blockedGame;
    Task memoryReady=Task.CompletedTask;
    long resumeAt;
    int retries;
    void RememberScreen(bool wanted)
    {
        resumeAt=0;
        retries=0;
        if(cfg.LiveWanted==wanted)return;
        cfg.LiveWanted=wanted;
        cfg.Save();
    }
    async void StartAmbient(bool auto=false,bool restoring=false)
    {
        if(ambient!=null||applying||syncing||changingKeyboard)return;
        if(!auto&&!restoring)RememberScreen(true);
        var prior=cfg.KeyEffect;
        if(prior==null&&cfg.HeldKeys is string h&&Valid("#"+h))prior=Strip.From((Color)ColorConverter.ConvertFromString("#"+h));
        keysVersion++;
        var options=cfg.Ambient with {Zones=[..cfg.Ambient.Zones],LampZones=[..cfg.Ambient.LampZones]};
        bool cs2=string.Equals(Path.GetFileNameWithoutExtension(ForegroundApp()),"cs2",StringComparison.OrdinalIgnoreCase);
        var run=ambient=new(headers,kd,ram,prior,options){Automatic=auto,Restoring=restoring&&retries<5,Room=room};
        if(page==4||page==8)Go(page);
        try
        {
            await memoryReady;
            if(run.Stop.IsCancellationRequested)return;
            if(restoring)Audit.Write($"Ambient resume · режим {options.Mode}, корпус {options.Layout}, {options.Rate} Гц");
            await Task.Run(()=>run.Run(cs2||!auto));
            ambientMessage=run.Status;
        }
        catch(Exception e)
        {
            ambientMessage="Синхронизация остановлена · "+e.Message;
            Audit.Write(ambientMessage);
            blockedGame=true;
            if(!auto && cfg.ResumeScreen && !exit && !run.Stop.IsCancellationRequested && retries<5)
                resumeAt=Environment.TickCount64+(++retries)*3000;
            else Toast("Проверьте живую подсветку");
        }
        finally
        {
            ambient=null;
            run.Stop.Dispose();
            if(exit)Close();
            else if(page==4||page==8)Go(page);
        }
    }
    void StopAmbient()
    {
        if(ambient==null)return;
        RememberScreen(false);
        blockedGame=true;
        ambient.Status="Возвращаем подсветку…";
        ambient.Stop.Cancel();
    }
    void AmbientTick()
    {
        if(exit||ambient is {Automatic:false})return;
        if(resumeAt!=0&&ambient==null)
        {
            if(!cfg.ResumeScreen)resumeAt=0;
            else
            {
                if(Environment.TickCount64>=resumeAt && !applying && !syncing && !changingKeyboard && memoryReady.IsCompleted)
                {
                    resumeAt=0;
                    StartAmbient(restoring:true);
                }
                return;
            }
        }
        bool match=false;
        if(cfg.Ambient.Auto)
        {
            GetWindowThreadProcessId(GetForegroundWindow(),out var pid);
            try{using var process=Process.GetProcessById((int)pid);match=cfg.Ambient.Match(process.ProcessName);}
            catch(ArgumentException){}
            catch(InvalidOperationException){}
            catch(System.ComponentModel.Win32Exception){}
        }
        if(!match){blockedGame=false;ambient?.Stop.Cancel();}
        else if(!blockedGame&&ambient==null&&(!IsVisible||page!=4))StartAmbient(true);
    }
}

