using System.Management;
using System.Net.NetworkInformation;
using System.Windows.Controls.Primitives;
using Row5=RustMeter.ProcessRow;

partial class Shell
{
    readonly List<TextBlock> cores=[];
    UIElement CorePanel(){
        cores.Clear();
        var panel=new UniformGrid{Columns=4};
        for(int i=0;i<Math.Min(32,Environment.ProcessorCount);i++){
            var t=T($"CPU {i}    —",13);cores.Add(t);
            panel.Children.Add(new Border{Child=t,BorderBrush=Line,BorderThickness=new(1),CornerRadius=new(8),Padding=new(10,4,10,4),Margin=new(3)});
        }
        return panel;
    }
    unsafe void UpdateCores(RustMeter.Sample v){
        for(int i=0;i<cores.Count;i++)cores[i].Text=$"CPU {i}    {Percent(v.Cores[i])}";
    }
    static string Extra(RustMeter.Sample v){
        var info=new List<string>();
        if(v.Mhz>0)info.Add($"CPU {v.Mhz:N0} МГц");
        if(v.Cache>0)info.Add($"Кэш ОС {v.Cache/1073741824d:F1} ГиБ");
        if(v.Fan>=0)info.Add($"Вентилятор GPU {v.Fan}%");
        if(v.MemClock>0)info.Add($"VRAM {v.MemClock} МГц");
        info.Add($"Диски   ↓ {IoRate(v.DiskRead)}   ↑ {IoRate(v.DiskWrite)}");
        return string.Join("    ·    ",info);
    }
    static string Sensors(){
        var lines=new List<string>();
        void Query(string ns,string query,Func<ManagementObject,string> read){
            try{
                using var q=new ManagementObjectSearcher(ns,query);
                q.Options.Timeout=TimeSpan.FromSeconds(4);
                using var list=q.Get();
                foreach(ManagementObject x in list){using(x){var v=read(x);if(!string.IsNullOrEmpty(v))lines.Add(v);}}
            }catch(ManagementException){}catch(UnauthorizedAccessException){}catch(COMException){}
        }
        Query(@"root\Microsoft\Windows\Storage","SELECT * FROM MSFT_PhysicalDisk",x=>$"{x["FriendlyName"]}  ·  Состояние {x["HealthStatus"] switch{(ushort)0=>"в норме",(ushort)1=>"предупреждение",(ushort)2=>"ошибка",_=>"неизвестно"}}");
        Query(@"root\Microsoft\Windows\Storage","SELECT * FROM MSFT_StorageReliabilityCounter",x=>$"Диск {x["DeviceId"]}   ·   {x["Temperature"]??"—"} °C   ·   Износ {x["Wear"]??"—"}%");
        foreach(var provider in new[]{"LibreHardwareMonitor","OpenHardwareMonitor"})
            Query(@"root\"+provider,"SELECT * FROM Sensor WHERE SensorType='Temperature' OR SensorType='Power' OR SensorType='Fan'",x=>{
                var unit=x["SensorType"] switch{"Temperature"=>"°C","Power"=>"Вт",_=>"об/мин"};
                return x["Value"]==null?"":$"{x["Name"]}    {x["Value"]:F1} {unit}";});
        return string.Join("\n",lines.Append("Температура CPU, питание и обороты доступны при наличии датчиков WMI. SMART зависит от драйвера накопителя."));
    }
    void HardwareDetails(){
        Group("Датчики и состояние накопителей",()=>{
            var result=T("Нажмите «Считать», чтобы запросить показания.",13,Gray);
            Button read=null;
            read=B("Считать",async()=>{read.IsEnabled=false;try{result.Text=await Task.Run(Sensors);}catch{result.Text="Датчики недоступны";}finally{read.IsEnabled=true;}});
            Add(read);Add(result);
        });
    }
    internal record Point5(long Time,double Cpu,double Ram,int Gpu,int Temp,double Down,double Up);
    readonly List<Point5> log5=[];
    readonly DispatcherTimer historyClock=new(){Interval=TimeSpan.FromSeconds(30)};
    string HistoryFile=>Path.Combine(Settings.Dir,"usage-v5.jsonl");
    long lastRecord;
    bool logging;
    void Track(RustMeter.Sample v){
        long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if(v.Cpu<0||now-lastRecord<28||v.Total==0)return;
        lastRecord=now;
        var point=new Point5(now,v.Cpu,100d*(v.Total-v.Available)/v.Total,v.Gpu,v.Temperature,v.Down,v.Up);
        log5.Add(point);log5.RemoveAll(x=>x.Time<now-604800);
        if(!cfg.LogUsage)return;
        try{
            Directory.CreateDirectory(Settings.Dir);
            if(new FileInfo(HistoryFile) is {Exists:true,Length:>4000000}||now%3600<30)
                File.WriteAllLines(HistoryFile,log5.Select(p=>JsonSerializer.Serialize(p)));
            else File.AppendAllText(HistoryFile,JsonSerializer.Serialize(point)+"\n");
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    void StartHistory(){
        try{
            if(new FileInfo(HistoryFile) is {Exists:true,Length:<6000000})
                foreach(string line in File.ReadLines(HistoryFile)){
                    try{var p=JsonSerializer.Deserialize<Point5>(line);if(p!=null&&p.Time>DateTimeOffset.UtcNow.ToUnixTimeSeconds()-604800)log5.Add(p);}catch(JsonException){}
                }
        }catch(IOException){}catch(UnauthorizedAccessException){}
        historyClock.Tick+=async(_,_)=>{
            if(logging||gaming||!cfg.LogUsage)return;
            logging=true;
            try{var v=await Task.Run(()=>RustMeter.Read(true,false,true));Track(v.data);}catch{}finally{logging=false;}
        };
        if(cfg.LogUsage)historyClock.Start();
    }
    readonly Dictionary<(uint,ulong),(ulong bytes,long time)> initialMemory=[];

    async Task ProbeNetwork(TextBlock label,Button button){
        button.IsEnabled=false;label.Text="Проверяем соединение…";
        try{
            var gateway=NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up)
                .SelectMany(n=>n.GetIPProperties().GatewayAddresses).Select(g=>g.Address)
                .FirstOrDefault(a=>a.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork);
            if(gateway==null){label.Text="Нет локального шлюза";return;}
            using var ping=new Ping();
            var ms=new List<long>();
            for(int i=0;i<5;i++){
                var reply=await ping.SendPingAsync(gateway,800);
                if(reply.Status==IPStatus.Success)ms.Add(reply.RoundtripTime);
                await Task.Delay(150);
            }
            label.Text=ms.Count==0?"Шлюз не ответил на ICMP":$"До роутера  ·  {ms.Average():F1} мс  ·  Потери {(5-ms.Count)*20}%";
        }catch{label.Text="Проверка сети недоступна";}finally{button.IsEnabled=true;}
    }
    [StructLayout(LayoutKind.Sequential)]struct IdleInfo{internal uint Size,Tick;}
    [DllImport("user32.dll")]static extern bool GetLastInputInfo(ref IdleInfo info);
    void Insights(){
        var desc=T("Два замера нагрузки…",13,Gray);
        var peak=T("",13,Gray);
        Add(Caption("Что нагружает ПК"));
        Add(desc);Add(peak);
        var button=B("Открыть процессы",()=>{hub=1;Go(6);});
        var network=T("5 запросов к локальному роутеру",13,Gray);
        Button ping=null;ping=B("Проверить сеть",async()=>await ProbeNetwork(network,ping));Add(Bar(button,ping,network));
        var range=Pick(["За час","За сутки","За неделю"],148);
        var enabled=new CheckBox{Content="Сохранять историю на ПК",IsChecked=cfg.LogUsage,Margin=new(8,10,8,0)};
        enabled.Click+=(_,_)=>{cfg.LogUsage=enabled.IsChecked==true;cfg.Save();historyClock.IsEnabled=cfg.LogUsage;};
        var summary=T("",13,Gray);
        var chart=new Canvas{Height=104,Background=Card,ClipToBounds=true};
        void History(){
            var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();int span=new[]{3600,86400,604800}[Math.Max(0,range.SelectedIndex)];
            var list=log5.Where(x=>x.Time>=now-span).ToArray();
            chart.Children.Clear();
            if(list.Length==0){summary.Text="Пока нет показаний. История пополняется раз в 30 секунд.";return;}
            string Stats(string name,Func<Point5,double> metric){
                var data=list.Select(metric).Where(v=>v>=0).ToArray();
                return data.Length==0?"":$"{name}  {data.Average():F0}% / {data.Max():F0}%";
            }
            summary.Text=$"Среднее / пик     {Stats("CPU",p=>p.Cpu)}     {Stats("RAM",p=>p.Ram)}     {Stats("GPU",p=>p.Gpu)}   ·   {list.Length} замеров";
            var start=list[0].Time;long duration=Math.Max(30,list[^1].Time-start);
            var series=list.GroupBy(p=>(p.Time-start)*350/duration).Select(g=>g.MaxBy(p=>p.Cpu)).ToArray();
            void Line5(Func<Point5,double> value,Brush brush){
                var line=new System.Windows.Shapes.Polyline{Stroke=brush,StrokeThickness=2};
                foreach(var p in series)if(value(p)>=0)line.Points.Add(new Point(5+(p.Time-start)*Math.Max(1,chart.ActualWidth-10)/duration,98-.9*value(p)));
                chart.Children.Add(line);
            }
            Line5(p=>p.Cpu,White);Line5(p=>p.Ram,Gray);Line5(p=>p.Gpu,Peach);
        }
        range.SelectionChanged+=(_,_)=>History();chart.SizeChanged+=(_,_)=>History();
        Add(Caption("История нагрузки"));Add(Bar(range,enabled,B("Очистить",()=>{
            if(MessageBox.Show("Удалить локальную историю нагрузки?","BRENIDO",MessageBoxButton.YesNo)==MessageBoxResult.Yes){
                if(File.Exists(HistoryFile))File.Delete(HistoryFile);log5.Clear();History();}
        })));Add(summary);Add(chart);Add(T("CPU — белый, RAM — серый, GPU — персиковый. Без фоновой записи остаются замеры открытых вкладок.",12,Gray));
        int id=generation;long due=0;bool pending=false;
        async void Tick(){
            if(pending||!IsVisible||WindowState==WindowState.Minimized||id!=generation||Environment.TickCount64<due)return;
            monitoring=true;pending=true;due=Environment.TickCount64+2500;
            try{
                var (v,rows)=await Task.Run(()=>RustMeter.Read(true,true));
                if(id!=generation)return;
                Track(v);History();
                var msg=new List<string>();var now=Environment.TickCount64;
                var input=new IdleInfo{Size=8};
                if(GetLastInputInfo(ref input)&&unchecked((uint)now-input.Tick)>60000&&v.Cpu>20)
                    msg.Add("Загрузка CPU в простое выше 20%. Проверьте фоновые задачи.");
                if(v.Temperature>0&&log5.TakeLast(10).Any(x=>x.Temp>0&&v.Temperature-x.Temp>=12))
                    msg.Add("Температура видеокарты выросла минимум на 12 °C.");
                foreach(var p in rows){
                    var k=(p.Pid,p.Born);
                    if(!initialMemory.TryGetValue(k,out var a))initialMemory[k]=(p.Memory,now);
                    else if(now-a.time>=60000&&p.Memory>a.bytes+256*1048576UL&&p.Memory>a.bytes*1.25)
                        msg.Add($"{p.Name}   +{MiB(p.Memory-a.bytes)} МиБ за {(now-a.time)/60000} мин. Проверьте рост памяти.");
                }
                foreach(var k in initialMemory.Keys.Where(k=>!rows.Any(p=>p.Pid==k.Item1&&p.Born==k.Item2)).ToArray())initialMemory.Remove(k);
                if(v.Temperature>=85)msg.Insert(0,$"Видеокарта нагрелась до {v.Temperature} °C");
                string Lead(int col,string label,Func<double,string> format){
                    var p=rows.MaxBy(p=>ProcessView.Value(p,col));if(p==null||ProcessView.Value(p,col)<=0)return "";
                    return $"{label}    {p.Name}  ·  {format(ProcessView.Value(p,col))}";
                }
                desc.Text=string.Join("\n",new[]{Lead(1,"CPU",Percent),Lead(2,"RAM",x=>MiB(x)+" МиБ"),Lead(3,"GPU",Percent),Lead(5,"Ввод-вывод",IoRate)}.Where(s=>s!=""));
                peak.Text=string.Join("\n",msg.Take(3));
            }catch(Exception e){desc.Text=e.Message;}finally{pending=false;}
        }
        meters.Add(Tick);pulse.Start();Tick();
    }
}
