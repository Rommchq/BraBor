record Scene(string Name,string Hex,int Level,byte Mode,byte Speed,int PeriodMs=0,byte Floor=6,byte Curve=50)
{
    internal static readonly Scene[] BuiltIn=[
        new("Сирень","#8A2BE2",100,1,5),new("Лагуна","#00FFFF",100,2,5),new("Рассвет","#FC4602",80,2,8),
        new("Север","#00FFFF",80,4,8),new("Спектр","#FF5DA8",100,6,5),new("Ночь","#FF8800",12,1,5)
    ];
    internal int Duration=>PeriodMs==0?Strip.Duration(Speed):PeriodMs;
    internal bool Valid=>Name?.Trim().Length is >0 and <=24 && Hex?.Length==7 && Hex[0]=='#' &&
        Hex.Skip(1).All(Uri.IsHexDigit) && Level is >=0 and <=100 && Mode is 1 or 2 or 4 or 6 or 7 or 8 or 9 && Speed<=9 && PeriodMs is 0 or >=1500 and <=15000 && Floor<=95 && Curve<=100;
}
record Strip(uint Rgb,byte Mode=1,byte Speed=5,byte Brightness=255,int PeriodMs=0,byte Floor=6,byte Curve=50)
{
    internal bool Valid=>Rgb<=0xffffff && Mode is 1 or 2 or 4 or 6 or 7 or 8 or 9 && Speed<=9 && PeriodMs is 0 or >=1500 and <=15000 && Floor<=95 && Curve<=100;
    internal static Strip From(Color scaled,byte mode=1,byte speed=5,int level=100)
    {
        if(level is <0 or >100)throw new ArgumentOutOfRangeException();
        if(level==0 || scaled==Colors.Black)return new(0);
        return new(NativeRam.Pack(scaled),mode,speed,mode is 4 or 6?(byte)Math.Round(level*2.55):byte.MaxValue);
    }
    [System.Text.Json.Serialization.JsonIgnore]
    internal Color Color=>System.Windows.Media.Color.FromRgb((byte)Rgb,(byte)(Rgb>>8),(byte)(Rgb>>16));
    internal static int Duration(byte speed)=>speed switch{<=2=>2500,<=5=>4000,_=>6500};
    internal static double Now=>Environment.TickCount64/1000d;
    internal Color At(double seconds,int zone=0)
    {
        if(!Valid)throw new InvalidDataException("Проверьте эффект");
        if(Mode==1)return Color;
        double period=(PeriodMs==0?Duration(Speed):PeriodMs)/1000d;
        if(Mode is 2 or 7 or 8 or 9)
        {
            double phase0=seconds/period-(Mode==9?zone*.19:0);
            double t=phase0-Math.Floor(phase0);
            double v=1-2*Math.Min(t,1-t);
            double smooth=(1+Math.Cos(2*Math.PI*t))*.5;
            if(Curve<=50)v+=(smooth-v)*Curve/50;
            else v=smooth+(smooth*smooth*(3-2*smooth)-smooth)*(Curve-50)/50;
            if(Mode==7)v=Math.Pow(v,3)+.72*Math.Exp(-Math.Pow((t-.36)*10,2));
            if(Mode==8)v=.63+.19*Math.Sin(6*Math.PI*t)+.12*Math.Sin(14*Math.PI*t)+.06*Math.Cos(24*Math.PI*t);
            double min=Floor==6?15/255d:Floor/100d;
            double k=min+(1-min)*Math.Clamp(v,0,1);
            byte Scale(byte value)=>(byte)Math.Round(value*k);
            return Color.FromRgb(Scale(Color.R),Scale(Color.G),Scale(Color.B));
        }
        // Cycle moves together, wave offsets successive headers.
        double phase=Mode==4?seconds/(PeriodMs==0?2*period:period):seconds/period-zone/3.0;
        double pos=(phase-Math.Floor(phase))*6;
        byte Channel(double shift)
        {
            var h=(pos+shift)%6;
            return (byte)Math.Round(Brightness*Math.Clamp(Math.Abs(h-3)-1,0,1));
        }
        return Color.FromRgb(Channel(0),Channel(4),Channel(2));
    }
}

