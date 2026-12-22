record Scene(string Name,string Hex,int Level,byte Mode,byte Speed)
{
    internal static readonly Scene[] BuiltIn=[
        new("Сирень","#8A2BE2",100,1,5),new("Лагуна","#00FFFF",100,2,5),new("Рассвет","#FC4602",80,2,8),
        new("Север","#00FFFF",80,4,8),new("Спектр","#FF5DA8",100,6,5),new("Ночь","#FF8800",12,1,5)
    ];
    internal bool Valid=>Name?.Trim().Length is >0 and <=24 && Hex?.Length==7 && Hex[0]=='#' &&
        Hex.Skip(1).All(Uri.IsHexDigit) && Level is >=0 and <=100 && Mode is 1 or 2 or 4 or 6 && Speed<=9;
}
record Strip(uint Rgb,byte Mode=1,byte Speed=5,byte Brightness=255)
{
    internal bool Valid=>Rgb<=0xffffff && Mode is 1 or 2 or 4 or 6 && Speed<=9;
    internal static Strip From(Color scaled,byte mode=1,byte speed=5,int level=100)
    {
        if(level is <0 or >100)throw new ArgumentOutOfRangeException();
        if(level==0 || scaled==Colors.Black)return new(0);
        return new(NativeRam.Pack(scaled),mode,speed,mode is 4 or 6?(byte)Math.Round(level*2.55):byte.MaxValue);
    }
    [System.Text.Json.Serialization.JsonIgnore]
    internal Color Color=>System.Windows.Media.Color.FromRgb((byte)Rgb,(byte)(Rgb>>8),(byte)(Rgb>>16));
    internal static double Now=>Environment.TickCount64/1000d;
    internal Color At(double seconds,int zone=0)
    {
        if(!Valid)throw new InvalidDataException("Проверьте эффект");
        if(Mode==1)return Color;
        double period=Speed switch{<=2=>2.5, <=5=>4, _=>6.5};
        if(Mode==2)
        {
            double k=(135+120*Math.Cos(2*Math.PI*seconds/period))/255;
            byte Scale(byte value)=>(byte)Math.Round(value*k);
            return Color.FromRgb(Scale(Color.R),Scale(Color.G),Scale(Color.B));
        }
        // Cycle moves together, wave offsets successive headers.
        double phase=Mode==4?seconds/(2*period):seconds/period-zone/3.0;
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
    sealed class EffectSelection
    {
        internal byte Mode=1,Speed=5;
        internal Action Apply,Changed;
        internal Strip Output(Color c,int level)=>Strip.From(c,Mode,Speed,level);
    }
    EffectSelection Effects(TextBox hex,Slider level)
    {
        var selection=new EffectSelection{Mode=cfg.Effect,Speed=cfg.Speed};
        var modes=Bar();
        var speed=Bar();
        var list=Bar();
        var custom=Bar();
        var name=Box("",160);
        name.ToolTip="Название пресета";
        var note=T("",12,Gray);
        void Draw()
        {
            selection.Changed?.Invoke();
            modes.Children.Clear();speed.Children.Clear();
            foreach(var (id,title) in new (byte,string)[]{(1,"Постоянный"),(2,"Дыхание"),(4,"Смена цветов"),(6,"Волна")})
                modes.Children.Add(B(title,()=>{selection.Mode=id;Draw();},selection.Mode==id));
            if(selection.Mode!=1)foreach(var (v,title) in new (byte,string)[]{(8,"Медленно"),(5,"Средне"),(2,"Быстро")})
                speed.Children.Add(B(title,()=>{selection.Speed=v;Draw();},selection.Speed==v));
            speed.Visibility=selection.Mode==1?Visibility.Collapsed:Visibility.Visible;
            note.Text=selection.Mode==1?"":"Корпус, клавиатура и память в одном ритме. Индикатор мыши светится постоянно.";
            note.Visibility=selection.Mode==1?Visibility.Collapsed:Visibility.Visible;
        }
        void Choose(Scene scene)
        {
            hex.Text=scene.Hex;level.Value=scene.Level;selection.Mode=scene.Mode;selection.Speed=scene.Speed;
            Draw();selection.Apply?.Invoke();
        }
        void Rebuild()
        {
            list.Children.Clear();custom.Children.Clear();
            foreach(var scene in Scene.BuiltIn.Concat(cfg.Scenes))
            {
                var button=B(scene.Name,()=>Choose(scene));
                var label=Bar(new Border{Background=Paint(scene.Hex),Width=12,Height=12,CornerRadius=new(6),VerticalAlignment=VerticalAlignment.Center,Margin=new(0,0,9,0)},T(scene.Name));
                button.Padding=new(12,4,12,4);button.Content=label;button.ToolTip=scene.Hex+" · "+scene.Level+"%";
                System.Windows.Automation.AutomationProperties.SetName(button,scene.Name);
                list.Children.Add(button);
            }
            foreach(var scene in cfg.Scenes)
                custom.Children.Add(B(scene.Name+"  ×",()=>{cfg.Scenes.Remove(scene);cfg.Save();Rebuild();}));
        }
        Rebuild();Draw();
        Add(T("Применить пресет ко всем",15));Add(list);Add(Row("Эффект","",modes));Add(speed);Add(note);
        Group("Мои пресеты",()=>{
            var status=T("",13,Gray);
            Add(Bar(T("Название   "),name,B("Сохранить",()=>{
                var s=new Scene(name.Text.Trim(),hex.Text,(int)Math.Round(level.Value),selection.Mode,selection.Speed);
                if(!s.Valid){status.Text="Введите название до 24 символов и цвет #RRGGBB";return;}
                if(Scene.BuiltIn.Concat(cfg.Scenes).Any(x=>string.Equals(x.Name,s.Name,StringComparison.OrdinalIgnoreCase)))
                {status.Text="Название уже занято";return;}
                if(cfg.Scenes.Count>=12){status.Text="Можно сохранить 12 пресетов";return;}
                cfg.Scenes.Add(s);cfg.Save();name.Clear();status.Text="Сохранено";Rebuild();
            },true),status));
            Add(custom);
        });
        return selection;
    }
}
