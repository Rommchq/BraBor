partial class Shell
{
    SemaphoreSlim displayLock = new(1);
    async Task<string> Display(byte code, string operation, string name = "", string value = "")
    {
        await displayLock.WaitAsync();
        try
        {
            var start = new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true, StandardOutputEncoding = System.Text.Encoding.UTF8 };
            foreach (var arg in new[] { "ddc", code.ToString(), operation, name, value }) start.ArgumentList.Add(arg);
            using var process = Process.Start(start);
            try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8)); return await process.StandardOutput.ReadToEndAsync(); }
            catch (TimeoutException) { process.Kill(); return "Нет ответа. Проверьте значение в меню монитора."; }
        }
        finally { displayLock.Release(); }
    }
    async void MonitorPage()
    {
        int g = generation;
        Add(Toolbar("Управление по DDC/CI",IconButton("\uE72C","Обновить показания",()=>Go(3))));
        foreach (byte code in new byte[] { 16, 18 })
        {
            var title = code == 16 ? "Яркость" : "Контраст";
            var status = T("Чтение…", 14, Mint); var panel = new StackPanel(); panel.Children.Add(status);
            status.MaxWidth=365;Add(Row(title, "", panel));
            var read = await Display(code, "read"); if (generation != g) return;
            status.Text = read;
            var parts = read.Split(" | "); if (parts.Length != 2) continue;
            status.Text=parts[1]; status.ToolTip=parts[0]; var limits = parts[1].Split('/'); var old = uint.Parse(limits[0]); var max = uint.Parse(limits[1]);
            panel.Children.Add(B("Проверить управление", async () =>
            {
                panel.IsEnabled = false; var response = await Display(code, "test", parts[0]); status.Text = response;
                if (!response.EndsWith("возврат подтверждены")) return;
                verified[code] = parts[0]; panel.Children.RemoveAt(1); panel.IsEnabled = true;
                var slider = new Slider { Width = 240, Maximum = max, Value = old, TickFrequency = 1, IsSnapToTickEnabled = true, IsMoveToPointEnabled = true };
                slider.ValueChanged += (_, _) => status.Text = $"{slider.Value} / {max}";
                async Task Commit() { if (!panel.IsEnabled) return; panel.IsEnabled = false; var result = await Display(code, "write", parts[0], slider.Value.ToString()); status.Text = result + " · " + slider.Value + "/" + max; panel.IsEnabled = result == "Применено"; }
                slider.AddHandler(Mouse.PreviewMouseUpEvent, new MouseButtonEventHandler(async (_, _) => await Commit()), true);
                slider.KeyUp += async (_, e) => { if (e.Key is Key.Right or Key.Left or Key.Up or Key.Down or Key.End or Key.Home or Key.PageUp or Key.PageDown) await Commit(); };
                panel.Children.Add(slider);
            }, true));
        }
        Add(T("Проверка изменит значение на один шаг и вернёт его обратно.",13,Gray));
    }
    void Lighting()
    {
        if(ambient!=null)
        {
            var current=T(ambient.Status,13,Mint);
            Add(Toolbar("Синхронизация с экраном",B("Настроить зоны",()=>Go(8),true),B("Остановить",StopAmbient)));
            Add(current);PreviewZones(current);
            Add(T("Остановите синхронизацию, чтобы выбрать постоянный цвет или эффект.",13,Gray));
            return;
        }
        var hex = Box(Valid(cfg.Hex) ? cfg.Hex : "#00BFFF"); var sample = new Border { Width = 40, Height = 32, CornerRadius = new(6), Background = Mint, Margin = new(0, 0, 8, 0) };
        sample.Background = Paint(hex.Text); hex.TextChanged += (_, _) => sample.Background = Valid(hex.Text) ? Paint(hex.Text) : Brushes.Transparent;
        Add(Row("Цвет","",Bar(sample,hex)));
        var swatches=new System.Windows.Controls.Primitives.UniformGrid{Columns=12, Margin=new(0,4,0,16)};
        foreach(var value in new[]{"#FC4602","#FF8000","#FF8800","#FFD452","#57D86A","#00FFFF","#00BFFF","#5555FF","#8A2BE2","#FF5DA8","#FFFFFF","#000000"})
        {
            var swatch=B("",()=>hex.Text=value);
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
        var intensity = new Slider { Minimum = 0, Maximum = 100, Value = cfg.Level, Width = 280, IsMoveToPointEnabled = true, VerticalAlignment = VerticalAlignment.Center };
        var amount = T("   " + cfg.Level + "%", 14, Mint); intensity.ValueChanged += (_, _) => amount.Text = "   " + Math.Round(intensity.Value) + "%";
        Add(Row("Яркость", "", Bar(intensity, amount)));
        var effect=Effects(hex,intensity);
        SyncControls(hex,intensity,effect);
        if(room.Any(x=>x!=null))Group("Лампы Raingel",RoomControls);
        Group("По устройствам",()=>{
            DirectControls(hex,intensity,effect);
            RamControls(hex,intensity,effect);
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
