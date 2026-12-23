partial class Shell

{

    SemaphoreSlim displayLock = new(1);

    async Task<string> Display(byte code, string operation, string name = "", string value = "")

    {

        var display=displayIndex;
        await displayLock.WaitAsync();

        try

        {

            var start = new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true, StandardOutputEncoding = System.Text.Encoding.UTF8 };

            foreach (var arg in new[] { "ddc", code.ToString(), operation, name, value,display.ToString() }) start.ArgumentList.Add(arg);

            using var process = Process.Start(start);

            try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8)); return await process.StandardOutput.ReadToEndAsync(); }

            catch (TimeoutException) { process.Kill(); return "Нет ответа. Проверьте значение в меню монитора."; }

        }

        finally { displayLock.Release(); }

    }

    internal Func<byte,Task<string>> ReadDisplay;
    int displayIndex;
    static readonly (byte code,string name)[] MonitorKnobs=[
        (0x10,"Яркость"),(0x12,"Контрастность"),(0x62,"Громкость монитора"),
        (0x87,"Резкость"),(0x16,"Красный"),(0x18,"Зелёный"),(0x1A,"Синий")];
    async void MonitorPage()
    {
        int g=generation;
        var screens=Forms.Screen.AllScreens;
        displayIndex=Math.Clamp(displayIndex,0,Math.Max(0,screens.Length-1));
        var display=new ComboBox{Width=240,Padding=new(6),ItemsSource=screens.Select((s,i)=>$"Экран {i+1}   ·   {s.Bounds.Width} × {s.Bounds.Height}").ToArray(),SelectedIndex=displayIndex};
        display.SelectionChanged+=(_,_)=>{displayIndex=display.SelectedIndex;Go(3);};
        var reload=B("Обновить",()=>Go(3));
        Add(Bar(display,reload,B("Разрешение",()=>Open("ms-settings:display")),B("Частота",()=>Open("ms-settings:display-advanced"))));
        var status=T("Читаем параметры монитора…",13,Mint);Add(status);
        var controls=new StackPanel();Add(controls);
        int found=0;
        var unsupported=new List<string>();
        foreach(var (code,title) in MonitorKnobs){
            if(generation!=g||exit)return;
            status.Text="Проверка · "+title;
            string response;
            try{response=await (ReadDisplay?.Invoke(code)??Display(code,"read"));}
            catch{response="Нет ответа";}
            if(generation!=g||exit)return;
            var pair=response.Split(" | ");
            var limits=pair.Length==2?pair[1].Split('/'):[];
            if(limits.Length!=2||!uint.TryParse(limits[0],out uint old)||!uint.TryParse(limits[1],out uint max)||max==0||max>65535||old>max){
                unsupported.Add(title);continue;
            }
            found++;
            var slider=new Slider{Minimum=0,Maximum=max,Value=old,TickFrequency=1,IsSnapToTickEnabled=true,Width=210};
            var value=T($"{old} / {max}",13,Mint);value.Width=75;value.TextAlignment=TextAlignment.Center;
            var note=T("",12,Gray);
            var restore=B("Вернуть",()=>slider.Value=old);
            restore.ToolTip="Значение при открытии";
            var wrapper=new StackPanel();
            wrapper.Children.Add(Bar(slider,value,restore));wrapper.Children.Add(note);
            controls.Children.Add(Row(title,"",wrapper));
            var delay=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(280)};
            uint applied=old;
            slider.ValueChanged+=(_,_)=>{
                value.Text=$"{slider.Value:0} / {max}";delay.Stop();delay.Start();
            };
            delay.Tick+=async(_,_)=>{
                if(slider.IsMouseCaptured)return;
                delay.Stop();
                if(generation!=g||exit)return;
                uint target=(uint)Math.Round(slider.Value);
                if(target==applied)return;
                slider.IsEnabled=restore.IsEnabled=false;note.Text="Применяем…";
                try{
                    string result=await Display(code,"write",pair[0],target.ToString());
                    if(result=="Применено"){applied=target;note.Text="Подтверждено монитором";}
                    else{note.Text=result;slider.Value=applied;}
                }catch{note.Text="Не удалось изменить значение";slider.Value=applied;}
                finally{slider.IsEnabled=restore.IsEnabled=true;}
            };
        }
        status.Text=found==0?"Проверьте DDC/CI в меню монитора":$"DDC/CI   ·   доступно {found}   ·   {DateTime.Now:HH:mm:ss}";
        if(unsupported.Count>0)Add(T("Нет ответа  ·  "+string.Join(", ",unsupported),12,Gray));
    }

    sealed class ColorOwner(IntPtr handle):Forms.IWin32Window{public IntPtr Handle=>handle;}
    void Lighting()

    {

        var hex = Box(Valid(cfg.Hex) ? cfg.Hex : "#00BFFF"); var sample = new Border { Width = 40, Height = 32, CornerRadius = new(6), Background = Mint, Margin = new(0, 0, 8, 0) };

        sample.Background = Paint(hex.Text); hex.TextChanged += (_, _) => sample.Background = Valid(hex.Text) ? Paint(hex.Text) : Brushes.Transparent;

        EffectSelection effect=null;
        void PickColor(string c){
            if(hex.Text.Equals(c,StringComparison.OrdinalIgnoreCase))effect?.PickCurrent?.Invoke();
            else hex.Text=c;
        }
        hex.MaxLength=7;
        hex.ToolTip="Цвет в формате #RRGGBB";
        void ChooseColor(){
            var current=Valid(hex.Text)?(Color)ColorConverter.ConvertFromString(hex.Text):Colors.White;
            using var dialog=new Forms.ColorDialog{FullOpen=true,AnyColor=true,Color=System.Drawing.Color.FromArgb(current.R,current.G,current.B)};
            if(dialog.ShowDialog(new ColorOwner(hwnd))==Forms.DialogResult.OK)
                PickColor($"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}");
        }
        sample.Cursor=Cursors.Hand;sample.MouseLeftButtonUp+=(_,_)=>ChooseColor();
        Add(Row("Цвет","",Bar(sample,hex,B("Свой цвет",ChooseColor,true))));

        var swatches=new System.Windows.Controls.Primitives.UniformGrid{Columns=12, Margin=new(0,4,0,16)};

        foreach(var value in new[]{"#FC4602","#FF8000","#FF8800","#FFD452","#57D86A","#00FFFF","#00BFFF","#5555FF","#8A2BE2","#FF5DA8","#FFFFFF","#000000"})

        {

            var swatch=B("",()=>PickColor(value));

            swatch.Height=40;swatch.Padding=new(2);swatch.Margin=new(2);swatch.ToolTip=value;

            swatch.HorizontalContentAlignment=HorizontalAlignment.Stretch;

            swatch.VerticalContentAlignment=VerticalAlignment.Stretch;

            swatch.Content=new Border{Background=Paint(value),CornerRadius=new(4)};

            void Highlight()=>swatch.Background=string.Equals(hex.Text,value,StringComparison.OrdinalIgnoreCase)?White:Card;

            Highlight();hex.TextChanged+=(_,_)=>Highlight();

            System.Windows.Automation.AutomationProperties.SetName(swatch,value);

            swatches.Children.Add(swatch);

        }

        Add(swatches);

        var intensity = new Slider { Minimum = 0, Maximum = 100, Value = cfg.Level, Width = 280, IsSnapToTickEnabled=true, TickFrequency=1, IsMoveToPointEnabled = true, VerticalAlignment = VerticalAlignment.Center };

        var amount = T("   " + cfg.Level + "%", 14, Mint); intensity.ValueChanged += (_, _) => amount.Text = "   " + Math.Round(intensity.Value) + "%";

        Add(Row("Яркость", "", Bar(intensity, amount)));

        effect=Effects(hex,intensity);

        SyncControls(hex,intensity,effect);

        if(room.Any(x=>x!=null))Group("Лампы Raingel",RoomControls);

        Group("По устройствам",()=>{

            if(inventory.Any(s=>s.Contains("048D&PID_5711")))DirectControls(hex,intensity,effect);

            if(MemoryDetected)RamControls(hex,intensity,effect);

            VendorRows(hex,intensity);

            Add(B("Вернуть корпус и память", ()=>ReleaseColor()));

        });

        if(inventory.Any(s=>s.Contains("3142&PID_A008")))

            Add(Row("Микрофон FIFINE","",T("Кнопка на микрофоне",13,Gray)));

        Group("Подробности",()=>{

            Add(syncInfo);

            Add(T("IT5711 · USB     /     KD68B · USB     /     DDR5 · PawnIO",12,Gray));

        });

    }

    static bool Valid(string s)=>s?.Length==7 && s[0]=='#' && s.Skip(1).All(Uri.IsHexDigit);

}
