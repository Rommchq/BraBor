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
            if(msg==0x312 && id==89){ToggleOverlay();handled=true;}
            if(msg==0x312 && id.ToInt32() is >=81 and <=83){
                if(id==81)Reveal();
                if(id==82)ShowTray();
                if(id==83){Reveal();Go(4);}
                handled=true;
            }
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
        for(int i=0;i<3;i++)BindAction(i,cfg.Keys[i]);
        Closed += (_, _) => { for(int i=0;i<3;i++)if(bound[i])UnregisterHotKey(hwnd,81+i); if (registered) UnregisterHotKey(hwnd, 71); };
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
        var refresh=IconButton("\uE72C","Обновить",()=>{});
        var feedback=T("",12,Gray);feedback.Margin=new(14,0,0,0);
        var selector=new StackPanel();selector.Children.Add(Outputs());
        refresh.Click+=async(_,_)=>{
            refresh.IsEnabled=false;feedback.Text="Поиск устройств…";
            await Task.Delay(150);
            if(mainMixer!=mixer)return;
            try{
                mixer.Reload(true);selector.Children.Clear();selector.Children.Add(Outputs());
                feedback.Text="Обновлено в "+DateTime.Now.ToString("HH:mm:ss");
            }catch{feedback.Text="Проверьте аудиоустройства";}
            finally{refresh.IsEnabled=true;}
        };
        Add(Toolbar("Вывод звука",B("Микшер в трее",ShowTray,true),refresh));
        Add(Bar(selector,feedback));Add(Caption("Основные устройства"));
        Add(mixer.Panel);
        AudioTools();
        Add(Bar(B("Параметры звука",()=>Open("ms-settings:sound")),B("Микшер Windows",()=>Open("ms-settings:apps-volume"))));
    }

}
