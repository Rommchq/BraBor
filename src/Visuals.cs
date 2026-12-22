partial class Shell
{
    static readonly Brush Line=Paint("#2A2D37"),Peach=Paint("#FFB598");
    static TextBlock Glyph(string code,double size=17,Brush ink=null)
    {
        var t=T(code,size,ink??White);
        t.FontFamily=new("Segoe Fluent Icons");t.Margin=new(0);t.TextWrapping=TextWrapping.NoWrap;
        t.HorizontalAlignment=HorizontalAlignment.Center;return t;
    }
    static Button IconButton(string glyph,string name,Action action)
    {
        var b=B("",action);b.ToolTip=name;b.Width=36;b.Height=b.MinHeight=36;b.Padding=new(0);b.Margin=new(0);
        b.Content=Glyph(glyph,16);b.Background=Paint("#29313E");
        System.Windows.Automation.AutomationProperties.SetName(b,name);return b;
    }
    static Expander Disclosure(string name,StackPanel content)=>new(){
        Header=T(name,14),Content=content,Foreground=White,Background=Card,HorizontalContentAlignment=HorizontalAlignment.Stretch,
        Padding=new(12,8,12,8),Margin=new(0,0,0,8)};
    static StackPanel Brand(bool mini=false)
    {
        var logo=new StackPanel{Orientation=Orientation.Horizontal,Margin=new(mini?3:12,0,0,26)};
        var mark=new System.Windows.Shapes.Path{
            Data=Geometry.Parse("M 2,22 V 2 H 12 C 20,2 20,11 12,11 H 9 M 12,11 C 22,11 22,22 12,22 H 2"),
            Stroke=Brushes.White,StrokeThickness=3.1,StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
            Width=22,Height=25,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        logo.Children.Add(new Border{Width=34,Height=34,CornerRadius=new(10),Child=mark,
            Background=new LinearGradientBrush(Color.FromRgb(138,109,245),Color.FromRgb(85,77,210),55)});
        if(!mini)
        {
            var word=T("BraBor",22);word.FontWeight=FontWeights.SemiBold;word.Margin=new(12,0,0,0);
            logo.Children.Add(word);
        }
        return logo;
    }
    static string DeviceGlyph(string text)
    {
        if(text.Contains("G435"))return "\uE7F6";
        if(text.Contains("HATOR"))return "\uE962";
        if(text.Contains("KD68"))return "\uE765";
        if(text.Contains("FIFINE"))return "\uE720";
        if(text.Contains("Bluetooth"))return "\uE702";
        if(text.Contains("MAG ")||text.Contains("Monitor"))return "\uE7F4";
        if(text.Contains("лампа"))return "\uE706";
        return "\uE977";
    }
    static Border DeviceRow(string title,string sub,UIElement actions)
    {
        var row=Row(title,sub,actions);
        var glyph=Glyph(DeviceGlyph(title),19,Mint);glyph.Margin=new(0,0,16,0);
        ((DockPanel)row.Child).Children.Insert(0,glyph);
        return row;
    }
    static DockPanel Toolbar(string title,params UIElement[] buttons)
    {
        var line=new DockPanel{Margin=new(0,3,0,12)};
        var right=Bar(buttons);DockPanel.SetDock(right,Dock.Right);line.Children.Add(right);
        var label=T(title,17);label.FontWeight=FontWeights.SemiBold;line.Children.Add(label);
        return line;
    }
    void ShowTray()
    {
        var point=icons.FirstOrDefault()?.Point()??Forms.Cursor.Position;
        Popup(point);
    }
    Mixer popupMixer;
    StackPanel popupCells;
    void Popup(System.Drawing.Point pt)
    {
        if(pop?.IsVisible==true){pop.Activate();return;}
        var a=Forms.Screen.FromPoint(pt).WorkingArea;
        double dpi=VisualTreeHelper.GetDpi(this).DpiScaleX;
        double width=Math.Min(424,a.Width/dpi-12);
        var popup=pop=new Window{Width=width,SizeToContent=SizeToContent.Height,MaxHeight=a.Height/dpi-18,ShowInTaskbar=false,
            Title="BraBor · Микшер",Topmost=true,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,AllowsTransparency=true,
            Background=Brushes.Transparent,FontFamily=FontFamily,FontSize=14,UseLayoutRounding=true,
            Left=Math.Clamp(pt.X/dpi-width/2,a.Left/dpi+6,a.Right/dpi-width-6)};
        popup.SizeChanged+=(_,_)=>popup.Top=Math.Clamp(pt.Y/dpi-popup.ActualHeight-10,a.Top/dpi+6,a.Bottom/dpi-popup.ActualHeight-6);
        popup.Deactivated+=(_,_)=>popup.Close();
        popup.KeyDown+=(_,e)=>{if(e.Key==Key.Escape)popup.Close();};
        BuildPopup(popup);
        popup.Show();popup.Activate();_=Scan();
    }
    void BuildPopup(Window popup)
    {
        var mixer=popupMixer=new Mixer(this,true);
        popup.Closed+=(_,_)=>{mixer.Dispose();if(pop==popup){pop=null;popupCells=null;popupMixer=null;}};
        var panel=new StackPanel();
        void OpenPage(int i){popup.Close();Reveal();Go(i);}
        panel.Children.Add(Toolbar("Батареи",IconButton("\uE72C","Обновить",()=>{mixer.Reload(true);_=PollUsb();_=Scan();}),
            IconButton("\uE8A7","Все батареи",()=>OpenPage(1))));
        popupCells=new StackPanel();panel.Children.Add(popupCells);Fill();
        var header=Toolbar("Микшер",IconButton("\uE8A7","Открыть звук",()=>OpenPage(2)));
        header.SetValue(MarginProperty,new Thickness(0,12,0,7));panel.Children.Add(header);
        panel.Children.Add(mixer.Panel);
        popup.Content=new Border{CornerRadius=new(18),Padding=new(16,12,16,10),BorderBrush=Paint("#394452"),BorderThickness=new(1),
            Background=Ink,Child=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}};
    }
    void Fill()
    {
        if(popupCells==null)return;
        popupCells.Children.Clear();
        var data=LiveCells(VisibleCells());
        if(data.Length==0)popupCells.Children.Add(T(busy?"Проверяем заряд…":"Нет данных о заряде",14,Gray));
        else
        {
            var cards=new System.Windows.Controls.Primitives.UniformGrid{Columns=Math.Min(2,data.Length),Margin=new(-4,0,-4,0)};
            foreach(var b in data)
            {
                var row=ChargeCard(b,true);row.Margin=new(4,0,4,4);cards.Children.Add(row);
            }
            popupCells.Children.Add(cards);
        }
    }
}
