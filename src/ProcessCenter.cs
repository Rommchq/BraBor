using Row5=RustMeter.ProcessRow;
using System.Security.Cryptography.X509Certificates;

static class ProcessView
{
    internal static double Value(Row5 p,int col)=>col switch{1=>p.Cpu,2=>p.Memory,3=>p.Gpu,4=>p.Video,5=>p.Io,6=>p.Tcp,7=>p.Net,_=>p.Pid};
    internal static Row5[] Descendants(Row5 root,Row5[] all)
    {
        var seen=new HashSet<uint>{root.Pid};
        var tree=new List<Row5>{root};
        for(int i=0;i<tree.Count;i++)
            foreach(var p in all.Where(x=>x.Parent==tree[i].Pid&&x.Born>=tree[i].Born))
                if(!p.Name.Equals("conhost.exe",StringComparison.OrdinalIgnoreCase)&&seen.Add(p.Pid))tree.Add(p);
        tree.Reverse();return tree.ToArray();
    }
    internal static Row5 Combine(IEnumerable<Row5> items)
    {
        var rows=items.ToArray();
        double Total(int col)=>rows.Any(x=>Value(x,col)>=0)?rows.Sum(x=>Math.Max(0,Value(x,col))):-1;
        var first=rows[0];
        return rows.Length==1?first:first with {Name=first.Name+" ("+rows.Length+")",Pid=0,Memory=(ulong)Total(2),Cpu=Math.Min(100,Total(1)),Gpu=Math.Min(100,Total(3)),Video=Total(4),Io=Total(5),Net=Total(7),Tcp=(int)Total(6)};
    }
}
partial class Shell
{
    int hub;
    readonly Dictionary<(uint,ulong),Row5> paused=[];
    readonly Dictionary<(uint,ulong),long> pauseTicket=[];
    readonly Dictionary<(uint,ulong),(Row5 p,nuint mask)> limited=[];
    readonly Dictionary<(uint,ulong),string> windowTypes=[];
    readonly HashSet<string> excluded=new(StringComparer.OrdinalIgnoreCase){"steam.exe","discord.exe","brenido.exe","steamwebhelper.exe","explorer.exe"};
    static ComboBox Pick(string[] options,int width,int initial=0)=>new(){ItemsSource=options,SelectedIndex=initial,Width=width,Padding=new(7),Margin=new(0,4,8,4)};
    void SystemHub()
    {
        var tabs=new[]{"Показатели","Процессы","Автозагрузка","Диагностика","Игровой режим"};
        Add(Bar(tabs.Select((x,i)=>B(x,()=>{hub=i;Go(6);},hub==i)).ToArray()));
        Add(new Border{Height=12});
        switch(hub){
            case 0: Metrics(true);HardwareDetails();Parts(true);break;
            case 1: TaskPage();break;
            case 2: StartPage();break;
            case 3: Insights();PerformancePanel();break;
            case 4: GamePage();break;
        }
    }
    static string MiB(double bytes)=>bytes<0?"—":(bytes/1048576d).ToString("N0");
    static string Percent(double n)=>n<0?"—":n.ToString("0.#")+"%";
    static string IoRate(double n)=>n<0?"—":n>1048576?$"{n/1048576:F1} МБ/с":$"{n/1024:F0} КБ/с";
    [DllImport("user32.dll")]static extern bool IsHungAppWindow(IntPtr window);
    static string WindowType(Row5 p)
    {
        try{using var proc=Process.GetProcessById((int)p.Pid);
            var handle=proc.MainWindowHandle;
            return handle==0?"Фон":IsHungAppWindow(handle)?"Зависло":"Окно";
        }catch{return "—";}
    }
    static Process Same(Row5 p){
        var proc=Process.GetProcessById((int)p.Pid);
        try{if((ulong)proc.StartTime.ToFileTimeUtc()!=p.Born)throw new IOException("Процесс уже завершён");return proc;}
        catch{proc.Dispose();throw;}
    }
    static string PathFor(Row5 p){using var proc=Same(p);return proc.MainModule?.FileName??throw new IOException("Нет доступа");}
    static bool CanManage(Row5 p)=>p.Pid!=0&&RustMeter.Control(p,0)==1;
    static void CheckManage(Row5 p){if(!CanManage(p))throw new IOException("Системный процесс, нет прав или приложение уже закрыто.");}
    static void Change(Row5 p,uint action,nuint value=0){
        if(RustMeter.Control(p,action,value)!=1)throw new IOException("Операция недоступна для "+p.Name+". Проверьте права и состояние процесса.");
    }
    [DllImport("brenido_metrics.dll",CharSet=CharSet.Unicode,ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    internal static extern int verify_program(string path);
    static string Publisher(string path){
        try{
#pragma warning disable SYSLIB0057
            using var cert=new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
#pragma warning restore SYSLIB0057
            return cert.GetNameInfo(X509NameType.SimpleName,false)+(verify_program(path)==0?" · Подпись проверена локально":" · Подпись не подтверждена");
        }catch{return "Без встроенной подписи";}
    }
    void TaskPage(){
        var search=Box("",164);search.ToolTip="Название или PID";
        var cpu=Pick(["CPU · все","≥ 5%","≥ 10%","≥ 25%","≥ 50%"],108);
        var ram=Pick(["RAM · все","≥ 100 МБ","≥ 500 МБ","≥ 1 ГБ","≥ 4 ГБ"],115);
        var mode=Pick(["Все процессы","Окна","Фон","Зависшие","GPU активен","Есть ввод-вывод","Есть TCP","VRAM ≥ 100 МБ"],154);
        var group=new CheckBox{Content="По приложениям",Foreground=White,Margin=new(6,10,12,8)};
        var apps=new CheckBox{Content="Без системных",Foreground=White,Margin=new(6,10,12,8)};
        var status=T("Собираем данные…",12,Gray);
        var table=new StackPanel();
        var header=new Grid();
        string[] labels=["Имя","CPU","МиБ","GPU","VRAM","Ввод/вывод","TCP","Сеть","PID"];
        int[] widths=[0,60,62,54,60,98,48,88,60];
        int sort=1,offset=0;bool desc=true,hold=false,pending=false;
        long due=0;int id=generation;
        Row5[] rows=[];var manageable=new Dictionary<(uint,ulong),bool>();
        void Columns(Grid g){foreach(var width in widths)g.ColumnDefinitions.Add(new ColumnDefinition{Width=width==0?new GridLength(1,GridUnitType.Star):new GridLength(width)});}
        var pager=T("",13,Gray); Button prev=null,next=null;
        Columns(header);
        for(int i=0;i<labels.Length;i++){
            int index=i;
            var b=B(labels[i],()=>{desc=sort==index?!desc:index!=0;sort=index;offset=0;Render();});
            b.Margin=new(0,0,2,4);b.Padding=new(1);b.FontSize=12;
            Grid.SetColumn(b,i);header.Children.Add(b);
        }
        prev=B("‹",()=>{offset=Math.Max(0,offset-12);Render();});
        next=B("›",()=>{offset+=12;Render();});
        Button freeze=null;freeze=B("Пауза",()=>{hold=!hold;freeze.Content=hold?"Продолжить":"Пауза";due=0;});
        Add(Bar(T("Поиск  "),search,cpu,ram,mode,freeze));
        Add(Bar(group,apps,prev,pager,next));
        Add(status);
        var panel=new StackPanel{MinWidth=740};panel.Children.Add(header);panel.Children.Add(table);
        Add(new ScrollViewer{Content=panel,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled});
        Add(T("Правый клик или нажатие по строке открывает действия. VRAM в МиБ. Ввод-вывод включает файлы и устройства. TCP — активные соединения. Скорость TCP доступна при включённой статистике Windows.",12,Gray));
        void Render(){
            if(id!=generation)return;
            var query=search.Text.Trim();
            IEnumerable<Row5> filtered=rows.Where(p=>p.Name.Contains(query,StringComparison.OrdinalIgnoreCase)||p.Pid.ToString()==query);
            bool User(Row5 p){var key=(p.Pid,p.Born);if(!manageable.TryGetValue(key,out var ok))manageable[key]=ok=CanManage(p);return ok;}
            if(apps.IsChecked==true)filtered=filtered.Where(User);
            if(mode.SelectedIndex is >=1 and <=3)filtered=filtered.Where(p=>windowTypes.GetValueOrDefault((p.Pid,p.Born))==new[]{"","Окно","Фон","Зависло"}[mode.SelectedIndex]);
            if(group.IsChecked==true)filtered=filtered.GroupBy(r=>r.Name,StringComparer.OrdinalIgnoreCase).Select(g=>ProcessView.Combine(g));
            int c=new[]{0,5,10,25,50}[Math.Max(0,cpu.SelectedIndex)],m=new[]{0,100,500,1024,4096}[Math.Max(0,ram.SelectedIndex)];
            filtered=filtered.Where(p=>(c==0||p.Cpu>=c)&&p.Memory>=(ulong)m*1048576&&(mode.SelectedIndex switch{4=>p.Gpu>0,5=>p.Io>0,6=>p.Tcp>0,7=>p.Video>=104857600,_=>true}));
            var sorted=(sort==0?(desc?filtered.OrderByDescending(p=>p.Name):filtered.OrderBy(p=>p.Name)):
                filtered.OrderBy(p=>ProcessView.Value(p,sort)<0).ThenBy(p=>(desc?-1:1)*ProcessView.Value(p,sort))).ThenBy(p=>p.Pid).ToArray();
            offset=Math.Min(offset,Math.Max(0,(sorted.Length-1)/12*12));
            pager.Text=$"  {(sorted.Length==0?0:offset+1)}–{Math.Min(sorted.Length,offset+12)} из {sorted.Length}  ";
            prev.IsEnabled=offset>0;next.IsEnabled=offset+12<sorted.Length;
            for(int j=0;j<labels.Length;j++)((Button)header.Children[j]).Content=labels[j]+(j==sort?(desc?" ↓":" ↑"):"");
            int index=0;
            foreach(var p in sorted.Skip(offset).Take(12)){
                var fields=new[]{p.Name,Percent(p.Cpu),MiB(p.Memory),Percent(p.Gpu),MiB(p.Video),IoRate(p.Io),p.Tcp<0?"—":p.Tcp.ToString(),p.Net<0?"—":Rate(p.Net),p.Pid==0?"···":p.Pid.ToString()};
                if(table.Children.Count==index){
                    var grid=new Grid();Columns(grid);
                    for(int j=0;j<fields.Length;j++){
                        var t=T("",13,j==0?White:Mint);t.TextWrapping=TextWrapping.NoWrap;t.TextTrimming=TextTrimming.CharacterEllipsis;
                        t.TextAlignment=j==0?TextAlignment.Left:TextAlignment.Center;t.Margin=new(5,6,5,6);
                        var cell=new Border{Child=t,CornerRadius=new(5)};
                        Grid.SetColumn(cell,j);grid.Children.Add(cell);
                    }
                    var b=B("",()=>{});b.Margin=new(0,0,0,2);b.Padding=new(0);b.Background=Card;b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.Content=grid;
                    void Choose(){
                        if(b.Tag is not Row5 selected)return;
                        if(selected.Pid==0){group.IsChecked=false;search.Text=selected.Name[..selected.Name.LastIndexOf(" (")];return;}
                        ProcessMenu(b,selected,rows);
                    }
                    b.Click+=(_,_)=>Choose();b.PreviewMouseRightButtonUp+=(_,e)=>{e.Handled=true;Choose();};
                    table.Children.Add(b);
                }
                var button=(Button)table.Children[index++];
                if(button.Tag is not Row5 old || old.Pid!=p.Pid || old.Name!=p.Name)
                    button.ToolTip=p.Name+" · "+(p.Pid==0?"Показать процессы":p.Pid.ToString());
                button.Tag=p;
                var cells=((Grid)button.Content).Children;
                for(int j=0;j<fields.Length;j++){
                    var cell=(Border)cells[j];var text=(TextBlock)cell.Child;
                    if(text.Text!=fields[j])text.Text=fields[j];
                    var heat=j switch{1=>p.Cpu,2=>p.Memory/41943040d,3=>p.Gpu,4=>p.Video/41943040d,5=>p.Io/1048576d,_=>0};
                    var alpha=(byte)Math.Clamp(heat*1.6,0,135);
                    if(alpha!=((cell.Background as SolidColorBrush)?.Color.A??0))
                        cell.Background=alpha==0?null:new SolidColorBrush(Color.FromArgb(alpha,172,165,144));
                }
            }
            if(index<table.Children.Count)table.Children.RemoveRange(index,table.Children.Count-index);
            status.Text=rows.Length==0?"Ожидание показаний":$"Доступно процессов · {rows.Length}     Обновлено в {DateTime.Now:HH:mm:ss}";
        }
        async void Tick(){
            if(id!=generation||pending||hold||!IsVisible||WindowState==WindowState.Minimized||Environment.TickCount64<due||table.IsMouseCaptureWithin||menuOpen)return;
            monitoring=true;pending=true;due=Environment.TickCount64+2800;
            try{
                var types=mode.SelectedIndex is >=1 and <=3;
                var data=await Task.Run(()=>{var v=RustMeter.Read(true,true);var win=types?v.rows.ToDictionary(p=>(p.Pid,p.Born),WindowType):null;return (v,win);});
                if(id!=generation||hold||menuOpen||table.IsMouseCaptureWithin)return;
                rows=data.v.rows;Track(data.v.data);if(manageable.Count>5000)manageable.Clear();
                if(data.win!=null){windowTypes.Clear();foreach(var pair in data.win)windowTypes[pair.Key]=pair.Value;}
                Render();
            }catch(Exception e){status.Text=e.Message;}finally{pending=false;}
        }
        void Reset(){offset=0;Render();}
        search.TextChanged+=(_,_)=>Reset();foreach(var pick in new[]{cpu,ram,mode})pick.SelectionChanged+=(_,_)=>{Reset();due=0;Tick();};
        group.Click+=(_,_)=>Reset();apps.Click+=(_,_)=>Reset();
        meters.Add(Tick);pulse.Start();Tick();
    }
    bool menuOpen;
    void ProcessMenu(Button button,Row5 p,Row5[] rows){
        var menu=new ContextMenu{Background=Card,Foreground=White,PlacementTarget=button};
        menuOpen=true;menu.Closed+=(_,_)=>menuOpen=false;
        bool can=CanManage(p);
        void Option(string caption,Action action,bool enabled=true){
            var item=new MenuItem{Header=caption,IsEnabled=enabled,Foreground=White,Background=Card};
            item.Click+=(_,_)=>{try{action();}catch(Exception e){MessageBox.Show(e.Message,"BRENIDO");}};
            menu.Items.Add(item);
        }
        Option(p.Name+"  ·  "+p.Pid,()=>{},false);
        Option("Расположение файла",()=>Open(Path.GetDirectoryName(PathFor(p))));
        Option("Файл и издатель",async ()=>{try{var path=PathFor(p);var signature=await Task.Run(()=>Publisher(path));MessageBox.Show(path+"\n"+signature+"\n"+FileVersionInfo.GetVersionInfo(path).FileVersion,"BRENIDO");}catch(Exception e){MessageBox.Show(e.Message,"BRENIDO");}});
        Option("Автозагрузка",()=>{hub=2;Go(6);});
        Option("Показать FPS в оверлее",()=>{StartOverlay(p);},can);
        Option(gameTargets.ContainsKey((p.Pid,p.Born))?"Убрать из игрового режима":"В игровой режим",()=>{if(!gameTargets.Remove((p.Pid,p.Born)))gameTargets[(p.Pid,p.Born)]=p;},can&&!gaming&&!excluded.Contains(p.Name));
        Option("Закрыть окно",()=>{CheckManage(p);using var proc=Same(p);if(!proc.CloseMainWindow())throw new IOException("Нет главного окна");},can);
        Option("Перезапустить приложение",async ()=>{
            try{CheckManage(p);var path=PathFor(p);using var proc=Same(p);
            if(!proc.CloseMainWindow()||!await Task.Run(()=>proc.WaitForExit(6000)))throw new IOException("Сначала завершите приложение.");
            Process.Start(new ProcessStartInfo(path){WorkingDirectory=Path.GetDirectoryName(path),UseShellExecute=false});}
            catch(Exception e){MessageBox.Show(e.Message,"BRENIDO");}},can);
        var key=(p.Pid,p.Born);
        Option(paused.ContainsKey(key)?"Возобновить":"Приостановить на 60 с",()=>{if(paused.ContainsKey(key)){Change(p,5);paused.Remove(key);}else{Change(p,4);paused[key]=p;pauseTicket[key]=Environment.TickCount64;_=ResumeLater(p,pauseTicket[key]);}},can);
        foreach(var pair in new[]{("Ниже обычного",16384),("Обычный",32),("Выше обычного",32768)})
            Option("Приоритет · "+pair.Item1,()=>Change(p,2,(nuint)pair.Item2),can);
        Option(limited.ContainsKey(key)?"Вернуть доступные ядра":"Оставить половину доступных потоков",()=>{
            if(limited.TryGetValue(key,out var saved)){Change(p,3,saved.mask);limited.Remove(key);return;}
            var mask=(nuint)RustMeter.Control(p,7);if(mask==0||mask==nuint.MaxValue)throw new IOException("Маска недоступна");
            var half=mask;for(int n=0;n<System.Numerics.BitOperations.PopCount((ulong)mask)/2;n++)half&=half-1;
            Change(p,3,half);limited[key]=(p,mask);
        },can);
        void Kill(bool tree){
            CheckManage(p);var list=tree?ProcessView.Descendants(p,rows):[p];
            if(list.Any(t=>!CanManage(t)))throw new IOException("В дереве есть защищённые или завершённые процессы.");
            var text=string.Join("\n",list.Take(10).Select(t=>t.Name+" · "+t.Pid));
            if(MessageBox.Show($"Принудительно завершить процессов: {list.Length}?\n{text}\nНесохранённые данные будут потеряны.","BRENIDO",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            foreach(var t in list)Change(t,1);
        }
        Option("Завершить принудительно…",()=>Kill(false),can);
        Option("Завершить дерево процессов…",()=>Kill(true),can);
        menu.IsOpen=true;
    }
    async Task ResumeLater(Row5 p,long start){
        await Task.Delay(60000);
        var key=(p.Pid,p.Born);
        if(pauseTicket.GetValueOrDefault(key)!=start)return;
        pauseTicket.Remove(key);
        if(paused.ContainsKey(key)&&RustMeter.Control(p,5)!=0)paused.Remove(key);
    }
}
