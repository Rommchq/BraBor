global using System.Windows.Threading;
global using System.Windows.Input;
global using System.Windows.Interop;
using D = System.Drawing;
class Settings
{
    public bool LogUsage {get;set;}
    public int Corner {get;set;}
    public int OsdSize {get;set;}=16;
    public string GameExclude {get;set;}="Steam.exe, Discord.exe";
    public int[] LampLevels {get;set;}=[100,100];
    public ulong[] LampIds {get;set;}=[0,0];
    public bool[] LampSync {get;set;}=[false,false];
    public Strip[] LampScenes {get;set;}=[null,null];
    public int SchemaVersion { get; set; } = 1;
    public string Hex { get; set; } = "#00BFFF";
    public int[] Palette { get; set; } = [0, 1, 2];
    public int[] Shapes { get; set; } = [0, 1, 2];
    public List<Scene> Scenes {get;set;}=[];
    public byte Effect {get;set;}=1;
    public int PeriodMs {get;set;}=4000;
    public byte Floor {get;set;}=6;
    public byte Curve {get;set;}=50;
    public byte Speed {get;set;}=5;
    public Dictionary<int,Strip> BoardColors {get;set;}=[];
    public Dictionary<int,uint> MemoryColors {get;set;}=[];
    public bool RestoreLights {get;set;}=true;
    public Strip KeyEffect {get;set;}
    public Dictionary<int,Strip> MemoryEffects {get;set;}=[];
    public string HeldKeys {get;set;}
    public int Level { get; set; } = 100;
    public bool Tray { get; set; } = true;
    public Dictionary<string,int> AppVolumes {get;set;}=[];
    public bool RememberVolumes {get;set;}
    public string Fallback {get;set;}="";
    public bool Speech {get;set;}
    public string MusicApps {get;set;}="Spotify";
    public int[] Keys {get;set;}=[0,0,0];
    public bool CheckUpdates { get; set; }
    public bool Welcomed {get;set;}
    public bool Hint { get; set; }
    public string Mode { get; set; } = "Минимум";
    public List<string> Selected { get; set; } = [];
    public Dictionary<string, int> Alerts { get; set; } = [];
    public Dictionary<string,string> Hidden {get;set;}=[];
    public HashSet<string> Exclude { get; set; } = [];
    public HashSet<string> Quiet { get; set; } = [];
    public Dictionary<string, string> Aliases { get; set; } = []; public int Low { get; set; } = 20;
    public int Critical { get; set; } = 10;
    public DateTime Pause { get; set; }
    public string Mic { get; set; }
    public static string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Brenido");
    static string FileName => Path.Combine(Dir, "settings.json");
    internal static List<Scene> Merge(List<Scene> current,string json)
    {
        var add=JsonSerializer.Deserialize<List<Scene>>(json);
        if(add==null||add.Any(x=>x?.Valid!=true||x.Name.Any(char.IsControl)))throw new InvalidDataException("Проверьте пресеты");
        var result=current.Union(add).ToList();
        if(result.Count>12)throw new InvalidDataException("Максимум 12 пресетов");
        return result;
    }
    internal static Settings Read(string path)
        {
            var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path));
            if (s is not { SchemaVersion: 1, Selected: not null, Alerts: not null } || s.Palette?.Length != 3 || s.Shapes?.Length != 3 || s.Palette.Concat(s.Shapes).Any(x => x < 0 || x > 2) || s.Low > 95 || s.Critical <= 0 || s.Critical >= s.Low || s.Selected.Count > 3 || s.Aliases == null || s.Exclude == null || s.Quiet == null || s.Level is < 0 or > 100 || s.Hex == null) throw new InvalidDataException();
            if(s.KeyEffect?.Valid==false||s.MemoryEffects==null||s.MemoryEffects.Any(x=>x.Key is <0 or >1||x.Value?.Valid!=true)||s.Scenes==null||s.Scenes.Count>12||s.Scenes.Any(x=>x?.Valid!=true)||s.Effect is not (1 or 2 or 4 or 6 or 7 or 8 or 9)||s.Speed>9||s.PeriodMs is <1500 or >15000||s.Floor>95||s.Curve>100||
                s.BoardColors==null||s.BoardColors.Any(x=>x.Key is <0 or >2||x.Value?.Valid!=true)||!NativeRam.ValidColors(s.MemoryColors))throw new InvalidDataException();
            if(s.LampLevels?.Length!=2||s.LampLevels.Any(v=>v is <0 or >100))s.LampLevels=[100,100];
            if(s.LampIds?.Length!=2||s.LampIds.Any(id=>id>0xffffffffffffUL)||s.LampSync?.Length!=2||
                s.LampScenes?.Length!=2||s.LampScenes.Any(v=>v?.Valid==false)||s.LampIds[0]!=0&&s.LampIds[0]==s.LampIds[1])
            {s.LampIds=[0,0];s.LampSync=[false,false];s.LampScenes=[null,null];}
            if(s.Selected.Any(string.IsNullOrWhiteSpace)||s.Hidden?.Values.Any(v=>v==null)==true||
               s.MusicApps?.Length>1024)throw new InvalidDataException();
            s.GameExclude??="";s.Corner=Math.Clamp(s.Corner,0,3);s.OsdSize=Math.Clamp(s.OsdSize,12,24);
            if(s.Keys?.Length!=3||s.Keys.Any(k=>k!=0&&(k<65||k>90))||s.MusicApps==null||s.AppVolumes==null||s.AppVolumes.Count>256||s.AppVolumes.Values.Any(x=>x is <0 or >100)||s.Fallback==null)throw new InvalidDataException();
            s.Hidden??=[];
            return s;
        }
    public static Settings Load()
    {
        if (!File.Exists(FileName))
        {
            var legacy=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"BraBor","settings.json");
            if (!File.Exists(legacy) || Path.GetFileName(Dir)!="Brenido") return new();
            try
            {
                var migrated=Read(legacy);
                Directory.CreateDirectory(Dir);
                foreach(var file in Directory.EnumerateFiles(Path.GetDirectoryName(legacy),"mouse-htm680-*-dpi5.json"))
                {
                    var dest=Path.Combine(Dir,Path.GetFileName(file));
                    if(!File.Exists(dest) && new FileInfo(file).Length<=4096) File.Copy(file,dest);
                }
                migrated.Save();
                return migrated;
            }
            catch(Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or InvalidDataException)
            {
                MessageBox.Show("Не удалось перенести настройки. Исходный файл сохранён.", "Brenido");
                return new();
            }
        }
        try { return Read(FileName); }
        catch
        {
            if (MessageBox.Show("Настройки повреждены. Открыть резервную копию?", "Brenido", MessageBoxButton.YesNo) != MessageBoxResult.Yes) throw;
            var copy = Read(FileName + ".bak"); File.Move(FileName, FileName + DateTime.UtcNow.Ticks + ".bad"); copy.Save(); return copy;
        }
    }
    public void Save()
    {
        Directory.CreateDirectory(Dir); var f = FileName; File.WriteAllText(f + ".tmp", JsonSerializer.Serialize(this)); if (File.Exists(f)) File.Replace(f + ".tmp", f, f + ".bak"); else File.Move(f + ".tmp", f);
    }
}
partial class Shell : Window
{
    Settings cfg = Settings.Load();
    static Brush Ink = Paint("#101113"), Card = Paint("#1D1F22"), White = Paint("#F6F6F7"), Gray = Paint("#B4B6BC"), Mint = Paint("#E3E5E8");
    static Brush Paint(string hex) => (Brush)new BrushConverter().ConvertFromString(hex);
    static TextBlock T(string s, double size = 14, Brush color = null) => new() { Text = s, FontSize = size, Foreground = color ?? White, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new(0, 4, 0, 4) };
    static Button B(string label, Action call, bool active = false)
    {
        var b = new Button { Content = label, Background = active ? Mint : Paint("#303237"), Foreground = active ? Ink : White, BorderThickness = new(0), Padding = new(14, 9, 14, 9), Margin = new(0, 4, 8, 4), Cursor = Cursors.Hand };
        b.Click += (_, _) => call(); return b;
    }
    static WrapPanel Bar(params UIElement[] items) { var w = new WrapPanel(); foreach (var i in items) w.Children.Add(i); return w; }
    static Border Row(string title, string sub = "", UIElement control = null)
    {
        var d = new DockPanel(); if (control != null) { DockPanel.SetDock(control, Dock.Right); d.Children.Add(control); }
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 10, 0) }; var name=T(title,15);name.FontWeight=FontWeights.Medium;stack.Children.Add(name); if (sub != "") stack.Children.Add(T(sub, 12, Gray)); d.Children.Add(stack);
        return new() { BorderThickness=new(1),BorderBrush=Line,Background = Card, CornerRadius = new(14), Margin = new(0, 0, 0, 10), Padding = new(18, 10, 10, 10), MinHeight = 52, Child = d };
    }
    static TextBox Box(string text, int width = 130) => new() { Text = text, Width = width, Margin = new(0, 4, 8, 4), Padding = new(8), Background = Card, Foreground = White, CaretBrush = Mint, BorderBrush = Gray };
    static void Open(string uri) => Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
    StackPanel nav = new(), body = new();
    ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    string[] pages = ["Устройства", "Батареи", "Звук", "Монитор", "Подсветка", "Обзор", "Система", "Настройки"];
    string[] symbols = ["\uE772", "\uE83F", "\uE767", "\uE7F4", "\uE706", "\uE80F", "\uE946", "\uE713"];
    readonly DispatcherTimer saveLater=new(){Interval=TimeSpan.FromMilliseconds(350)};
    Task memoryReady=Task.CompletedTask;
    bool MemoryDetected=>parts.Count(p=>p.Name.Contains("BL.9BWWR.327",StringComparison.OrdinalIgnoreCase))==2;
    int page, generation;
    List<string> inventory = [];
    List<Battery> cells = [];
    MMDeviceEnumerator audio = new();

    DispatcherTimer pulse = new() { Interval = TimeSpan.FromMilliseconds(350) };
    bool exit;
    public Shell()
    {
        Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/Brenido;component/Theme.xaml",UriKind.Relative)});
        SourceInitialized+=(_,_)=>DarkTitle(this);
        PreviewKeyDown+=(_,e)=>{if(syncing)e.Handled=true;};
        using var icon=System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath);
        if(icon!=null)Icon=System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icon.Handle,Int32Rect.Empty,System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
        Title = "BRENIDO"; Width = Math.Min(1120,SystemParameters.WorkArea.Width); Height = Math.Min(798,SystemParameters.WorkArea.Height); MinWidth = 720; MinHeight = 540; Background = Ink; Foreground = White; FontSize = 14; FontFamily = new("Segoe UI Variable Text"); WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true; TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        var root = new DockPanel(); Content = root; var side = new Border { Child = nav, Background = Paint("#16171A"), Padding = new(12, 24, 8, 12),BorderThickness=new(0,0,1,0),BorderBrush=Line }; DockPanel.SetDock(side, Dock.Left); root.Children.Add(side); scroll.Content = body; scroll.Padding = new(30,22,30,26); root.Children.Add(scroll);
        saveLater.Tick+=(_,_)=>{saveLater.Stop();cfg.Save();};
        InstallSliders();
        SizeChanged += (_, _) => Menu();
        pulse.Tick += (_, _) => { if (IsVisible) foreach (var m in meters) m(); }; Loaded += async (_, _) => { SetupKeys(); StartHub(); StartAudioRules(); StartRoom(); ResumeLights(); Watch(); if(cfg.CheckUpdates)_=CheckUpdate(false); Go(5); UpdateTray(); _ = Scan(); await Inventory(); };
        Closing += (_, e) => { if(syncing){if(!cfg.Tray)exit=true;e.Cancel=true;Dispatcher.InvokeAsync(()=>Hide());return;} if (polling is { IsCompleted: false } && (exit || !cfg.Tray)) { e.Cancel = true; exit = true; polling.ContinueWith(_ => Dispatcher.InvokeAsync(Close)); return; } if (!exit && cfg.Tray) { e.Cancel = true; Dispatcher.InvokeAsync(()=>{if(!exit)Hide();}); if (!cfg.Hint) { Toast("Brenido работает в трее. Перетащите значок из скрытых к часам."); cfg.Hint = true; cfg.Save(); } } };
        Closed += (_, _) => { exit=true;ShutdownHub();StopMetrics();if(saveLater.IsEnabled){saveLater.Stop();cfg.Save();} DismissTray();foreach(var lamp in room)lamp?.Dispose();lifetime.Cancel(); ble?.Dispose(); kd.Dispose();ram.Close();ReleaseColor(true);headers.Close(); pulse.Stop(); clock.Stop(); speechTimer.Stop();AudioTick(true);DisposeAudio(); audio.Dispose(); foreach (var i in icons) { i.Dispose(); } Application.Current.Shutdown(); };
        clock.Tick += (_, _) => { if (Environment.TickCount64 - usbTime >= 60000) _ = PollUsb(); UpdateTray(); if (rescan || Environment.TickCount64 - last >= next) _ = Scan(); }; clock.Start();
    }
    void Menu()
    {
        nav.Children.Clear(); bool mini = (ActualWidth>0?ActualWidth:Width) < 880;
        var menuHeight=ActualHeight>0?ActualHeight:Height; nav.Width = mini ? 51 : 194;
        nav.Children.Add(Brand(mini));
        foreach(int j in new[]{5,0,1,2,3,4,6,7})
        {
            if((j==4||j==6)&&menuHeight>640)nav.Children.Add(new Border{Height=1,Background=Line,Margin=new(10,9,16,9)});
            int i = j; var b = B("", () => Go(i), i == page); b.ToolTip = pages[i]; b.HorizontalContentAlignment = HorizontalAlignment.Left; b.Background = i == page ? Paint("#34363B") : Brushes.Transparent; b.MinHeight=28;b.Height = Math.Clamp((menuHeight-(menuHeight>640?168:118))/pages.Length-8,28,41);b.Padding=new(mini?10:13,3,7,3);
            b.Foreground=i==page?Mint:Gray;
            System.Windows.Automation.AutomationProperties.SetName(b,pages[i]);
            var icon = T(symbols[i], 16, b.Foreground); icon.FontFamily = new("Segoe Fluent Icons"); var line = new StackPanel { Orientation = Orientation.Horizontal }; line.Children.Add(icon); if (!mini) line.Children.Add(T("    " + pages[i], 14, b.Foreground)); b.Content = line; nav.Children.Add(b);
        }
    }
    StackPanel section;
    void Add(UIElement u) => (section??body).Children.Add(u);
    void Group(string name,Action render)
    {
        var panel=new StackPanel{Margin=new(0,10,0,0)};
        Add(Disclosure(name,panel));
        var previous=section;
        section=panel;
        try {render();} finally {section=previous;}
    }
    void Go(int i)
    {
        if(syncing)return;
        StopMetrics();details = false; page = i; generation++; Menu(); pulse.Stop(); DisposeAudio(); scroll.ScrollToTop(); body.Children.Clear();
        var title = T(pages[i], 26); title.FontWeight = FontWeights.SemiBold; title.Margin = new(0, 0, 0, 16); Add(title);
        switch (i)
        {
            case 0: Dashboard(); break;
            case 1: Batteries(); break;
            case 2: Sound(); break;
            case 3: MonitorPage(); break;
            case 4: Lighting(); break;
            case 5: Overview();break;
            case 6: SystemHub();break;
            case 7: Options(); break;
        }
    }
    async Task Inventory()
    {
        if(readingParts){repeatScan=true;return;}
        do
        {
            readingParts=true;repeatScan=false;
            try
            {
                var snapshot=await Task.Run(()=>Hardware.Inventory().ToList());
                parts=snapshot;inventory=parts.Select(p=>p.Raw).ToList();inventoryError="";
            }
            catch(Exception e){inventoryError="Не удалось обновить состав ПК";Audit.Write("Inventory "+e.GetType().Name);}
            try{physical=await Discovery.Devices();}catch{Audit.Write("Discovery failed");}
            readingParts=false;
            if(!exit&&page is 0 or 6)RefreshList();
        }while(repeatScan&&!exit);
    }
    public void Reveal() { if(exit)return; if(!IsVisible)Show(); WindowState = WindowState.Normal; Activate(); }
    void Quit() { exit = true; Close(); }
    void Options()
    {
        Shortcuts(); Maintenance();
        Add(Caption("Запуск и закрытие"));
        Add(Row("При закрытии окна", "", B(cfg.Tray ? "Свернуть в трей" : "Завершить", () => { cfg.Tray = !cfg.Tray; cfg.Save(); Go(7); })));
        const string path = @"Software\Microsoft\Windows\CurrentVersion\Run";
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(path);
        string startupPath=Environment.ProcessPath;
        bool start = key?.GetValue("Brenido") != null;
        Add(Row("Запуск при входе в Windows", "", B(start ? "Отключить" : "Включить", () => { using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(path); if (start) k.DeleteValue("Brenido", false); else k.SetValue("Brenido", "\"" + startupPath + "\" --tray"); Go(7); })));
        Add(Row("Восстановление подсветки","Последний режим, экран и лампы",B(cfg.RestoreLights?"Отключить":"Включить",()=>{cfg.RestoreLights=!cfg.RestoreLights;cfg.Save();Go(7);})));
        Add(Caption("Трей и приложение"));
        Add(Row("Заряд в трее", cfg.Mode, B("Настроить", () => Go(1))));
        
        Add(Row("Brenido  "+typeof(Shell).Assembly.GetName().Version.ToString(3),"", B("Завершить", Quit)));
    }
}

