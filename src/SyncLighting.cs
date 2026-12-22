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
        async void Run(bool undo)
        {
            if(syncing || changingKeyboard || applying)return;
            if(!undo && !Valid(hex.Text)){Status("Введите цвет #RRGGBB",true);return;}
            string value=hex.Text;
            var raw=undo?Colors.Black:(Color)ColorConverter.ConvertFromString(value);
            int percent=(int)Math.Round(level.Value);
            var scaled=SyncLighting.Scale(raw,percent);
            var strip=effect.Output(scaled,percent);
            RememberScreen(false);
            initialLamps??=[..cfg.LampScenes];
            syncing=true;
            System.Windows.Input.Keyboard.ClearFocus();
            body.IsHitTestVisible=false;nav.IsHitTestVisible=false;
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
                if(!undo){cfg.Hex=value;cfg.Level=percent;cfg.Save();}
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
                var mouse=Step("HATOR",()=>SyncLighting.Mouse(undo?"restore":scaled.ToString()[3..],s=>Pulsar.Indicator(s),()=>Task.Delay(1000)));
                await Step("Вентиляторы и водоблок",()=>{
                    if(undo)return Task.FromResult(headers.Restore([])?"Команда возврата выполнена":"Профиль GCC изменён");
                    headers.Apply(SyncLighting.Headers(scaled).ToDictionary(x=>x.Key,_=>strip));
                    return Task.FromResult($"ARGB 1 + 2 + 3 · отправлен #{scaled.ToString()[3..]}");
                });
                if(SyncLighting.Success(syncLog["Вентиляторы и водоблок"]))RememberBoard(effect);
                var keys=SetKeys(scaled,undo,strip);
                await Step("KD68B",()=>keys);
                await Step("DDR5",()=>ram.Apply(undo?null:SyncLighting.Memory(scaled),strip));
                if(SyncLighting.Success(syncLog["DDR5"]))RememberMemory(undo?null:SyncLighting.Memory(scaled),strip);
                if(!mouse.IsCompleted) Status("Подвигайте мышь для подключения");
                await mouse;
                await Task.WhenAll(lampTasks);
                var failed=syncLog.Where(x=>!SyncLighting.Success(x.Value)).Select(x=>x.Key).ToArray();
                if(failed.Length>0) Status("Проверьте "+string.Join(", ",failed)+" · см. подробности",true);
                else Status(undo?"Исходные цвета восстановлены":"Цвет применён");
            }
            catch(Exception e){Status("Ошибка · см. подробности",true);syncLog["BraBor"]=e.Message;RefreshStatus();}
            finally {syncing=false;body.IsHitTestVisible=true;nav.IsHitTestVisible=true;}
        }
        effect.Apply=()=>Run(false);
        effect.Changed=()=>summary.Visibility=Visibility.Collapsed;
        hex.TextChanged+=(_,_)=>effect.Changed();
        level.ValueChanged+=(_,_)=>effect.Changed();
        var apply=B("Применить ко всем",()=>Run(false),true);
        apply.ToolTip="Корпус, водоблок, память, клавиатура и индикатор HATOR, подключённые лампы. Цвет индикатора сохраняется в мыши.";
        var actions=Bar(apply,B("Вернуть",()=>Run(true)),summary);
        actions.Margin=new(0,2,0,18);
        Add(actions);
    }
}
