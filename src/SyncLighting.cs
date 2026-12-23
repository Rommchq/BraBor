static class SyncLighting
{
    internal static bool Success(string result)=>result.StartsWith("Цвет перечитан · #") ||
        result.StartsWith("ARGB 1 + 2 + 3 · отправлен #") || result is
        "KD68B · USB" or "Профиль клавиатуры" or "Команда возврата выполнена" or
        "Raingel · RGB" or "Память подтверждена" or "Память восстановлена" or "Нет активного цвета";
    internal static Color Scale(Color input,int percent)
    {
        if(percent is <0 or >100)throw new ArgumentOutOfRangeException(nameof(percent));
        byte Channel(byte n)=>(byte)Math.Round(n*percent/100d);
        return Color.FromRgb(Channel(input.R),Channel(input.G),Channel(input.B));
    }
    internal static Dictionary<int,Color> Headers(Color c)=>new(){[0]=c,[1]=c,[2]=c};
    internal static Dictionary<int,uint> Memory(Color c)=>new(){[0]=NativeRam.Pack(c),[1]=NativeRam.Pack(c)};
    internal static async Task<string> Mouse(string command, Func<string,Battery> send,Func<Task> wait,int attempts=16)
    {
        for(int i=1;i<=attempts;i++)
        {
            var b=send(command);
            if(b==null)return "Приёмник отключён";
            // This status is returned only before a write. Never repeat an uncertain EEPROM operation.
            if(b.Status!="Нет подтверждения связи")return b.Status;
            if(i<attempts)await wait();
        }
        return "Нет связи. Подвигайте мышь и повторите";
    }

}

