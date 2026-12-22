// One owner per physical output. Snapshot only the zones this session touches.
sealed class LightSession
{
    readonly object gate = new();
    readonly Dictionary<int,Strip> held = [];
    Strip original;
    HidSharp.HidStream stream;
    Timer timer;
    int frames;
    internal Action<string> Failed;
    void Stop()
    {
        timer?.Dispose();timer=null;
        stream?.Dispose();stream=null;
    }
    void Animate(object source)
    {
        lock(gate)
        {
            if(source!=stream || stream==null)return;
            try
            {
                var changes=held.Where(z=>z.Value.Mode!=1).ToDictionary();
                DirectRgb.Send(stream,changes,++frames%45==0);
                timer.Change(65,Timeout.Infinite);
            }
            catch(Exception e){Stop();Failed?.Invoke(e.Message);}
        }
    }
    void UpdateTimer()
    {
        if(held.Values.All(v=>v.Mode==1)){Stop();return;}
        stream??=DirectRgb.Device(false).Open();
        timer??=new Timer(Animate,stream,Timeout.Infinite,Timeout.Infinite);
        frames=0;timer.Change(65,Timeout.Infinite);
    }
    internal void ScreenFrame(Color[] c)
    {
        lock(gate)
        {
            stream??=DirectRgb.Device(false).Open();
            DirectRgb.Send(stream,new(){[0]=Strip.From(c[0]),[1]=Strip.From(c[1]),[2]=Strip.From(c[2])},++frames%50==0);
        }
    }
    internal void Close(){lock(gate)Stop();}
    int revision;
    bool preview;
    internal int Revision { get { lock(gate) return revision; } }
    internal Dictionary<int,Strip> Snapshot() { lock(gate) return new(held); }
    internal int Apply(Dictionary<int,Strip> changes, bool test=false,int? expected=null,bool initialize=false)
    {
        lock(gate)
        {
            if(expected.HasValue && expected!=revision)throw new OperationCanceledException();
            if(preview) throw new IOException("Дождитесь возврата или отпустите подсветку");
            if(changes.Count==0 || changes.Keys.Any(z=>z<0 || z>2)) throw new ArgumentException("Выберите разъём");
            var baseline=Strip.From(DirectRgb.Original());
            if(held.Count==0) original=baseline;
            if(original!=baseline) throw new IOException("Внешний профиль изменён. Отпустите подсветку");
            using var io=DirectRgb.Device(false).Open();

            var prior=changes.Keys.ToDictionary(z=>z,z=>held.GetValueOrDefault(z,original));
            try { DirectRgb.Send(io,changes,true); }
            catch
            {
                try { DirectRgb.Send(io,prior,true); }
                catch { foreach(var z in changes.Keys) held.TryAdd(z,original); throw new IOException("Возврат не подтверждён. Проверьте штатное ПО"); }
                throw;
            }
            foreach(var pair in changes) held[pair.Key]=pair.Value;
            UpdateTimer();
            preview=test;
            return ++revision;
        }
    }
    internal bool Restore(Dictionary<int,Strip> previous, int? expected=null)
    {
        lock(gate)
        {
            if(expected.HasValue && expected!=revision) return false;
            preview=false;
            if(held.Count==0) return true;
            if(Strip.From(DirectRgb.Original())!=original)
            {
                Stop(); held.Clear(); revision++; return false;
            }
            using var io=DirectRgb.Device(false).Open();

            DirectRgb.Send(io,held.Keys.ToDictionary(z=>z,z=>previous.GetValueOrDefault(z,original)),true);
            held.Clear();
            foreach(var pair in previous) held[pair.Key]=pair.Value;
            UpdateTimer();revision++;
            return true;
        }
    }
}

partial class Shell
{
    readonly LightSession headers=new();
    const string DirectId="B850 AORUS ELITE WIFI7 · IT5711/0003 · ARGB_V2_1";
    void DirectControls(TextBox hex,Slider level,EffectSelection effect)
    {
        var result=T("",13,Gray);
        var zones=Enumerable.Range(0,3).Select(i=>new CheckBox {
            Content=$"ARGB {i+1}"+(i==0?" · корпус":""), Foreground=White, IsChecked=true, Margin=new(4,8,18,8)
        }).ToArray();
        async void Run(string mode)
        {
            var session=headers;
            try
            {
                if(!Valid(hex.Text)) throw new IOException("Введите #RRGGBB");
                var color=(Color)ColorConverter.ConvertFromString(hex.Text);
                var factor=mode=="off"?0:level.Value/100;
                byte Scale(byte n)=>(byte)Math.Round(n*factor);
                var output=Color.FromRgb(Scale(color.R),Scale(color.G),Scale(color.B));
                var strip=effect.Output(output,(int)Math.Round(level.Value));
                var changes=Enumerable.Range(0,3).Where(i=>zones[i].IsChecked==true).ToDictionary(i=>i,_=>strip);
                var previous=session.Snapshot();
                bool test=mode=="test";
                result.Text="Проверка контроллера…";
                int version=await Task.Run(()=>session.Apply(changes,test));
                if(test)
                {
                    result.Text="Цвет отправлен · возврат через 10 секунд";
                    await Task.Delay(10000);
                    result.Text=await Task.Run(()=>session.Restore(previous,version))?"Предыдущий цвет отправлен":"Управление изменилось";
                }
                else
                {
                    cfg.Hex=hex.Text; cfg.Level=(int)Math.Round(level.Value); RememberBoard(effect);
                    result.Text=$"Отправлено {output.ToString()[3..]}";
                }
            }
            catch(Exception e){ result.Text=e.Message; }
        }
        WrapPanel Controls()=>Bar(B("Тест · 10 с",()=>Run("test")),B("Применить",()=>Run("apply"),true),B("Выключить",()=>Run("off")));
        if(inventory.Any(s=>s.Contains("048D&PID_5711")))
        {
            Add(Row("Вентиляторы и водоблок","",Controls()));
            Add(Bar(zones)); Add(result);
        }
        if(inventory.Any(s=>s.Contains("0416&PID_C345")))
            KeyboardControls(hex,level,effect);

    }
}
