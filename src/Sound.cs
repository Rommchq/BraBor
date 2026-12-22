partial class Shell
{
    [DllImport("user32")] static extern bool RegisterHotKey(IntPtr hwnd, int id, uint mod, uint key);
    [DllImport("user32")] static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    IntPtr hwnd; bool registered;
    void SetupKeys()
    {
        hwnd = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(hwnd).AddHook((IntPtr h, int msg, IntPtr id, IntPtr data, ref bool handled) =>
        {
            if (msg == 0x312 && id == 71 && cfg.Mic != null)
            {
                try
                {
                    using var mic = audio.GetDevice(cfg.Mic);
                    if (mic.State == DeviceState.Active && mic.DataFlow == DataFlow.Capture) mic.AudioEndpointVolume.Mute = !mic.AudioEndpointVolume.Mute;
                    else Toast("Выбранный вход отключён");
                }
                catch { Toast("Нет доступа к выбранному входу"); }
                handled = true;
            }
            return IntPtr.Zero;
        });
        if (cfg.Mic != null) registered = RegisterHotKey(hwnd, 71, 0x4003, 77);
        Closed += (_, _) => { if (registered) UnregisterHotKey(hwnd, 71); };
    }
    void BindMic(string id)
    {
        if (registered) UnregisterHotKey(hwnd, 71);
        registered = id != null && RegisterHotKey(hwnd, 71, 0x4003, 77);
        if (id != null && !registered) MessageBox.Show("Ctrl + Alt + M занято. Освободите сочетание и повторите.");
        cfg.Mic = registered ? id : null; cfg.Save(); Go(2);
    }
    List<Action> meters=[];
    Mixer mainMixer;
    void DisposeAudio()
    {
        meters.Clear();
        mainMixer?.Dispose();
        mainMixer=null;
    }
    void Sound()
    {
        var mixer=mainMixer=new Mixer(this,false);
        Add(Toolbar("Основные устройства",B("Микшер в трее",ShowTray,true),
            IconButton("\uE72C","Обновить",()=>mixer.Reload(true))));
        Add(mixer.Panel);
        Add(Bar(B("Параметры звука",()=>Open("ms-settings:sound")),B("Микшер Windows",()=>Open("ms-settings:apps-volume"))));
    }

    void Profiles()
    {
        var name = Box("Работа", 150); var value = Box("40", 60); var outputs = new ComboBox { MinWidth = 220, MaxWidth = 390, Margin = new(0, 4, 8, 4), Padding = new(6) };
        foreach (var d in audio.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)) using (d) outputs.Items.Add(new ComboBoxItem { Content = ChannelName(d.FriendlyName), ToolTip = d.FriendlyName, Tag = d.ID });
        outputs.Items.Insert(0, new ComboBoxItem { Content = "Не менять звук", Tag = "" }); outputs.SelectedIndex = 0;
        var bright = Box("", 62); var contrast = Box("", 62); var rgb = Box("", 100);
        Add(Toolbar("Новый профиль",B("Работа", () => { name.Text = "Работа"; value.Text = "40"; bright.Text = contrast.Text = rgb.Text = ""; }), B("Игра", () => { name.Text = "Игра"; value.Text = "55"; bright.Text = contrast.Text = rgb.Text = ""; }), B("Ночь", () => { name.Text = "Ночь"; value.Text = "15"; contrast.Text="";bright.Text=verified.ContainsKey(16)?"20":""; rgb.Text = "#000000"; })));
        Add(Row("Название","",name));
        value.IsEnabled=false;
        outputs.SelectionChanged+=(_,_)=>value.IsEnabled=outputs.SelectedIndex>0;
        Add(Row("Звук","",Bar(outputs,value,T("%"))));
        Group("Монитор и подсветка",()=>{
            Add(Row("Яркость и контраст","После проверки монитора",Bar(T("Яркость  "),bright,T("Контраст  "),contrast)));
            Add(Row("Цвет корпуса","Оставьте поле пустым, чтобы сохранить цвет",Bar(rgb,B("Текущий цвет",()=>rgb.Text=cfg.Hex))));
        });
        void Save() { cfg.Save(); Go(5); }
        Add(Bar(B("Создать профиль", async () =>
        {
            if (outputs.SelectedItem is not ComboBoxItem item || !int.TryParse(value.Text, out int n) || n < 0 || n > 100 || name.Text.Trim() == "") { MessageBox.Show("Нужны имя, выход и громкость 0–100."); return; }
            try
            {
                uint? Param(byte k, string text)
                {
                    if (text == "") return null;
                    if (!verified.ContainsKey(k) || !uint.TryParse(text, out uint v) || v > 100) throw new IOException("Проверьте монитор и введите 0–100.");
                    return v;
                }
                var a = Param(16, bright.Text); var c = Param(18, contrast.Text);
                var light = rgb.Text == "" ? null : await FindLight();
                if (rgb.Text != "" && (!Valid(rgb.Text) || light == null)) throw new IOException("Нужен доступный корпус и цвет #RRGGBB.");
                if ((string)item.Tag == "" && a == null && c == null && light == null) throw new IOException("Выберите хотя бы один параметр.");
                cfg.Profiles.Add(new(name.Text, (string)item.Tag, (item.ToolTip??item.Content).ToString(), n, a != null ? verified[16] : c != null ? verified[18] : null, a, c, light, rgb.Text == "" ? null : rgb.Text)); Save();
            }
            catch (Exception e) { MessageBox.Show(e.Message); }
        }, true)));
        if (revert.Count > 0) Add(B("Отменить применённое", UndoProfile));
        if (retry.Count > 0) Add(B("Повторить ошибки", () => Apply(failedPreset, true)));
        for (int j = 0; j < cfg.Profiles.Count; j++)
        {
            int i = j; var p = cfg.Profiles[i]; var edit = Box(p.Name, 108);
            Add(Row(p.Device, Summary(p), Bar(edit, B("Сохранить имя", () => { if (edit.Text.Trim() != "") { cfg.Profiles[i] = p with { Name = edit.Text }; cfg.Rules = cfg.Rules.Select(r => r.Target == p ? r with { Target = cfg.Profiles[i] } : r).ToList(); Save(); } }), B("Копия", () => { cfg.Profiles.Add(p with { Name = p.Name + " · копия" }); Save(); }), B("Применить", () => Apply(p), true), B("×", () => { if (MessageBox.Show("Удалить " + p.Name + " и связанные правила?", "BraBor", MessageBoxButton.YesNo) == MessageBoxResult.Yes) { cfg.Rules.RemoveAll(r => r.Target == p); cfg.Profiles.RemoveAt(i); Save(); } }))));
        }
        Group("Правила громкости",RuleEditor);
    }
}