partial class Shell
{
    bool syncing;
    string lastMouseColor;
    readonly Dictionary<string,string> syncLog=new();
    TextBlock syncInfo;
    Strip[] initialLamps;
    void SyncControls(TextBox hex,Slider level,EffectSelection effect)
    {
        syncInfo=T("",13,Gray);
        var summary=T("",14,Mint);
        summary.Visibility=Visibility.Collapsed;
        void Status(string text,bool error=false)
        {
            summary.Text=text;
            summary.Foreground=error?Paint("#FFB570"):Mint;
            summary.Visibility=Visibility.Visible;
        }
        void RefreshStatus()
        {
            syncInfo.Text=string.Join("\n",syncLog.Select(x=>x.Key+"    "+x.Value));
        }
        RefreshStatus();
        int scope=generation;
        bool? pending=null;
        var debounce=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(180)};
        void Queue(bool undo){
            pending=undo;debounce.Stop();debounce.Start();
        }
        debounce.Tick+=(_,_)=>{
            if(exit||scope!=generation){debounce.Stop();return;}
            if(syncing||changingKeyboard||body.IsMouseCaptureWithin)return;
            debounce.Stop();
            if(pending is bool undo){pending=null;Run(undo);}
        };
        async void Run(bool undo)
        {
            if(syncing || changingKeyboard)return;
            if(!undo && !Valid(hex.Text)){Status("Введите цвет #RRGGBB",true);return;}
            string value=hex.Text;
            var raw=undo?Colors.Black:(Color)ColorConverter.ConvertFromString(value);
            int percent=(int)Math.Round(level.Value);
            var scaled=SyncLighting.Scale(raw,percent);
            var strip=effect.Output(scaled,percent);
            var choice=new EffectSelection{Mode=effect.Mode,Speed=effect.Speed,Period=effect.Period,Floor=effect.Floor,Curve=effect.Curve};
            initialLamps??=[..cfg.LampScenes];
            syncing=true;

            Status("Применяем…");
            syncLog.Clear();
            async Task Step(string name,Func<Task<string>> job)
            {
                syncLog[name]=name=="HATOR"?"Подвигайте мышь · ожидание до 15 с":"Выполняется…";
                RefreshStatus();
                try{syncLog[name]=await Task.Run(job);}
                catch(Exception e){syncLog[name]="Ошибка · "+e.Message;}
                RefreshStatus();
                Audit.Write("RGB "+name+" "+syncLog[name]);
            }
            try
            {
                await memoryReady;
                if(!undo){
                    cfg.Hex=value;cfg.Level=percent;cfg.Effect=choice.Mode;cfg.Speed=choice.Speed;
                    cfg.PeriodMs=choice.Period;cfg.Floor=choice.Floor;cfg.Curve=choice.Curve;cfg.Save();
                }
                Audit.Write($"Пресет режим {strip.Mode}, скорость {strip.Speed}, #{scaled.ToString()[3..]}");
                var lampTasks=new List<Task>();
                for(int i=0;i<2;i++)
                {
                    int id=i;
                    if(room[id]?.Enabled!=true)continue;
                    var style=undo?initialLamps[id]:strip;
                    if(style==null)continue;
                    cfg.LampScenes[id]=style;
                    lampTasks.Add(Step(lampNames[id],()=>room[id].Apply(style)));
                }
                cfg.Save();
                bool Found(string code)=>physical.Any(i=>i.Interface==code)||inventory.Any(s=>s.Contains(code,StringComparison.OrdinalIgnoreCase));
                string mouseColor=undo?"restore":scaled.ToString()[3..];
                var mouse=!Found("379A&PID_3901")||(!undo&&lastMouseColor==mouseColor)?Task.CompletedTask:
                    Step("HATOR",()=>SyncLighting.Mouse(mouseColor,PulsarColor,()=>Task.Delay(300),2));
                Battery PulsarColor(string rgb)=>Pulsar.Indicator(rgb);
                if(Found("048D&PID_5711")){
                await Step("Вентиляторы и водоблок",()=>{
                    if(undo)return Task.FromResult(headers.Restore([])?"Команда возврата выполнена":"Профиль GCC изменён");
                    headers.Apply(SyncLighting.Headers(scaled).ToDictionary(x=>x.Key,_=>strip));
                    return Task.FromResult($"ARGB 1 + 2 + 3 · отправлен #{scaled.ToString()[3..]}");
                });
                if(SyncLighting.Success(syncLog["Вентиляторы и водоблок"]))RememberBoard(choice);
                }
                if(Found("0416&PID_C345")){
                var keys=SetKeys(scaled,undo,strip);
                await Step("KD68B",()=>keys);
                }
                if(MemoryDetected){
                await Step("DDR5",()=>ram.Apply(undo?null:SyncLighting.Memory(scaled),strip));
                if(SyncLighting.Success(syncLog["DDR5"]))RememberMemory(undo?null:SyncLighting.Memory(scaled),strip);
                }
                if(!mouse.IsCompleted) Status("Подвигайте мышь для подключения");
                await mouse;
                if(syncLog.TryGetValue("HATOR",out var hator))lastMouseColor=SyncLighting.Success(hator)&&!undo?mouseColor:null;
                await Task.WhenAll(lampTasks);
                var failed=syncLog.Where(x=>!SyncLighting.Success(x.Value)).Select(x=>x.Key).ToArray();
                if(syncLog.Count==0)Status("Совместимые устройства не найдены. Проверьте подключения.",true);
                else if(failed.Length>0) Status("Проверьте "+string.Join(", ",failed)+" · см. подробности",true);
                else Status(undo?"Исходные цвета восстановлены":"Цвет применён");
            }
            catch(Exception e){Status("Ошибка · см. подробности",true);syncLog["Brenido"]=e.Message;RefreshStatus();}
            finally {syncing=false;if(exit)_=Dispatcher.InvokeAsync(Close);}
        }
        effect.Changed=()=>{summary.Visibility=Visibility.Collapsed;Queue(false);};
        var apply=B("Применить ко всем",()=>{lastMouseColor=null;Queue(false);},true);
        var actions=Bar(apply,B("Вернуть",()=>Queue(true)),summary);
        actions.Margin=new(0,2,0,6);
        Add(actions);
        Add(T("Изменения применяются автоматически. Цвет индикатора HATOR сохраняется в мыши после выбора.",12,Gray));
    }
}
