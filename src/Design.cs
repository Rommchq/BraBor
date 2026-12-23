partial class Shell
{
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd,int option,ref int value,int length);
    static void DarkTitle(Window window)
    {
        int dark=1,color=0x131110;
        var handle=new WindowInteropHelper(window).Handle;
        DwmSetWindowAttribute(handle,20,ref dark,4);
        DwmSetWindowAttribute(handle,35,ref color,4);
    }
    static TextBlock Caption(string text)
    {
        var t=T(text,16);t.FontWeight=FontWeights.SemiBold;t.Margin=new(0,12,0,10);return t;
    }
    static Border ChargeCard(Battery b,bool compact=false)
    {
        var color=b.Fresh<=10?Paint("#FF9585"):b.Fresh<=20?Paint("#FFD285"):Mint;
        var content=new StackPanel();
        var header=new DockPanel();
        var symbol=Glyph(DeviceGlyph(b.Name),compact?14:18,color);symbol.Margin=new(0,0,compact?6:11,0);header.Children.Add(symbol);
        var number=T(Number(b),compact?15:21,color);number.FontWeight=FontWeights.SemiBold;
        DockPanel.SetDock(number,Dock.Right);header.Children.Add(number);
        var name=T(b.Name.Replace("HATOR Pulsar 3 Ultra 4K","HATOR Pulsar 3").Replace(" · LIGHTSPEED","").Replace("HATOR Pulsar 3",compact?"HATOR":"HATOR Pulsar 3"),compact?13:15);
        name.Margin=new(0,0,8,0);name.FontWeight=FontWeights.Medium;
        name.TextTrimming=TextTrimming.CharacterEllipsis;name.TextWrapping=TextWrapping.NoWrap;
        header.Children.Add(name);content.Children.Add(header);
        var track=new Grid{Height=4,Margin=new(0,7,0,3)};
        track.Children.Add(new Border{Background=Paint("#383B40"),CornerRadius=new(3)});
        var fill=new Border{Background=color,HorizontalAlignment=HorizontalAlignment.Left,CornerRadius=new(3)};
        track.SizeChanged+=(_,_)=>fill.Width=track.ActualWidth*Math.Clamp(b.Fresh??0,0,100)/100d;
        track.Children.Add(fill);content.Children.Add(track);
        if(!compact)content.Children.Add(T(b.Charging==true?"Заряжается":b.Key.StartsWith("usb-g435")?"LIGHTSPEED  ·  оценка":Usb(b)?"Радиоканал":"Bluetooth",12,Gray));
        return new Border{Background=Card,Child=content,Padding=compact?new(12,9,12,10):new(17,12,17,13),CornerRadius=new(12),ToolTip=b.Name+"\n"+b.Status};
    }
    internal static Battery[] LiveCells(IEnumerable<Battery> source)=>source.Where(x=>x.Key!="radio"&&x.Fresh!=null)
        .OrderBy(x=>x.Fresh).ThenBy(x=>x.Name).ToArray();
}
