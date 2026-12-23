partial class Shell
{
    static readonly Brush Line=Paint("#323438"),Peach=Paint("#FFB598");
    static TextBlock Glyph(string code,double size=17,Brush ink=null)
    {
        var t=T(code,size,ink??White);
        t.FontFamily=new("Segoe Fluent Icons");t.Margin=new(0);t.TextWrapping=TextWrapping.NoWrap;
        t.HorizontalAlignment=HorizontalAlignment.Center;return t;
    }
    static Button IconButton(string glyph,string name,Action action)
    {
        var b=B("",action);b.ToolTip=name;b.Width=36;b.Height=b.MinHeight=36;b.Padding=new(0);b.Margin=new(0);
        b.Content=Glyph(glyph,16);b.Background=Paint("#2E3034");
        System.Windows.Automation.AutomationProperties.SetName(b,name);return b;
    }
    static Expander Disclosure(string name,StackPanel content)=>new(){
        Header=T(name,14),Content=content,Foreground=White,Background=Card,HorizontalContentAlignment=HorizontalAlignment.Stretch,
        Padding=new(12,8,12,8),Margin=new(0,0,0,8)};
    static StackPanel Brand(bool mini=false)
    {
        var logo=new StackPanel{Orientation=Orientation.Horizontal,Margin=new(mini?0:10,0,0,26)};
        var decoder=new System.Windows.Media.Imaging.IconBitmapDecoder(new Uri("pack://application:,,,/Brenido;component/Brenido.ico"),
            System.Windows.Media.Imaging.BitmapCreateOptions.None,System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
        var icon=decoder.Frames.OrderByDescending(x=>x.PixelWidth).First();
        logo.Children.Add(new Border{Width=42,Height=42,CornerRadius=new(12),BorderBrush=Paint("#43454B"),
            BorderThickness=new(1),Background=Paint("#191B1F"),Child=new Image{Source=icon,Width=36,Height=36}});
        if(!mini)
        {
            var word=T("BRENIDO",20);word.FontWeight=FontWeights.Bold;word.Margin=new(12,0,0,0);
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
    bool dismissing;
    void DismissTray()
    {
        if(dismissing||pop==null)return;
        dismissing=true;
        try{pop.Close();}
        finally{dismissing=false;}
    }
    void Popup(System.Drawing.Point pt)
    {
        if(exit||dismissing)return;
        if(pop?.IsVisible==true){pop.Activate();return;}
        var a=Forms.Screen.FromPoint(pt).WorkingArea;
        double dpi=VisualTreeHelper.GetDpi(this).DpiScaleX;
        double width=Math.Min(424,a.Width/dpi-12);
        var popup=pop=new Window{Width=width,SizeToContent=SizeToContent.Height,MaxHeight=a.Height/dpi-18,ShowInTaskbar=false,
            Title="Brenido · Микшер",Topmost=true,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,AllowsTransparency=true,
            Background=Brushes.Transparent,FontFamily=FontFamily,FontSize=14,UseLayoutRounding=true,
            Left=Math.Clamp(pt.X/dpi-width/2,a.Left/dpi+6,a.Right/dpi-width-6)};
        popup.SizeChanged+=(_,_)=>popup.Top=Math.Clamp(pt.Y/dpi-popup.ActualHeight-10,a.Top/dpi+6,a.Bottom/dpi-popup.ActualHeight-6);
        DragSliders(popup);
        popup.Deactivated+=(_,_)=>Dispatcher.InvokeAsync(()=>{
            if(!dismissing&&pop==popup&&popup.IsVisible&&!popup.IsActive)DismissTray();
        },DispatcherPriority.Background);
        popup.KeyDown+=(_,e)=>{if(e.Key==Key.Escape)DismissTray();};
        BuildPopup(popup);
        popup.Show();popup.Activate();_=Scan();
    }
    void BuildPopup(Window popup)
    {
        var mixer=popupMixer=new Mixer(this,true);
        popup.Closed+=(_,_)=>{mixer.Dispose();if(pop==popup){pop=null;popupCells=null;popupMixer=null;}};
        var panel=new StackPanel();
        void OpenPage(int i){DismissTray();Dispatcher.InvokeAsync(()=>{if(!exit){Reveal();Go(i);}});}
        var refresh=IconButton("\uE72C","Обновить",()=>{});
        var batteryHeader=Toolbar("Батареи",B("Открыть Brenido",()=>OpenPage(5),true),refresh,
            IconButton("\uE8A7","Все батареи",()=>OpenPage(1)));
        panel.Children.Add(batteryHeader);
        refresh.Click+=async(_,_)=>{
            if(!refresh.IsEnabled)return;
            refresh.IsEnabled=false;
            var caption=(TextBlock)batteryHeader.Children[1];
            caption.Text="Обновление…";
            try{
                mixer.Reload(true);
                await RefreshReadings();
                if(pop==popup){Fill();caption.Text="✓ "+DateTime.Now.ToString("HH:mm:ss");}
            }catch{caption.Text="Нет связи";}
            finally{refresh.IsEnabled=true;}
        };
        popupCells=new StackPanel();panel.Children.Add(popupCells);Fill();
        var header=Toolbar("Микшер",IconButton("\uE8A7","Открыть звук",()=>OpenPage(2)));
        header.SetValue(MarginProperty,new Thickness(0,12,0,7));panel.Children.Add(header);
        var outputRow=Outputs();
        outputRow.MaxWidth=240;
        mixer.Panel.Children.Insert(0,Row("Вывод","",outputRow));panel.Children.Add(mixer.Panel);
        popup.Content=new Border{CornerRadius=new(18),Padding=new(16,12,16,10),BorderBrush=Paint("#414348"),BorderThickness=new(1),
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
