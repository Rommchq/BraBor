record Rule(Preset Target, string Program, TimeOnly From, TimeOnly Until)
{
    public bool Matches(string current, TimeOnly now) => Program != "" ? string.Equals(current, Program, StringComparison.OrdinalIgnoreCase) : Within(now, From, Until);
    public static bool Within(TimeOnly n, TimeOnly a, TimeOnly b) => a < b ? n >= a && n < b : n >= a || n < b;
}
partial class Shell
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    static string ForegroundApp()
    {
        try { GetWindowThreadProcessId(GetForegroundWindow(), out var pid); using var p = Process.GetProcessById((int)pid); return p.MainModule?.FileName ?? ""; } catch { return ""; }
    }
    record SavedVolume(float Original, float Applied, string Device);
    Dictionary<string, SavedVolume> owned = [];
    HashSet<string> overrides = [];
    Dictionary<string, (int? level, long since)> pending = [];
    DispatcherTimer automatic = new() { Interval = TimeSpan.FromSeconds(1) };
    static string Recovery => Path.Combine(Settings.Dir, "recovery.json");
    void SaveSnapshot()
    {
        Directory.CreateDirectory(Settings.Dir);
        File.WriteAllText(Recovery + ".tmp", JsonSerializer.Serialize(new { schemaVersion = 1, volumes = owned }));
        File.Move(Recovery + ".tmp", Recovery, true);
    }
    void Manual(string id)
    {
        if (cfg.Rules.Any(r => r.Target.Id == id)) overrides.Add(id);
        if (owned.Remove(id)) SaveSnapshot();
    }
    void StartRules()
    {
        if (File.Exists(Recovery))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(Recovery)); var items = doc.RootElement.GetProperty("volumes").Deserialize<Dictionary<string, SavedVolume>>();
                if (items.Count > 0)
                {
                    string details = string.Join("\n", items.Values.Select(x => $"{x.Device} · {x.Original:P0} → {x.Applied:P0}"));
                    MessageBox.Show("Предыдущий сеанс завершился с активным профилем. Автоматический возврат отключён.\n" + details, "BraBor");
                    foreach (var id in items.Keys) overrides.Add(id);
                    File.Move(Recovery, Recovery + "." + DateTime.UtcNow.Ticks + ".saved");
                }
            }
            catch { Toast("Ошибка снимка. Автоматика остановлена."); return; }
        }
        automatic.Tick += (_, _) => RulesTick(false); automatic.Start();
    }
    void RulesTick(bool stopping)
    {
        if (owned.Count == 0 && cfg.Rules.Count == 0) return;
        var app = !stopping && cfg.Rules.Any(r => r.Program != "") ? ForegroundApp() : "";
        var now = TimeOnly.FromDateTime(DateTime.Now); var tick = Environment.TickCount64;
        var desired = cfg.Rules.Where(r => !stopping && r.Matches(app, now)).OrderByDescending(r => r.Program != "").GroupBy(r => r.Target.Id).ToDictionary(g => g.Key, g => g.First().Target.Volume);
        foreach (var id in owned.Keys.Union(desired.Keys).Union(pending.Keys).ToArray())
        {
            if (overrides.Contains(id)) continue;
            int? level = desired.TryGetValue(id, out var n) ? n : null;
            if (!stopping && (!pending.TryGetValue(id, out var state) || state.level != level)) { pending[id] = (level, tick); continue; }
            if (!stopping && tick - pending[id].since < 2000) continue;
            bool has = owned.TryGetValue(id, out var snap);
            if (!has && level == null) { pending.Remove(id); continue; }
            try
            {
                using var d = audio.GetDevice(id);
                if (d.State != DeviceState.Active || d.DataFlow != DataFlow.Render) throw new IOException();
                var vol = d.AudioEndpointVolume; var old = vol.MasterVolumeLevelScalar;
                if (has && Math.Abs(old - snap.Applied) > .001f) { Manual(id); continue; }
                var target = level.HasValue ? level.Value / 100f : snap.Original;
                if (Math.Abs(old - target) > .005f)
                {
                    owned[id] = new(has ? snap.Original : old, target, d.FriendlyName); SaveSnapshot();
                    if (Math.Abs(vol.MasterVolumeLevelScalar - old) > .001f) { Manual(id); continue; }
                    vol.MasterVolumeLevelScalar = target;
                    var after = vol.MasterVolumeLevelScalar;
                    if (Math.Abs(after - target) > .01f) throw new IOException();
                    owned[id] = owned[id] with { Applied = after }; SaveSnapshot();
                }
                if (level == null) { owned.Remove(id); pending.Remove(id); SaveSnapshot(); }
            }
            catch { overrides.Add(id); Toast("Автоматика приостановлена · проверьте выход"); }
        }
    }
    void RuleEditor()
    {
        if(!cfg.Profiles.Any(p=>p.Id!="")&&cfg.Rules.Count==0){Add(T("Сначала сохраните профиль с устройством вывода.",14,Gray));return;}
        Add(T("Активная программа выше расписания. При равном приоритете действует первая строка. Внешняя правка ставит выход на паузу.", 12, Gray));
        var list = new ComboBox { Width = 175, Margin = new(0, 4, 8, 4) };
        foreach (var p in cfg.Profiles.Where(p => p.Id != "")) list.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p, ToolTip = p.Device });
        var from = Box("22:00", 72); var to = Box("07:00", 72);
        void CreateRule(bool program)
        {
            if (list.SelectedItem is not ComboBoxItem item || item.Tag is not Preset p) { MessageBox.Show("Выберите профиль"); return; }
            string path = ""; TimeOnly a = default, b = default;
            if (program) { var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Приложения|*.exe" }; if (dlg.ShowDialog() != true) return; path = dlg.FileName; }
            else if (!TimeOnly.TryParse(from.Text, out a) || !TimeOnly.TryParse(to.Text, out b) || a == b) { MessageBox.Show("Укажите начало и конец интервала"); return; }
            if (MessageBox.Show($"Разрешить автоматически менять громкость?\n{p.Device} → {p.Volume}%\n" + (program ? path : $"{a:t} – {b:t}"), "BraBor", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            cfg.Rules.Add(new(p, path, a, b)); cfg.Save(); Go(5);
        }
        Add(Bar(list, from, to, B("Интервал", () => CreateRule(false)), B("Программа", () => CreateRule(true))));
        for (int j = 0; j < cfg.Rules.Count; j++)
        {
            var i = j; var r = cfg.Rules[i];
            Add(Row(r.Target.Name + " · " + r.Target.Volume + "%  " + (r.Program != "" ? Path.GetFileName(r.Program) : $"{r.From:t} – {r.Until:t}"), r.Target.Device + (overrides.Contains(r.Target.Id) ? " · пауза" : ""), Bar(B("Вверх", () => { if (i > 0) { cfg.Rules.RemoveAt(i); cfg.Rules.Insert(i - 1, r); cfg.Save(); Go(5); } }), B("Убрать", () => { cfg.Rules.RemoveAt(i); cfg.Save(); Go(5); }))));
        }
        Add(B("Возобновить", () => { overrides.Clear(); pending.Clear(); Go(5); }));
    }
}