partial class Shell
{
    static readonly (byte Id,string Title)[] effectTypes=[
        (1,"Постоянный"),(2,"Дыхание"),(7,"Пульс"),(8,"Свеча"),(9,"Прилив"),(4,"Спектр"),(6,"Волна")];
    static string EffectsName(byte mode)=>effectTypes.FirstOrDefault(e=>e.Id==mode).Title??"Цвет";
    sealed class EffectSelection
    {
        internal byte Mode=1,Speed=5,Floor=6,Curve=50;
        internal int Period=4000;
        internal Action Changed,PickCurrent;
        internal Strip Output(Color c,int level){
            var strip=Strip.From(c,Mode,Speed,level);
            return strip.Mode==1?strip:strip with {PeriodMs=Period,Floor=Floor,Curve=Curve};
        }
    }
    EffectSelection Effects(TextBox hex,Slider level)
    {
        var selection=new EffectSelection{Mode=cfg.Effect,Speed=cfg.Speed,Period=cfg.PeriodMs,Floor=cfg.Floor,Curve=cfg.Curve};
        var modes=Bar();var list=Bar();var custom=Bar();var name=Box("",160);
        var detail=T("",13,Mint);
        Slider Control(double min,double max,double tick,double value)=>new(){Minimum=min,Maximum=max,TickFrequency=tick,IsSnapToTickEnabled=true,Value=value,Width=205};
        var period=Control(1.5,15,.5,selection.Period/1000d);
        var floor=Control(0,95,1,selection.Floor);var curve=Control(0,100,1,selection.Curve);
        var speedText=T("",13,Mint);speedText.Width=70;
        var minText=T("",13,Mint);minText.Width=70;
        var curveText=T("",13,Mint);curveText.Width=70;
        var speedRow=Row("Длительность цикла","",Bar(period,speedText));
        var minRow=Row("Минимум яркости","0% — полное затухание",Bar(floor,minText));
        var curveRow=Row("Плавность","От линейного перехода до мягкой волны",Bar(curve,curveText));
        var note=T("",12,Gray);
        bool changing=false;
        var buttons=new List<(Scene item,Button button)>();
        void Details(){
            speedText.Text=$"  {period.Value:0.#} с";minText.Text=$"  {floor.Value:0}%";curveText.Text=$"  {curve.Value:0}%";
            var title="Свой цвет";
            foreach(var (s,b) in buttons){
                bool match=s.Hex.Equals(hex.Text,StringComparison.OrdinalIgnoreCase)&&s.Level==(int)level.Value&&s.Mode==selection.Mode&&
                    (s.Mode==1||s.Duration==selection.Period&&s.Floor==selection.Floor&&s.Curve==selection.Curve);
                b.Background=match?Paint("#51545B"):Paint("#303237");
                if(match)title=s.Name;
            }
            detail.Text=$"{title}   ·   {EffectsName(selection.Mode)}   ·   {level.Value:0}%"+(selection.Mode==1?"":$"   ·   {period.Value:0.#} с");
        }
        void Changed(){
            if(changing)return;
            selection.Period=(int)Math.Round(period.Value*1000);selection.Floor=(byte)floor.Value;selection.Curve=(byte)curve.Value;
            Details();selection.Changed?.Invoke();
        }
        void Draw(){
            modes.Children.Clear();
            foreach(var (id,title) in effectTypes){
                var button=B(title,()=>{selection.Mode=id;Draw();Changed();},selection.Mode==id);
                button.Padding=new(10,8,10,8);modes.Children.Add(button);
            }
            speedRow.Visibility=selection.Mode==1?Visibility.Collapsed:Visibility.Visible;
            minRow.Visibility=selection.Mode is 2 or 7 or 8 or 9?Visibility.Visible:Visibility.Collapsed;
            curveRow.Visibility=selection.Mode is 2 or 7 or 9?Visibility.Visible:Visibility.Collapsed;
            note.Text=selection.Mode is 4 or 6?"Спектр и волна используют все цвета. Индикатор мыши остаётся одноцветным.":"";
            note.Visibility=note.Text==""?Visibility.Collapsed:Visibility.Visible;
            Details();
        }
        void Choose(Scene s){
            changing=true;
            selection.Mode=s.Mode;selection.Speed=s.Speed;hex.Text=s.Hex;level.Value=s.Level;
            period.Value=s.Duration/1000d;floor.Value=s.Floor;curve.Value=s.Curve;
            changing=false;Draw();Changed();
        }
        void Rebuild(){
            list.Children.Clear();custom.Children.Clear();buttons.Clear();
            foreach(var s in Scene.BuiltIn.Concat(cfg.Scenes)){
                var button=B("",()=>Choose(s));
                button.Padding=new(11,5,11,5);
                button.Content=Bar(new Border{Background=Paint(s.Hex),Width=12,Height=12,CornerRadius=new(6),VerticalAlignment=VerticalAlignment.Center,Margin=new(0,0,8,0)},T(s.Name));
                button.ToolTip=$"{s.Hex} · {EffectsName(s.Mode)} · {s.Level}%";
                System.Windows.Automation.AutomationProperties.SetName(button,s.Name);
                list.Children.Add(button);buttons.Add((s,button));
            }
            foreach(var s in cfg.Scenes)custom.Children.Add(B(s.Name+"  ×",()=>{cfg.Scenes.Remove(s);cfg.Save();Rebuild();Details();}));
        }
        period.ValueChanged+=(_,_)=>Changed();curve.ValueChanged+=(_,_)=>Changed();floor.ValueChanged+=(_,_)=>Changed();
        level.ValueChanged+=(_,_)=>Changed();
        hex.TextChanged+=(_,_)=>{if(Valid(hex.Text)&&selection.Mode is 4 or 6&&!changing){selection.Mode=1;Draw();}Changed();};
        selection.PickCurrent=()=>{if(selection.Mode is 4 or 6){selection.Mode=1;Draw();}Changed();};
        Rebuild();Draw();
        Add(Toolbar("Пресеты",detail));Add(list);Add(Caption("Эффект"));Add(modes);Add(note);
        Add(speedRow);Add(minRow);Add(curveRow);
        Group("Мои пресеты",()=>{
            var status=T("",13,Gray);
            Add(Bar(T("Название   "),name,B("Сохранить",()=>{
                var s=new Scene(name.Text.Trim(),hex.Text,(int)Math.Round(level.Value),selection.Mode,selection.Speed,selection.Period,selection.Floor,selection.Curve);
                if(!s.Valid){status.Text="Проверьте название и цвет";return;}
                if(Scene.BuiltIn.Concat(cfg.Scenes).Any(x=>string.Equals(x.Name,s.Name,StringComparison.OrdinalIgnoreCase))){status.Text="Название уже занято";return;}
                if(cfg.Scenes.Count>=12){status.Text="Можно сохранить 12 пресетов";return;}
                cfg.Scenes.Add(s);cfg.Save();name.Clear();status.Text="Сохранено";Rebuild();Details();
            },true),status));Add(custom);
        });
        return selection;
    }
}
