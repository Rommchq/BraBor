static class RustMeter
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct Sample
    {
        internal double Cpu;
        internal ulong Total,Available;
        internal double Down,Up;
        internal int Gpu,Temperature,Watts,Clock;
        internal ulong Used,Vram;
        internal int Count,Active;
        internal ulong Uptime;
    }
    [StructLayout(LayoutKind.Sequential)]
    unsafe struct Entry
    {
        internal uint Id;
        internal float Cpu;
        internal ulong WorkingSet;
        internal fixed char Image[260];
    }
    internal record ProcessRow(string Name,uint Pid,double Cpu,ulong Memory);
    [DllImport("brenido_metrics.dll",CallingConvention=CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    static extern unsafe int sample_metrics(out Sample result,Entry* buffer,nuint length,int full);
    [DllImport("brenido_metrics.dll",CallingConvention=CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    internal static extern void pause_metrics();
    static readonly Lazy<Entry[]> buffer=new(()=>new Entry[2048]);
    static readonly object gate=new();
    internal static unsafe (Sample data,ProcessRow[] rows) Read(bool full,bool tasks)
    {
        lock(gate){
            Entry empty=default;
            fixed(Entry* buf=tasks?buffer.Value:null){
                if(sample_metrics(out var data,tasks?buf:&empty,tasks?2048u:0u,full?1:0)!=1)throw new IOException();
                var result=new ProcessRow[data.Active];
                for(int i=0;i<result.Length;i++){
                    var row=buf+i;
                    result[i]=new(new string(row->Image,0,260).TrimEnd('\0'),row->Id,row->Cpu,row->WorkingSet);
                }
                return(data,result);
            }
        }
    }
}

partial class Shell
{
    bool monitoring;
    void StopMetrics()
    {
        if(!monitoring)return;
        monitoring=false;
        _=Task.Run(()=>{try{RustMeter.pause_metrics();}catch(DllNotFoundException){}});
    }
    void Overview()
    {
        var hero=new StackPanel();
        var name=T("Подсветка",20);name.FontWeight=FontWeights.SemiBold;

        var hint=T($"{EffectsName(cfg.Effect)}   ·   {cfg.Hex}   ·   {cfg.Level}%",14,Paint("#C3C5CA"));
        hero.Children.Add(name);
        hero.Children.Add(Bar(B("Настроить цвет",()=>Go(4),true),B("Устройства",()=>Go(0))));
        var color=Valid(cfg.Hex)?(Color)ColorConverter.ConvertFromString(cfg.Hex):Color.FromRgb(64,244,204);
        hero.Children.Insert(1,Bar(new Border{Width=10,Height=10,CornerRadius=new(5),Margin=new(0,0,9,0),
            Background=new SolidColorBrush(color)},hint));
        // One frozen geometry per contour. No animation timer on the dashboard.
        var banner=new Grid{ClipToBounds=true};
        var art=new Canvas{Width=300,Height=106,IsHitTestVisible=false};
        for(int i=0;i<17;i++)
        {
            double y=22+i*4;
            var curve=new StreamGeometry();
            using(var g=curve.Open())
            {
                g.BeginFigure(new Point(0,y),false,false);
                g.BezierTo(new Point(80,115-i*5),new Point(95,5+i*5),new Point(150,53),true,true);
                g.BezierTo(new Point(218,123-i*6),new Point(233,-26+i*7),new Point(300,y),true,true);
            }
            curve.Freeze();
            art.Children.Add(new System.Windows.Shapes.Path{Data=curve,StrokeThickness=1.5,
                Stroke=new LinearGradientBrush(new GradientStopCollection{
                    new(Colors.Transparent,0),new(Color.FromRgb(181,185,193),.38),
                    new(Color.FromRgb(244,245,247),.77),new(Colors.Transparent,1)},0),Opacity=.38+i*.035});
        }
        var preview=new Viewbox{Child=art,MaxWidth=340,HorizontalAlignment=HorizontalAlignment.Right};
        banner.SizeChanged+=(_,_)=>preview.Width=Math.Min(340,Math.Max(0,banner.ActualWidth-310));
        banner.Children.Add(preview);
        banner.Children.Add(hero);
        Add(new Border{Child=banner,BorderThickness=new(1),BorderBrush=Paint("#41444B"),CornerRadius=new(18),Padding=new(20,12,16,14),Margin=new(0,0,0,14),
            Background=new LinearGradientBrush(new GradientStopCollection{new(Color.FromRgb(32,34,38),0),new(Color.FromRgb(39,41,45),.48),new(Color.FromRgb(53,56,62),1)},0)});
        var batteries=new System.Windows.Controls.Primitives.UniformGrid{Columns=2};
        Add(batteries);
        Add(Toolbar("Сейчас",B("Микшер",ShowTray,true),B("Монитор",()=>Go(3)),B("Система",()=>Go(6))));
        Metrics(false);
        if(!cfg.Welcomed)Add(Row("Первый запуск","Посмотрите, какие устройства обнаружены.",Bar(B("Проверить",()=>Go(0)),B("Готово",()=>{cfg.Welcomed=true;cfg.Save();Go(5);}))));
        string last=null;
        void UpdateCells(){
            var cells=LiveCells(VisibleCells()).Take(4).ToArray();
            string key=string.Join("|",cells.Select(b=>b.Name+Number(b)+b.Charging));
            if(key==last)return;
            last=key;batteries.Children.Clear();
            foreach(var b in cells){
                var card=ChargeCard(b,true);card.Margin=new(0,0,8,10);batteries.Children.Add(card);
            }
        }
        UpdateCells();meters.Add(UpdateCells);pulse.Start();
    }
    static string Rate(double n)=>n<0?"—":n>=125000?$"{n*.000008:F1} Мбит/с":$"{n*.008:F0} Кбит/с";
    void Metrics(bool full)
    {
        int id=generation;
        var cards=new System.Windows.Controls.Primitives.UniformGrid{Columns=2,Margin=new(0,0,0,4)};
        Action<double,string,string> Chart(string title,Brush color,bool relative=false){
            var box=new StackPanel();
            var value=T("—",20,color);value.FontWeight=FontWeights.SemiBold;
            var detail=T("",12,Gray);var caption=T(title,13);
            var chart=new System.Windows.Shapes.Polyline{Stroke=color,StrokeThickness=1.8,Height=40,Margin=new(0,7,0,0),StrokeLineJoin=PenLineJoin.Round};
            var data=new Queue<double>();
            var area=new System.Windows.Shapes.Polygon{Height=40,Margin=new(0,7,0,0),Opacity=.16,Fill=new LinearGradientBrush(((SolidColorBrush)color).Color,Colors.Transparent,90)};
            var plot=new Grid{ClipToBounds=true};
            plot.Children.Add(area);plot.Children.Add(chart);
            box.Children.Add(caption);box.Children.Add(value);box.Children.Add(detail);
            if(full)box.Children.Add(plot);
            cards.Children.Add(new Border{Background=Card,CornerRadius=new(14),Child=box,Padding=new(16,10,16,12),Margin=new(0,0,8,8)});
            return (n,v,s)=>{
                value.Text=v;detail.Text=s;
                if(!full||n<0)return;
                data.Enqueue(n);if(data.Count>60)data.Dequeue();
                double max=relative?Math.Max(1,data.Max()):100;
                double width=Math.Max(0,box.ActualWidth-4);
                chart.Points=new PointCollection(data.Select((x,i)=>new Point(i*width/Math.Max(1,data.Count-1),38-36*x/max)));
                if(data.Count>1)area.Points=new PointCollection(chart.Points.Append(new Point(width,40)).Append(new Point(0,40)));
            };
        }
        var cpu=Chart("Процессор",Mint);var ram=Chart("Оперативная память",Paint("#B2B7C0"));
        var net=full?Chart("Сеть",Paint("#A6B0BC"),true):null;
        var gpu=full?Chart("Видеокарта NVIDIA",Peach):null;
        Add(cards);
        var summary=T("Получение показаний…",12,Gray);
        var processes=new StackPanel();
        var filter=Box("",170);filter.ToolTip="Название процесса или PID";
        var sort=new ComboBox{ItemsSource=new[]{"По CPU","По памяти","По имени"},SelectedIndex=0,Width=130,Padding=new(6)};
        var rows=Array.Empty<RustMeter.ProcessRow>();
        var caption=T("Процессы",14);
        var table=new StackPanel();
        var disclosure=Disclosure("Процессы",processes);disclosure.Header=caption;
        void List(){
            var selected=rows.Where(x=>x.Name.Contains(filter.Text,StringComparison.OrdinalIgnoreCase)||x.Pid.ToString().Contains(filter.Text));
            var ordered=sort.SelectedIndex switch{1=>selected.OrderByDescending(x=>x.Memory),2=>selected.OrderBy(x=>x.Name),_=>selected.OrderByDescending(x=>x.Cpu)};
            var visible=ordered.Take(30).ToArray();
            for(int i=0;i<visible.Length;i++){
                var item=visible[i];
                if(i==table.Children.Count){
                    var line=new DockPanel{Margin=new(0,2,0,2)};
                    foreach(int width in new[]{96,72,65,0}){
                        var t=T("",13,width==0?White:Gray);
                        if(width!=0){t.Width=width;t.TextAlignment=TextAlignment.Right;DockPanel.SetDock(t,Dock.Right);}
                        t.TextWrapping=TextWrapping.NoWrap;t.TextTrimming=TextTrimming.CharacterEllipsis;
                        line.Children.Add(t);
                    }
                    table.Children.Add(line);
                }
                var lineItems=((DockPanel)table.Children[i]).Children;
                ((TextBlock)lineItems[0]).Text=item.Memory==0?"—":$"{item.Memory/1048576d:N0} МиБ";
                ((TextBlock)lineItems[1]).Text=item.Cpu<0?"—":$"{item.Cpu:F1}%";
                ((TextBlock)lineItems[2]).Text=item.Pid.ToString();
                ((TextBlock)lineItems[3]).Text=item.Name;
            }
            if(table.Children.Count>visible.Length)table.Children.RemoveRange(visible.Length,table.Children.Count-visible.Length);
        }
        long next=0,taskNext=0;bool pending=false;
        if(full){
            Add(summary);
            processes.Children.Add(Bar(T("Поиск  "),filter,sort));
            processes.Children.Add(T("До 30 строк  ·  имя, PID, CPU, рабочая память",12,Gray));
            processes.Children.Add(table);Add(disclosure);
            filter.TextChanged+=(_,_)=>List();sort.SelectionChanged+=(_,_)=>List();
            disclosure.Expanded+=(_,_)=>{next=taskNext=0;Tick();};
            Group("Диски",()=>{
                foreach(var d in DriveInfo.GetDrives().Where(d=>d.DriveType==DriveType.Fixed&&d.IsReady)){
                    try{Add(Row(d.Name,$"Свободно {d.AvailableFreeSpace/1073741824d:F0} из {d.TotalSize/1073741824d:F0} ГиБ · {d.DriveFormat}"));}catch(IOException){}
                }
            });
        }
        string Pct(double x)=>x<0?"—":$"{x:F0}%";
        async void Tick(){
            var now=Environment.TickCount64;
            if(id!=generation||now<next||pending||!IsVisible||WindowState==WindowState.Minimized)return;
            monitoring=pending=true;next=now+(full?950:1900);
            bool tasks=full&&disclosure.IsExpanded&&now>=taskNext;
            if(tasks)taskNext=now+1900;
            try{
                var (v,items)=await Task.Run(()=>RustMeter.Read(full,tasks));
                if(generation!=id)return;
                cpu(v.Cpu,Pct(v.Cpu),Environment.ProcessorCount+" логических процессоров");
                double load=v.Total==0?-1:100d*(v.Total-v.Available)/v.Total;
                ram(load,Pct(load),v.Total==0?"Нет данных":$"{(v.Total-v.Available)/1073741824d:F1} из {v.Total/1073741824d:F1} ГиБ");
                if(!full)return;
                net(v.Down+v.Up,"↓ "+Rate(v.Down),"Отправка  ↑ "+Rate(v.Up));
                var info=new List<string>();
                if(v.Temperature>=0)info.Add(v.Temperature+" °C");
                if(v.Clock>=0)info.Add(v.Clock+" МГц");
                if(v.Watts>=0)info.Add(v.Watts+" Вт");
                if(v.Vram>0)info.Add($"{v.Used/1073741824d:F1} / {v.Vram/1073741824d:F1} ГиБ");
                gpu(v.Gpu,Pct(v.Gpu),info.Count==0?"Нет данных NVML":string.Join("  ·  ",info));
                var up=TimeSpan.FromMilliseconds(v.Uptime);
                summary.Text=$"В работе {up.Days} д {up.Hours} ч {up.Minutes} мин     ·     История до 60 секунд";
                if(tasks){rows=items;caption.Text=$"Процессы   ·   {v.Count}";List();}
            }catch(Exception e){summary.Text="Показания недоступны · "+e.Message;}
            finally{pending=false;}
        }
        Tick();meters.Add(Tick);pulse.Start();
    }
}
