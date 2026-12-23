partial class Shell
{
    readonly Dictionary<string,(float original,float applied)> ducked=[];
    readonly HashSet<string> overridesDuringSpeech=[];
    long speechUntil,refreshSessions;
    readonly DispatcherTimer speechTimer=new(){Interval=TimeSpan.FromMilliseconds(400)};
    void StartAudioRules()
    {
        speechTimer.Tick+=(_,_)=>AudioTick(false);
        if(cfg.Speech||cfg.RememberVolumes)speechTimer.Start();

    }
    void AudioTick(bool stopping)
    {
        long now=Environment.TickCount64;
        if(!stopping&&cfg.Speech){
            try{
                using var mic=audio.GetDefaultAudioEndpoint(DataFlow.Capture,Role.Multimedia);
                if(!mic.AudioEndpointVolume.Mute&&mic.AudioMeterInformation.MasterPeakValue>.075f)speechUntil=now+1800;
            }catch{}
        }
        bool active=!stopping&&cfg.Speech&&now<speechUntil;
        if(!active)overridesDuringSpeech.Clear();
        if(!active&&ducked.Count==0&&(stopping||!cfg.RememberVolumes||now<refreshSessions))return;
        if(active&&now<refreshSessions&&ducked.Count!=0)return;
        refreshSessions=now+(active?1400:4500);
        using var list=new AudioList(this,true);
        var apps=list.Items.Where(c=>c.Pid>0).ToArray();
        if(restoredSessions.Count>512)restoredSessions.IntersectWith(apps.Select(x=>x.Key));
        foreach(var c in apps){
            try{
                float level=c.Read();
                if(ducked.TryGetValue(c.Key,out var old)){
                    bool manual=Math.Abs(level-old.applied)>.005;
                    if(manual)overridesDuringSpeech.Add(c.Key);
                    if(!manual&&!active)c.Transient(old.original);
                    if(manual||!active)ducked.Remove(c.Key);
                }
                else if(active&&level>.01&&!overridesDuringSpeech.Contains(c.Key)&&
                    cfg.MusicApps.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).Contains(c.Name,StringComparer.OrdinalIgnoreCase)){
                    c.Transient(level*.3f);ducked[c.Key]=(level,level*.3f);
                }
            }catch(COMException){}
        }
        if(!active)foreach(var key in ducked.Keys.Where(k=>!apps.Any(c=>c.Key==k)).ToArray())ducked.Remove(key);
    }
    void SpeechControls()
    {
        var names=Box(cfg.MusicApps,220);
        var speech=new CheckBox{IsChecked=cfg.Speech,Content="Приглушать до 30% при разговоре",Foreground=White,Margin=new(0,8,0,8)};
        Add(speech);
        Add(Bar(names,B("Сохранить",()=>{
            cfg.MusicApps=names.Text.Trim();cfg.Speech=speech.IsChecked==true&&cfg.MusicApps.Length>0;
            speech.IsChecked=cfg.Speech;cfg.Save();UpdateRules();Toast("Настройки звука сохранены");
        })));
        Add(T("Имена из микшера через запятую. Учитывается уровень основного микрофона Windows, пока он используется.",12,Gray));
    }
    void UpdateRules()
    {
        if(cfg.Speech||cfg.RememberVolumes)speechTimer.Start();
        else {speechTimer.Stop();AudioTick(true);}
    }

    static readonly string[] actions=["Открыть Brenido","Микшер в трее","Открыть подсветку"];
    readonly bool[] bound=new bool[3];
    void BindAction(int index,int key)
    {
        if(bound[index])UnregisterHotKey(hwnd,81+index);
        bound[index]=key>0&&RegisterHotKey(hwnd,81+index,0x4003,(uint)key);
    }
    void Shortcuts()
    {
        Group("Горячие клавиши",()=>{
            for(int i=0;i<3;i++){
                int id=i;
                var combo=new ComboBox{Width=158,Padding=new(6)};
                combo.Items.Add("Не назначено");
                for(int letter=65;letter<=90;letter++)combo.Items.Add("Ctrl + Alt + "+(char)letter);
                combo.SelectedIndex=cfg.Keys[id]==0?0:cfg.Keys[id]-64;
                combo.SelectionChanged+=(_,_)=>{
                    int key=combo.SelectedIndex==0?0:64+combo.SelectedIndex;
                    BindAction(id,key);
                    if(key!=0&&!bound[id]){combo.SelectedIndex=0;MessageBox.Show("Сочетание занято.");return;}
                    cfg.Keys[id]=key;cfg.Save();
                };
                Add(Row(actions[i],cfg.Keys[i]!=0&&!bound[i]?"Сочетание занято":"",combo));
            }
        });
    }
}
