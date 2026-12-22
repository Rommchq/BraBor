partial class Shell
{
    void RememberBoard(EffectSelection effect)
    {
        cfg.BoardColors=headers.Snapshot();
        cfg.Effect=effect.Mode;cfg.Speed=effect.Speed;
        cfg.Save();
    }
    void RememberMemory(Dictionary<int,uint> target,Strip style=null)
    {
        if(target==null){cfg.MemoryColors.Clear();cfg.MemoryEffects.Clear();}
        else foreach(var (index,value) in target){cfg.MemoryColors[index]=value;cfg.MemoryEffects[index]=style??new Strip(value);}
        cfg.Save();
    }
    readonly CancellationTokenSource lifetime=new();
    async void ResumeLights()
    {
        kd.Failed=error=>Dispatcher.InvokeAsync(()=>{Audit.Write("KD68B "+error);Toast("Клавиатура отключена");});
        if(!cfg.RestoreLights)return;
        headers.Failed=error=>Dispatcher.InvokeAsync(()=>{Audit.Write("ARGB "+error);Toast("Подсветка корпуса остановлена");});
        ResumeKeys();
        memoryReady=ResumeMemory();
        if(cfg.ResumeScreen)resumeAt=Environment.TickCount64+1400;
        var desired=new Dictionary<int,Strip>(cfg.BoardColors);
        if(desired.Count==0)return;
        var version=headers.Revision;
        var token=lifetime.Token;
        try
        {
            // At logon GCC can finish initializing after the shell. Never overwrite a manual change.
            bool settled=false;
            foreach(var delay in new[]{0,2000,5000,9000})
            {
                await Task.Delay(delay,token);
                if(ambient!=null||syncing||applying||!cfg.RestoreLights||headers.Revision!=version)return;
                try
                {
                    version=await Task.Run(()=>headers.Apply(desired,expected:version,initialize:settled),token);
                    Audit.Write("RGB запуск · ARGB "+string.Join(",",desired.Select(x=>$"{x.Key+1} {x.Value.Color} режим {x.Value.Mode}")));
                    if(settled||!Environment.GetCommandLineArgs().Contains("--tray"))return;
                    settled=true;
                    await Task.Delay(TimeSpan.FromSeconds(13),token);
                }
                catch(Exception e) when(e is IOException or InvalidOperationException or UnauthorizedAccessException)
                {Audit.Write("RGB запуск · "+e.Message);}
            }
        }
        catch(OperationCanceledException){}
        catch(Exception e){Audit.Write("RGB запуск · "+e.Message);}
    }
}
