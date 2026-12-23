using Row5=RustMeter.ProcessRow;

partial class Shell
{
    readonly Dictionary<(uint,ulong),Row5> gameTargets=[];
    readonly Dictionary<Row5,nuint> priorities=[];
    bool gaming,overlayBound;
    Window overlay;
    TextBlock osd,frameLabel;
    System.Windows.Shapes.Polyline plot5;
    CancellationTokenSource frameToken;
    Row5 game;
    readonly Queue<double> frames=[];
    readonly DispatcherTimer gameClock=new(){Interval=TimeSpan.FromSeconds(1)};
    string captureState="";
    long lastFrame;
    bool osdReading;
    void StartHub(){
        overlayBound=RegisterHotKey(hwnd,89,0x4003,79);
        gameClock.Tick+=(_,_)=>GameTick();
        StartHistory();
        _=MeasureLaunch();
        _=LoginItems.Delayed(lifetime.Token);
        if(!string.IsNullOrEmpty(cfg.GameExclude))foreach(var name in cfg.GameExclude.Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))excluded.Add(name);
    }
    void ShutdownHub(){
        historyClock.Stop();gameClock.Stop();
        if(overlayBound)UnregisterHotKey(hwnd,89);
        EndGame();EndOverlay();
        foreach(var p in paused.Values)RustMeter.Control(p,5);
        foreach(var pair in limited.Values)RustMeter.Control(pair.p,3,pair.mask);
    }
    void EndGame(){
        foreach(var pair in priorities)if(RustMeter.Control(pair.Key,6)==16384)RustMeter.Control(pair.Key,2,pair.Value);
        priorities.Clear();gaming=false;clock.Interval=TimeSpan.FromSeconds(10);
        if(overlay==null)gameClock.Stop();
    }
    void EndOverlay(){
        frameToken?.Cancel();frameToken?.Dispose();frameToken=null;
        overlay?.Close();overlay=null;osd=null;plot5=null;frames.Clear();
        if(!gaming)gameClock.Stop();
        if(!IsVisible||page!=6)RustMeter.pause_metrics();
    }
    void ToggleOverlay(){if(overlay!=null)EndOverlay();else StartOverlay(game);}
    [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")]static extern IntPtr GetOverlayStyle(IntPtr w,int n);
    [DllImport("user32.dll",EntryPoint="SetWindowLongPtrW")]static extern IntPtr SetOverlayStyle(IntPtr w,int n,IntPtr value);
    void PlaceOverlay(){
        if(overlay==null)return;
        var a=SystemParameters.WorkArea;
        overlay.Left=cfg.Corner%2==0?a.Left+18:a.Right-overlay.ActualWidth-18;
        overlay.Top=cfg.Corner<2?a.Top+18:a.Bottom-overlay.ActualHeight-18;
    }
    void StartOverlay(Row5 target){
        EndOverlay();game=target;
        var panel=new StackPanel();
        osd=T("BD   ·   Сбор данных",Math.Clamp(cfg.OsdSize,12,24));osd.FontFamily=new("Consolas");
        plot5=new System.Windows.Shapes.Polyline{Stroke=Paint("#9AE7D9"),StrokeThickness=1,Height=30,Width=242,Stretch=Stretch.None};
        panel.Children.Add(osd);panel.Children.Add(plot5);
        overlay=new Window{Title="BRENIDO · HUD",Topmost=true,ShowInTaskbar=false,ShowActivated=false,Focusable=false,WindowStyle=WindowStyle.None,AllowsTransparency=true,Background=Brushes.Transparent,ResizeMode=ResizeMode.NoResize,SizeToContent=SizeToContent.WidthAndHeight,
            Content=new Border{Child=panel,Padding=new(14,8,14,9),CornerRadius=new(12),Background=new SolidColorBrush(Color.FromArgb(210,18,19,21))}};
        overlay.SourceInitialized+=(_,_)=>{var h=new WindowInteropHelper(overlay).Handle;SetOverlayStyle(h,-20,GetOverlayStyle(h,-20)|0x08000020);};
        overlay.SizeChanged+=(_,_)=>PlaceOverlay();
        overlay.Show();PlaceOverlay();gameClock.Start();GameTick();
        captureState=target==null?"Датчики":"Ожидание кадров";
        if(target!=null){
            frameToken=new CancellationTokenSource();
            _=CaptureLive(target,frameToken.Token);
        }
    }
    async Task CaptureLive(Row5 target,CancellationToken cancel){
        try{
            await FramesLive.Capture(target.Pid,line=>{
                if(cancel.IsCancellationRequested)return;
                foreach(var t in JsonSerializer.Deserialize<double[]>(line))if(t>0&&double.IsFinite(t))frames.Enqueue(t);
                while(frames.Count>3000)frames.Dequeue();
                lastFrame=Environment.TickCount64;
            },cancel);
            if(!cancel.IsCancellationRequested)captureState="Захват завершён";
        }catch(Exception){if(!cancel.IsCancellationRequested)captureState="FPS недоступен";}
    }
    async void GameTick(){
        if(osdReading)return;
        if(game!=null){
            try{using var p=Same(game);if(p.HasExited)throw new IOException();}
            catch{EndGame();EndOverlay();game=null;Toast("Игра закрыта. Приоритеты восстановлены.");if(page==6&&hub==4&&IsVisible)Go(6);return;}
        }
        if(overlay==null)return;
        osdReading=true;
        try{
            var v=(await Task.Run(()=>RustMeter.Read(true,false,true))).data;
            if(osd==null)return;
            var text="BD   "+captureState;
            if(frames.Count>=2&&Environment.TickCount64-lastFrame<3000){
                var data=frames.ToArray();
                var last=data.TakeLast(120).ToArray();
                text=$"BD    {1000/last.Average():F0} FPS  {last.Average():F1} мс";
                if(data.Length>=100)text+=$"\n1% {RustMeter.frame_lows(data,(nuint)data.Length,10):F0}";
                if(data.Length>=1000)text+=$"   0,1% {RustMeter.frame_lows(data,(nuint)data.Length,1):F0}";
                plot5.Points=new PointCollection(last.Select((x,i)=>new Point(2*i,29-Math.Min(28,x*.8))));
            }else plot5.Points.Clear();
            plot5.Visibility=plot5.Points.Count>0?Visibility.Visible:Visibility.Collapsed;
            if(frameLabel!=null)frameLabel.Text=text.Replace("\n","   ·   ");
            text+=$"\nCPU {Percent(v.Cpu),5}  RAM {v.Total-v.Available>>20} МБ";
            if(v.Gpu>=0)text+=$"\nGPU {v.Gpu,4}%  "+(v.Temperature>=0?$"{v.Temperature}°C ":"")+(v.Watts>=0?$"{v.Watts} Вт":"");
            if(v.Vram>0)text+=$"\nVRAM  {v.Used/1073741824d:F1} / {v.Vram/1073741824d:F1} ГБ";
            osd.Text=text;
        }catch{if(osd!=null)osd.Text="BD   Датчики недоступны";}finally{osdReading=false;}
    }
    void GamePage(){
        Add(Toolbar("Игровой режим",B("Обновить список",()=>Go(6))));
        var available=new List<Row5>();
        var combo=Pick(["Без привязки к игре"],255);
        var corner=Pick(["Слева сверху","Справа сверху","Слева снизу","Справа снизу"],164,Math.Clamp(cfg.Corner,0,3));
        var size=Pick(["12 px","16 px","20 px","24 px"],95,Math.Clamp((cfg.OsdSize-12)/4,0,3));
        var feedback=T("",13,Gray);var close=new CheckBox{Content="Запросить закрытие окон выбранных приложений",Margin=new(0,8,0,10)};
        async Task WindowsList(){
            var list=await Task.Run(()=>RustMeter.Read(true,true).rows.Where(p=>p.Pid!=Environment.ProcessId&&WindowType(p)=="Окно"&&CanManage(p)).OrderBy(p=>p.Name).ToList());
            available.AddRange(list);
            combo.ItemsSource=new[]{"Без привязки к игре"}.Concat(list.Select(p=>p.Name+"   ·   "+p.Pid)).ToArray();
            combo.SelectedIndex=game==null?0:list.FindIndex(p=>game.Pid==p.Pid&&game.Born==p.Born)+1;
        }
        async Task LoadGames(){
            try{await WindowsList();}catch{feedback.Text="Не удалось обновить список окон.";}
        }
        _=LoadGames();
        Row5 Target()=>combo.SelectedIndex<=0?null:available[combo.SelectedIndex-1];
        combo.IsEnabled=!gaming;
        Add(Bar(combo,corner,size));
        corner.SelectionChanged+=(_,_)=>{cfg.Corner=corner.SelectedIndex;cfg.Save();PlaceOverlay();};
        size.SelectionChanged+=(_,_)=>{cfg.OsdSize=12+4*size.SelectedIndex;cfg.Save();if(osd!=null)osd.FontSize=cfg.OsdSize;};
        Add(T(overlayBound?"Оверлей · Ctrl + Alt + O":"Переключение оверлея кнопкой",13,Gray));
        Add(T("Выберите игру для FPS и автоматического возврата приоритетов. Для захвата кадров PresentMon запросит права администратора. Используйте оконный режим без рамки.",13,Gray));
        Add(Bar(B(overlay==null?"Показать оверлей":"Убрать оверлей",()=>{if(overlay==null)StartOverlay(Target());else EndOverlay();Go(6);},true),
            B("Выбрать приложения",()=>{hub=1;Go(6);})));
        frameLabel=null;
        if(overlay!=null){frameLabel=T("Ожидание показаний…",14,Mint);Add(frameLabel);}
        Add(Caption("Фоновые приложения"));
        Add(T("Добавляйте строки через меню «Процессы». Приоритет выбранных приложений будет снижен до выхода из игры. Фоновая история приостанавливается.",13,Gray));
        foreach(var p in gameTargets.Values.ToArray()){
            var remove=B("Убрать",()=>{gameTargets.Remove((p.Pid,p.Born));Go(6);});remove.IsEnabled=!gaming;
            Add(Row(p.Name,"PID "+p.Pid,remove));
        }
        var names=Box(cfg.GameExclude??"",260);
        Add(Bar(T("Исключения   "),names,B("Сохранить",()=>{
            cfg.GameExclude=names.Text.Trim();cfg.Save();
            excluded.Clear();foreach(var n in ("steam.exe,discord.exe,brenido.exe,steamwebhelper.exe,explorer.exe,"+cfg.GameExclude).Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries))excluded.Add(n);
            feedback.Text="Исключения сохранены";
        })));
        Add(close);Add(feedback);
        Add(B(gaming?"Завершить и вернуть приоритеты":"Подготовить ПК к игре",()=>{
            if(gaming){EndGame();EndOverlay();game=null;Go(6);return;}
            var selected=Target();
            var targets=gameTargets.Values.Where(p=>!excluded.Contains(p.Name)&&p.Pid!=selected?.Pid&&CanManage(p)).ToList();
            if(close.IsChecked==true&&targets.Count!=0&&MessageBox.Show("Запросить закрытие окон? Повторно открыть их придётся вручную.\n"+string.Join("\n",targets.Select(p=>p.Name)),"BRENIDO",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            if(game?.Pid!=selected?.Pid||game?.Born!=selected?.Born)EndOverlay();game=selected;gaming=true;clock.Interval=TimeSpan.FromSeconds(30);
            foreach(var p in targets){
                if(close.IsChecked==true){try{using var proc=Same(p);proc.CloseMainWindow();}catch{}continue;}
                var prev=RustMeter.Control(p,6);
                if(prev is 32 or 32768 && RustMeter.Control(p,2,16384)==1)priorities[p]=(nuint)prev;
            }
            gameClock.Start();Go(6);
        },true));
        if(gaming)Add(T($"Режим активен · снижено приоритетов {priorities.Count}",13,Mint));
    }
}
