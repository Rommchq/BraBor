partial class Shell
{
    // Private Windows interface. Fall back to the Windows sound panel on unsupported builds.
    [ComImport,Guid("F8679F50-850A-41CF-9C72-430F290290C8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioPolicy
    {
        void Slot0();void Slot1();void Slot2();void Slot3();void Slot4();
        void Slot5();void Slot6();void Slot7();void Slot8();void Slot9();
        void SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id,Role role);
    }
    void SwitchOutput(string id)
    {
        if(string.IsNullOrEmpty(id))return;
        try{
            using var dev=audio.GetDevice(id);
            if(dev.State!=DeviceState.Active||dev.DataFlow!=DataFlow.Render)throw new IOException();
            using var old=audio.GetDefaultAudioEndpoint(DataFlow.Render,Role.Console);
            var policy=(IAudioPolicy)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9"),true));
            try{
                policy.SetDefaultEndpoint(id,Role.Console);
                try{policy.SetDefaultEndpoint(id,Role.Multimedia);}
                catch{policy.SetDefaultEndpoint(old.ID,Role.Console);throw;}
            }finally{Marshal.ReleaseComObject(policy);}
            mainMixer?.Reload(true);popupMixer?.Reload(true);
        }catch{Toast("Выберите устройство в параметрах звука Windows");}
    }
    ComboBox Outputs(bool fallback=false)
    {
        var list=new ComboBox{MinWidth=150,MaxWidth=258,Padding=new(6),VerticalAlignment=VerticalAlignment.Center};
        if(fallback)list.Items.Add(new ComboBoxItem{Content="Не переключать",Tag=""});
        try{
            string selected=cfg.Fallback;
            if(!fallback){using var def=audio.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia);selected=def.ID;}
            foreach(var d in audio.EnumerateAudioEndPoints(DataFlow.Render,DeviceState.Active))using(d){
                if(fallback&&d.FriendlyName.Contains("G435"))continue;
                var name=ChannelName(d.FriendlyName);
                var kind=name switch{"Logitech G435"=>"Наушники","FIFINE"=>"Разъём FIFINE","MSI MAG 274Q"=>"Монитор","Realtek Digital"=>"Цифровой выход",_=>""};
                string text=kind==""?name:kind=="Разъём FIFINE"?kind:kind+" · "+name;
                var entry=new ComboBoxItem{Content=text,Tag=d.ID,ToolTip=d.FriendlyName};
                list.Items.Add(entry);
                if(d.ID==selected)list.SelectedItem=entry;
            }
        }catch{list.IsEnabled=false;}
        if(fallback&&list.SelectedIndex<0)list.SelectedIndex=0;
        list.SelectionChanged+=(_,_)=>{
            if(list.SelectedItem is not ComboBoxItem item)return;
            if(fallback){cfg.Fallback=(string)item.Tag;cfg.Save();}
            else SwitchOutput((string)item.Tag);
        };
        return list;
    }
    bool g435Online;
    int disconnected;
    void CheckFallback(Battery headset)
    {
        if(headset?.Fresh!=null){g435Online=true;disconnected=0;return;}
        if(!g435Online||cfg.Fallback==""||headset?.Status!="Нет радиосвязи"||++disconnected<2)return;
        g435Online=false;
        try{
            using var output=audio.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia);
            if(output.FriendlyName.Contains("G435"))SwitchOutput(cfg.Fallback);
        }catch{}
    }
    static Image AppIcon(int pid,int size)
    {
        if(pid<=0)return null;
        try{
            using var p=Process.GetProcessById(pid);
            var file=p.MainModule?.FileName;
            if(file==null||file.StartsWith(@"\\"))return null;
            using var icon=System.Drawing.Icon.ExtractAssociatedIcon(file);
            if(icon==null)return null;
            var bitmap=Imaging.CreateBitmapSourceFromHIcon(icon.Handle,Int32Rect.Empty,System.Windows.Media.Imaging.BitmapSizeOptions.FromWidthAndHeight(size,size));
            bitmap.Freeze();return new Image{Source=bitmap,Height=size,Width=size};
        }catch{return null;}
    }
    readonly HashSet<string> restoredSessions=[];
    void AudioTools()
    {

        Group("Автоматизация звука",()=>{
            Add(Row("Если G435 выключены","После двух проверок связи",Outputs(true)));
            var remember=new CheckBox{IsChecked=cfg.RememberVolumes,Content="Запоминать громкость приложений",Foreground=White,Margin=new(0,8,0,10)};
            remember.Click+=(_,_)=>{cfg.RememberVolumes=remember.IsChecked==true;cfg.Save();UpdateRules();};
            Add(Bar(remember,B("Сбросить",()=>{cfg.AppVolumes.Clear();cfg.Save();})));
            SpeechControls();
        });
        Group("Эквалайзер · экспорт для Equalizer APO",()=>{
            var levels=new Slider[8];int[] hz=[63,125,250,500,1000,2000,4000,8000];
            var eq=new System.Windows.Controls.Primitives.UniformGrid{Columns=8};
            for(int i=0;i<8;i++){
                var stack=new StackPanel{HorizontalAlignment=HorizontalAlignment.Center};
                var label=T("0 дБ",12,Mint);
                var slider=levels[i]=new Slider{Orientation=Orientation.Vertical,Height=118,Minimum=-12,Maximum=12,TickFrequency=1,IsSnapToTickEnabled=true};
                slider.ValueChanged+=(_,_)=>label.Text=slider.Value+" дБ";
                stack.Children.Add(label);stack.Children.Add(slider);stack.Children.Add(T(hz[i]+" Гц",12));eq.Children.Add(stack);
            }
            void Set(int[] a){for(int i=0;i<8;i++)levels[i].Value=a[i];}
            Add(eq);
            Add(Bar(B("Ровно",()=>Set(new int[8])),B("Бас",()=>Set([6,4,2,0,0,0,0,0])),
                B("Голос",()=>Set([-3,-2,-1,1,3,4,2,0])),B("Экспорт",()=>{
                    var file=new Microsoft.Win32.SaveFileDialog{FileName="Brenido-EQ.txt",Filter="Equalizer APO|*.txt"};
                    if(file.ShowDialog(this)!=true)return;
                    try{File.WriteAllText(file.FileName,"Preamp: "+(-Math.Max(0,levels.Max(s=>s.Value)))+" dB\nGraphicEQ: "+string.Join("; ",hz.Select((h,i)=>h+" "+levels[i].Value)));}
                    catch(Exception e){MessageBox.Show(e.Message);}
                },true)));
            Add(T("Для применения подключите сохранённый файл в Equalizer APO.",12,Gray));
        });
    }
}
