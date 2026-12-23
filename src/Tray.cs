using D = System.Drawing;
partial class Shell
{
    List<TrayIcon> icons = [];
    DispatcherTimer clock = new() { Interval = TimeSpan.FromSeconds(10) };
    long last = -10000; bool busy; string previous;
    string[] modes = ["Минимум", "Одна", "Несколько", "Выключено"];
    [DllImport("user32")] static extern bool DestroyIcon(IntPtr h);
    Dictionary<string, (string value, DateTime seen)> history = [];
    Task<Battery[]> polling;
    static bool Usb(Battery b) => b.Key.StartsWith("usb-g435") || b.Key.StartsWith("mouse-htm680");
    long usbTime = -10000;
    async Task RefreshReadings()
    {
        var job=polling;
        if(job is {IsCompleted:false})try{await job.WaitAsync(TimeSpan.FromSeconds(7));}catch{}
        await Task.WhenAll(PollUsb(true),Scan(true),Task.Delay(400));
    }
    async Task PollUsb(bool force=false)
    {
        if (polling is { IsCompleted: false } || !force && Environment.TickCount64 - usbTime < 10000) return;
        usbTime = Environment.TickCount64;
        var job = polling = Task.WhenAll(Task.Run(() => Receiver.Read()), Task.Run(() => Pulsar.Read()));
        Battery[] result = null;
        try { result = await job.WaitAsync(TimeSpan.FromSeconds(7)); } catch { }
        if (polling != job || exit) return;
        CheckFallback(result?.FirstOrDefault(b=>b?.Key.StartsWith("usb-g435")==true));
        cells.RemoveAll(Usb);
        if (result != null) { foreach (var measured in result.Where(x => x?.Fresh != null)) history[measured.Key] = (Number(measured), DateTime.Now); cells.AddRange(result.Where(b => b != null)); Audit.Write("USB levels: " + string.Join(",", result.Select(Number))); }
        UpdateTray(); if(page is 0 or 1)RefreshList(); if (pop?.IsVisible == true) Fill();
    }
    static string Number(Battery b) => b?.Fresh is int level ? (b.Key.StartsWith("usb-g435") ? "≈ " : "") + level + "%" : "—";
    BleWatch ble;
    int failed;
    long next = 300000;
    static long Backoff(int n) => n switch { 1 => 30000, 2 => 60000, 3 => 120000, _ => 300000 };
    async Task Scan(bool force=false)
    {
        if(!force)_ = PollUsb(); if (busy || !force && Environment.TickCount64 - last < 10000) return; last = Environment.TickCount64; busy = true; rescan = false; var current = session;
        ble?.Dispose();
        var reader = ble = new BleWatch(b =>
        {
            if (current != session || exit) return;
            int index = cells.FindIndex(c => c.Key == b.Key); if (index < 0) return; cells[index] = b;
            UpdateTray(); if(page is 0 or 1)RefreshList(); if (pop?.IsVisible == true) Fill();
        });
        var job = Hardware.Scan(reader,cfg.Hidden.Keys.ToHashSet());
        try
        {
            var readings = await job.WaitAsync(TimeSpan.FromSeconds(8)); if (session == current)
            {
                reader.Merge(readings);
                bool error = readings.Any(b => b.Status.StartsWith("Ошибка"));
                if (!error) failed = 0;
                next = error ? Backoff(++failed) : readings.Any(b => b.Status.Contains("Notify")) && !readings.Any(b => b.Status.Contains("GATT")) ? 900000 : 300000;
                readings.AddRange(cells.Where(Usb)); cells = readings;
            }
        }
        catch (Exception e)
        {
            reader.Dispose(); next = Backoff(++failed);
            cells = [new("radio", "Bluetooth", null, e is TimeoutException ? "Тайм-аут" : e.Message, 0), .. cells.Where(b => Usb(b) || b.Fresh != null).Select(b => Usb(b) ? b : b with { Status = "Сбой · последнее чтение" })];
        }
        busy = !job.IsCompleted; UpdateTray(); if(page is 0 or 1)RefreshList(); if (pop?.IsVisible == true) Fill();
        try { await job; } catch { } finally { busy = false; if (page == 1) Go(1); }
    }
    void Toast(string msg) => icons.FirstOrDefault()?.ShowBalloonTip(5000, "Brenido", msg, Forms.ToolTipIcon.Info);
    void Mode(string m) { cfg.Mode = m; cfg.Save(); UpdateTray(); if (page == 1) Go(1); }
    void UpdateTray()
    {
        var valid = VisibleCells().Where(b => b.Fresh != null).OrderBy(b => b.Fresh).ThenByDescending(b => b.Key == previous).ThenBy(b => b.Key).ToList();
        var targets = new List<Battery>();
        if (cfg.Mode == "Минимум") { var b = valid.FirstOrDefault(v => !cfg.Exclude.Contains(v.Key)); previous = b?.Key; targets.Add(b); }
        else if (cfg.Mode != "Выключено") foreach (var id in cfg.Selected.Take(cfg.Mode == "Одна" ? 1 : 3)) targets.Add(cells.Find(b => b.Key == id));
        bool normal = targets.Count == 0 && cfg.Mode != "Одна"; if (targets.Count == 0) targets.Add(null);
        while (icons.Count > targets.Count) { icons[^1].Dispose(); icons.RemoveAt(icons.Count - 1); }
        for (int j = 0; j < targets.Count; j++)
        {
            if (j >= icons.Count)
            {
                var ni = new TrayIcon(hwnd, j, Popup, UpdateTray); icons.Add(ni);
                var menu = new Forms.ContextMenuStrip(); menu.Items.Add("Открыть Brenido", null, (_, _) => Reveal());
                menu.Items.Add("Микшер громкости",null,(_,_)=>Dispatcher.InvokeAsync(ShowTray,DispatcherPriority.ApplicationIdle));
                var batteryMenu=new Forms.ToolStripMenuItem("Значки заряда");
                foreach (var mode in modes) batteryMenu.DropDownItems.Add(mode,null,(_,_)=>Mode(mode));
                menu.Items.Add(batteryMenu);
                menu.Items.Add("Процессы",null,(_,_)=>{Reveal();hub=1;Go(6);});
                menu.Items.Add("Игровой режим",null,(_,_)=>{Reveal();hub=4;Go(6);});
                menu.Items.Add("Оверлей",null,(_,_)=>ToggleOverlay());
                menu.Items.Add("Пауза на час", null, (_, _) => { cfg.Pause = DateTime.UtcNow.AddHours(1); cfg.Save(); });
                menu.Items.Add("Подсветка",null,(_,_)=>{Reveal();Go(4);}); menu.Items.Add("Вернуть исходный свет", null, (_, _) => ReleaseColor()); menu.Items.Add("Выход", null, (_, _) => Quit()); ni.ContextMenuStrip = menu;

            }
            var icon = icons[j]; var cell = targets[j]; var s = normal ? "BD" : cell?.Fresh?.ToString() ?? "—";
            var tip = cell == null ? "Brenido" + (normal ? "" : " · нет данных") : cell.Name + " · " + s + (cell.Fresh == null ? "" : "%") + " · " + Detail(cell); tip = tip[..Math.Min(tip.Length, 120)];
            if (icon.Text != tip) icon.Text = tip;
            bool estimate = cell?.Fresh != null && cell.Key.StartsWith("usb-g435"); var stamp = s + estimate + cfg.Palette[j] + cfg.Shapes[j] + cfg.Mode; if ((string)icon.Tag == stamp) continue;
            if (normal)
            {
                using var resource=Application.GetResourceStream(new Uri("pack://application:,,,/Brenido;component/Brenido.ico")).Stream;
                using var mark=new D.Icon(resource,16,16);
                var previous=icon.Icon;
                icon.Icon=(D.Icon)mark.Clone();
                previous?.Dispose();
                icon.Tag=stamp;
                icon.Visible=true;
                continue;
            }
            int side = (int)Math.Round(32 * Math.Max(1, VisualTreeHelper.GetDpi(this).DpiScaleX)); using var bmp = new D.Bitmap(side, side); using var g = D.Graphics.FromImage(bmp); g.ScaleTransform(side / 32f, side / 32f); g.Clear(new[] { D.Color.FromArgb(131, 214, 191), D.Color.LightSkyBlue, D.Color.Wheat }[cfg.Palette[j]]);
            using var font = new D.Font("Arial", s.Length == 3 ? 17 : 23, D.FontStyle.Bold, D.GraphicsUnit.Pixel);
            using var fmt = new D.StringFormat { Alignment = D.StringAlignment.Center, LineAlignment = D.StringAlignment.Center };
            g.DrawString(s, font, D.Brushes.Black, new D.RectangleF(-5, 0, 42, 32), fmt);
            if (cfg.Mode == "Несколько") { switch (cfg.Shapes[j]) { case 0: g.FillEllipse(D.Brushes.Black, 0, 0, 6, 6); break; case 1: g.FillRectangle(D.Brushes.Black, 0, 0, 6, 6); break; case 2: g.FillPolygon(D.Brushes.Black, new D.Point[] { new(0, 0), new(8, 0), new(0, 8) }); break; } }
            if (estimate) g.FillRectangle(D.Brushes.Black, 2, 29, 28, 3); var h = bmp.GetHicon(); try { using var wrap = D.Icon.FromHandle(h); var old = icon.Icon; icon.Icon = (D.Icon)wrap.Clone(); old?.Dispose(); icon.Tag = stamp; icon.Visible = true; } finally { DestroyIcon(h); }
        }
        foreach (var b in valid)
        {
            if (b.Charging == true || cfg.Quiet.Contains(b.Key)) continue; int state = cfg.Alerts.GetValueOrDefault(b.Key); int next = Alert(state, b.Fresh.Value, cfg.Low, cfg.Critical, DateTime.UtcNow < cfg.Pause);
            if (next > state) Toast(b.Name + " · " + b.Fresh + "%");
            if (next != state) { cfg.Alerts[b.Key] = next; cfg.Save(); }
        }
    }
    internal static int Alert(int old, int v, int low, int critical, bool pause)
    {
        if (v >= low + 5) old = 0; else if (v >= critical + 5) old = Math.Min(1, old);
        return pause ? old : Math.Max(old, v <= critical ? 2 : v <= low ? 1 : 0);
    }
    Window pop;
    string Detail(Battery b) => b.Value != null && b.Fresh == null ? "Устарело" : b.Fresh == null && history.TryGetValue(b.Key, out var old) ? b.Status + " · было " + old.value + " в " + old.seen.ToString("HH:mm") : b.Status;
    void Batteries()
    {
        Add(T("Значки в трее",15,Gray));
        Add(Bar(modes.Select(m => B(m, () => Mode(m), cfg.Mode == m)).ToArray()));
        Add(Caption("Устройства"));
        foreach (var b in LiveCells(VisibleCells()))
        {
            bool chosen = cfg.Selected.Contains(b.Key);
            if (b.Key == "radio") { Add(Row(b.Name, Detail(b), B("Открыть Bluetooth", () => Open("ms-settings:bluetooth")))); continue; }
            var panel = new StackPanel(); panel.Margin=new(0,0,0,14);panel.Children.Add(ChargeCard(b)); panel.Children.Add(Bar(B(chosen ? "Выбрано" : "Выбрать", () =>
            {
                if (chosen) cfg.Selected.Remove(b.Key); else { if (cfg.Mode == "Одна") cfg.Selected.Clear(); if (cfg.Selected.Count < 3) cfg.Selected.Add(b.Key); }
                Mode(cfg.Mode);
            }, chosen), B(cfg.Quiet.Contains(b.Key) ? "Без звука" : "Уведомления", () => { if (!cfg.Quiet.Add(b.Key)) cfg.Quiet.Remove(b.Key); Mode(cfg.Mode); }), B(cfg.Exclude.Contains(b.Key) ? "Исключена" : "В минимуме", () => { if (!cfg.Exclude.Add(b.Key)) cfg.Exclude.Remove(b.Key); Mode(cfg.Mode); }))); Add(panel);
        }
        if (cfg.Mode == "Несколько") for (int i = 0; i < Math.Min(3, cfg.Selected.Count); i++)
        {
            int k = i; var item = cells.Find(c => c.Key == cfg.Selected[k]); var swatch = new Border { Background = Paint(new[] { "#83D6BF", "#87CEFA", "#F5DEB3" }[cfg.Palette[k]]), CornerRadius = new(5), Padding = new(6), Child = T(new[] { "●", "■", "◢" }[cfg.Shapes[k]] + " " + Number(item), 15, Ink) };
            Add(Row(item?.Name ?? "Нет связи", "Значок " + (k + 1), Bar(swatch, B("Цвет", () => { cfg.Palette[k] = (cfg.Palette[k] + 1) % 3; Mode(cfg.Mode); }), B("Форма", () => { cfg.Shapes[k] = (cfg.Shapes[k] + 1) % 3; Mode(cfg.Mode); }))));
        }
        var offline=VisibleCells().Where(x=>x.Fresh==null).ToArray();
        if(offline.Length>0)Group("Без данных о заряде",()=>{
            foreach(var b in offline)Add(Row(b.Name,Detail(b),b.Key=="radio"?B("Bluetooth",()=>Open("ms-settings:bluetooth")):null));
        });
        foreach (var id in cfg.Selected.Where(id => !cells.Any(b => b.Key == id && b.Fresh!=null))) Add(Row("Сохранённая батарея", "Нет связи", B("Убрать", () => { cfg.Selected.Remove(id); Mode(cfg.Mode); })));
        Add(B(busy ? "Проверка…" : "Обновить", async () => await RefreshReadings()));
        var low = Box("" + cfg.Low, 54); var crit = Box("" + cfg.Critical, 54);
        Add(Row("Предупреждения", "Низкий и критический заряд, %", Bar(low, crit, B("Сохранить", () =>
        {
            if (int.TryParse(low.Text, out int l) && int.TryParse(crit.Text, out int c) && l <= 95 && c > 0 && c < l) { cfg.Low = l; cfg.Critical = c; cfg.Save(); } else MessageBox.Show("Укажите 0 < критический < низкий ≤ 95.");
        }))));
    }
}
