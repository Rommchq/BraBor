partial class Shell
{
    internal static string ChannelName(string name)
    {
        if(name.Contains("G435",StringComparison.OrdinalIgnoreCase))return "Logitech G435";
        if(name.Contains("fifine",StringComparison.OrdinalIgnoreCase))return "FIFINE";
        if(name.Contains("MAG 274Q",StringComparison.OrdinalIgnoreCase))return "MSI MAG 274Q";
        if(name.StartsWith("Realtek Digital Output"))return "Realtek Digital";
        return name;
    }
    static string AppName(int id,string display)
    {
        if(id==0)return "Системные звуки";
        if(!string.IsNullOrWhiteSpace(display)&&!display.StartsWith("@"))return display;
        using var process=Process.GetProcessById(id);
        var name=process.ProcessName;
        return name.ToLowerInvariant() switch
        {
            "shellexperiencehost"=>"Оболочка Windows","msedge"=>"Microsoft Edge",
            "chrome"=>"Google Chrome","steamwebhelper" or "steam"=>"Steam",
            "firefox"=>"Firefox","telegram"=>"Telegram",_=>char.ToUpperInvariant(name[0])+name[1..]
        };
    }

    internal sealed record Channel(string Key,string Name,string Detail,string Glyph,int Group,Func<float> Read,
        Action<float> Set,Func<bool> Muted,Action<bool> Toggle,Func<float> Peak,string Mic=null,int Pid=0,Action<float> Transient=null);
    sealed class AudioList:IDisposable
    {
        readonly List<IDisposable> handles=[];
        internal readonly List<Channel> Items=[];
        internal AudioList(Shell owner,bool compact)
        {
            try
            {
                foreach(var flow in new[]{DataFlow.Render,DataFlow.Capture})
                {
                    bool input=flow==DataFlow.Capture;
                    if(input&&compact)continue;
                    string primary="";
                    try{using var selected=owner.audio.GetDefaultAudioEndpoint(flow,Role.Multimedia);primary=selected.ID;}catch{}
                    var endpoints=owner.audio.EnumerateAudioEndPoints(flow,DeviceState.Active).ToArray();
                    handles.AddRange(endpoints);
                    foreach(var d in endpoints)
                    {
                        try
                        {
                            var id=d.ID;
                            bool main=primary==id;
                            var name=ChannelName(d.FriendlyName);
                            if(main||!compact)
                            {
                                var vol=d.AudioEndpointVolume;
                                string kind=input?"Микрофон":"Вывод";
                                Items.Add(new(id,name,kind+(main?" по умолчанию":""),input?"\uE720":name.Contains("G435")?"\uE7F6":"\uE767",main?0:2,
                                    ()=>vol.MasterVolumeLevelScalar,v=>{vol.MasterVolumeLevelScalar=v;},
                                    ()=>vol.Mute,m=>vol.Mute=m,()=>d.AudioMeterInformation.MasterPeakValue,input?id:null));
                            }
                            if(input)continue;
                            var collection=d.AudioSessionManager.Sessions;
                            for(int i=0;i<collection.Count;i++)
                            {
                                try
                                {
                                    var session=collection[i];handles.Add(session);
                                    if(session.State==NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateExpired)continue;
                                    int pid=(int)session.GetProcessID;
                                    bool extra=pid==0&&!main;
                                    if(extra&&compact)continue;
                                    var volume=session.SimpleAudioVolume;
                                    if(volume==null)continue;
                                    string app=AppName(pid,session.DisplayName);
                                    string key=id+session.GetSessionInstanceIdentifier;
                                    var appId=Discovery.Hash(id+"|"+session.GetSessionIdentifier);
                                    if(pid>0 && !owner.exit && !owner.ducked.ContainsKey(key) && owner.cfg.RememberVolumes && owner.restoredSessions.Add(key)&&owner.cfg.AppVolumes.TryGetValue(appId,out int level))
                                        volume.Volume=level/100f;
                                    void SetLevel(float v){
                                        volume.Volume=v;
                                        if(pid<=0||!owner.cfg.RememberVolumes)return;
                                        var saved=owner.cfg.AppVolumes;
                                        if(saved.Count<256||saved.ContainsKey(appId)){
                                            saved[appId]=(int)Math.Round(v*100);owner.saveLater.Start();
                                        }
                                    }
                                    Items.Add(new(key,app,main&&compact?"":name,
                                        pid==0?"\uE80F":"\uE8D6",extra?2:1,()=>volume.Volume,SetLevel,
                                        ()=>volume.Mute,m=>volume.Mute=m,()=>session.AudioMeterInformation.MasterPeakValue,null,pid,v=>volume.Volume=v));
                                }
                                catch(Exception e) when(e is ArgumentException or InvalidOperationException or COMException or System.ComponentModel.Win32Exception){}
                            }
                        }
                        catch(Exception e){Debug.WriteLine(e.Message);}
                    }
                }
            }
            catch(Exception e){Debug.WriteLine(e.Message);}
        }
        public void Dispose()
        {
            for(int i=handles.Count-1;i>=0;i--)try{handles[i].Dispose();}catch(COMException){}
            handles.Clear();
        }
    }

    internal sealed class Mixer:IDisposable
    {
        readonly Shell owner;
        readonly bool compact;
        readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(50)};
        readonly List<Action> ticks=[];
        readonly StackPanel channels=new();
        readonly StackPanel extras=new();
        readonly Expander other;
        internal readonly StackPanel Panel=new();
        AudioList audioList;
        long refresh;
        bool disposed;
        internal Mixer(Shell shell,bool small)
        {
            owner=shell;compact=small;
            Panel.Children.Add(channels);
            if(!small)
            {
                other=Disclosure("Другие выходы и микрофоны",extras);
                Panel.Children.Add(other);
            }
            Reload();
            timer.Tick+=(_,_)=>{
                if(!Panel.IsVisible)return;
                if(Environment.TickCount64>=refresh && !Panel.IsMouseCaptureWithin)Reload();
                foreach(var tick in ticks)tick();
            };
            Panel.IsVisibleChanged+=(_,_)=>{if(!disposed&&Panel.IsVisible)timer.Start();else timer.Stop();};
        }
        public void Dispose(){disposed=true;timer.Stop();ticks.Clear();audioList?.Dispose();audioList=null;}
        internal void Reload(bool force=false)
        {
            refresh=Environment.TickCount64+3200;
            var fresh=new AudioList(owner,compact);
            if(!force&&audioList!=null&&fresh.Items.Select(c=>(c.Key,c.Name,c.Group)).SequenceEqual(audioList.Items.Select(c=>(c.Key,c.Name,c.Group))))
            {fresh.Dispose();return;}
            ticks.Clear();channels.Children.Clear();extras.Children.Clear();
            audioList?.Dispose();audioList=fresh;
            for(int group=0;group<3;group++)
            {
                var list=fresh.Items.Where(x=>x.Group==group).OrderBy(x=>x.Mic!=null).ToArray();
                if(group==2)
                {
                    if(other!=null)other.Visibility=list.Length==0?Visibility.Collapsed:Visibility.Visible;
                    if(compact)continue;
                }
                var host=group==2?extras:channels;
                if(group==1)host.Children.Add(Caption(compact?"Приложения":"Микшер приложений"));
                if(list.Length==0)
                {
                    if(group!=2)host.Children.Add(T(group==0?"Нет основного устройства":"Запустите звук в приложении",13,Gray));
                    continue;
                }
                var stack=new StackPanel();
                host.Children.Add(new Border{Background=Card,CornerRadius=new(13),Padding=new(compact?12:16,4,compact?10:14,4),Child=stack,Margin=new(0,0,0,8)});
                foreach(var channel in list)
                {
                    if(group==2&&list.First(x=>(x.Mic==null)==(channel.Mic==null))==channel)
                        stack.Children.Add(Caption(channel.Mic==null?"Воспроизведение":"Микрофоны"));
                    if(stack.Children.Count>0)stack.Children.Add(new Border{Height=1,Background=Line});
                    stack.Children.Add(Control(channel));
                }
            }
        }
        internal FrameworkElement Control(Channel c)
        {
            var grid=new Grid{Margin=new(0,compact?4:8,0,compact?4:8)};
            foreach(var width in new[]{new GridLength(compact?1:1.05,GridUnitType.Star),new GridLength(1,GridUnitType.Star),new GridLength(49),new GridLength(36)})
                grid.ColumnDefinitions.Add(new ColumnDefinition{Width=width});
            void Put(UIElement el,int col){Grid.SetColumn(el,col);grid.Children.Add(el);}
            var left=new DockPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new(0,0,10,0)};
            FrameworkElement badge=(FrameworkElement)AppIcon(c.Pid,compact?16:20)??Glyph(c.Glyph,compact?15:18,c.Group==0?Mint:Gray);
            badge.Margin=new(0,0,compact?8:13,0);left.Children.Add(badge);
            var text=new StackPanel{ToolTip=c.Name+"\n"+c.Detail};
            var label=T(c.Name,compact?13:15);label.FontWeight=FontWeights.Medium;label.Margin=new(0,1,0,1);
            label.TextWrapping=TextWrapping.NoWrap;label.TextTrimming=TextTrimming.CharacterEllipsis;
            text.Children.Add(label);
            if(c.Detail!=""&&(!compact||c.Group!=0))
            {
                var sub=T(c.Detail,12,Gray);sub.Margin=new(0,1,0,0);sub.TextWrapping=TextWrapping.NoWrap;sub.TextTrimming=TextTrimming.CharacterEllipsis;
                text.Children.Add(sub);
            }
            if(c.Mic!=null)
            {
                bool bound=owner.cfg.Mic==c.Mic&&owner.registered;
                var bind=B(bound?"Снять Ctrl + Alt + M":"Назначить Ctrl + Alt + M",()=>owner.BindMic(bound?null:c.Mic));
                bind.Padding=new(7,3,7,3);bind.FontSize=12;bind.MinHeight=25;bind.HorizontalAlignment=HorizontalAlignment.Left;
                bind.Foreground=bound?Mint:Gray;text.Children.Add(bind);
            }
            var meter=new PeakLine{Width=compact?28:60};
            DockPanel.SetDock(meter,Dock.Right);left.Children.Add(meter);
            left.Children.Add(text);Put(left,0);
            var slider=new Slider{Minimum=0,Maximum=100,IsMoveToPointEnabled=true,IsSnapToTickEnabled=true,TickFrequency=1,VerticalAlignment=VerticalAlignment.Center};
            System.Windows.Automation.AutomationProperties.SetName(slider,"Громкость · "+c.Name+" "+c.Detail);

            var rail=new Grid{Height=40,VerticalAlignment=VerticalAlignment.Center};
            rail.Children.Add(slider);Put(rail,1);
            var pct=T("",compact?13:14,White);pct.TextAlignment=TextAlignment.Center;Put(pct,2);
            var mute=IconButton("","",()=>{});Put(mute,3);
            bool updating=false;bool? last=null; mute.Click+=(_,_)=>Change(()=>c.Toggle(!c.Muted()));
            void Poll()
            {
                if(!grid.IsEnabled)return;
                updating=true;
                try
                {
                    if(!slider.IsMouseCaptureWithin)slider.Value=Math.Round(c.Read()*100);
                    var off=c.Muted();
                    pct.Text=$"{slider.Value:0}%";
                    if(last!=off)
                    {
                        last=off;
                        var title=(off?"Включить звук · ":"Отключить звук · ")+c.Name;
                        mute.ToolTip=title;System.Windows.Automation.AutomationProperties.SetName(mute,title);
                        mute.Content=Glyph(off?"\uE74F":c.Mic!=null?"\uE720":"\uE767",16,off?Peach:Mint);
                        slider.Opacity=off?.5:1;
                    }
                    try{meter.Push(off?0:c.Peak());}catch{meter.Push(0);}
                }
                catch{grid.IsEnabled=false;pct.Text="—";refresh=0;}
                finally{updating=false;}
            }
            void Change(Action change)
            {
                try{change();Poll();}
                catch{grid.IsEnabled=false;refresh=0;owner.Toast("Канал звука недоступен");}
            }
            long lastSet=0;
            void SetVolume(){
                lastSet=Environment.TickCount64;
                Change(()=>c.Set((float)slider.Value/100));
            }
            slider.ValueChanged+=(_,_)=>{
                if(updating)return;
                pct.Text=$"{slider.Value:0}%";
                if(!slider.IsMouseCaptured||Environment.TickCount64-lastSet>=16)SetVolume();
            };
            slider.LostMouseCapture+=(_,_)=>{if(!disposed&&grid.IsEnabled)SetVolume();};
            ticks.Add(Poll);Poll();
            return grid;
        }
    }
}
