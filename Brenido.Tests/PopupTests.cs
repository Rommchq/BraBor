using System.Reflection;
using System.Windows;
using System.Windows.Controls;

public class PopupTests
{
    [Fact]
    public void TwoLiveBatteriesFitWithoutScrolling()
    {
        Exception? error=null;
        var thread=new Thread(()=>{
            try
            {
                var app=new Application();
                SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
                Settings.Dir=System.IO.Path.Combine(System.IO.Path.GetTempPath(),Guid.NewGuid().ToString("N"));
                var shell=new Shell{ReadDisplay=_=>Task.FromResult("Тест | 50/100")};
                Assert.Equal("BRENIDO",shell.Title);
                using(var stream=Application.GetResourceStream(new Uri("pack://application:,,,/Brenido;component/Brenido.ico")).Stream)
                using(var icon=new System.Drawing.Icon(stream,16,16))
                    Assert.Equal(16,icon.Width);
                var popup=new Window { Width=424, FontSize=14, FontFamily=shell.FontFamily };
                const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
                typeof(Shell).GetField("pop",flags)!.SetValue(shell,popup);
                var cells=(List<Battery>)typeof(Shell).GetField("cells",flags)!.GetValue(shell)!;
                long t=Environment.TickCount64;
                cells.AddRange([new("radio","Bluetooth",null,"",t),new("bt","G435",null,"",t),
                    new("usb-g435","G435 · LIGHTSPEED",78,"",t),new("mouse-htm680","HATOR Pulsar 3 Ultra 4K",90,"",t)]);
                typeof(Shell).GetMethod("BuildPopup",flags)!.Invoke(shell,[popup]);
                var view=(Border)popup.Content;
                view.Measure(new Size(424,double.PositiveInfinity));
                Assert.InRange(view.DesiredSize.Height,180,4000);
                view.Arrange(new Rect(0,0,424,view.DesiredSize.Height));
                view.UpdateLayout();
                var scroll=(ScrollViewer)view.Child;
                Assert.Equal(0,scroll.ScrollableHeight);
                var content=(StackPanel)scroll.Content;
                Assert.Equal(4,content.Children.Count);
                var batteries=(StackPanel)content.Children[1];
                var cards=(System.Windows.Controls.Primitives.UniformGrid)batteries.Children[0];
                Assert.Equal(2,cards.Children.Count);
                Assert.InRange(cards.ActualHeight,40,90);
                var mixer=content.Children[3];
                typeof(Shell).GetMethod("Fill",flags)!.Invoke(shell,null);
                Assert.Same(mixer,content.Children[3]);
                view.Measure(new Size(424,double.PositiveInfinity));
                view.Arrange(new Rect(0,0,424,view.DesiredSize.Height));
                view.UpdateLayout();
                var compact=(Shell.Mixer)typeof(Shell).GetField("popupMixer",flags)!.GetValue(shell)!;
                float level=.52f;
                bool muted=false;
                var grid=(Grid)compact.Control(new("test","Music","","",1,()=>level,v=>level=v,()=>muted,m=>muted=m,()=>0f));
                var slider=(Slider)((Grid)grid.Children[1]).Children[0];
                Assert.Equal(52d,slider.Value);
                slider.Value=31;
                Assert.Equal(.31f,level);
                var mute=(Button)grid.Children[3];
                mute.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(muted);
                mute.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.False(muted);
                compact.Dispose();
                if(Environment.GetEnvironmentVariable("BRENIDO_CHECK_PARTS")=="1")
                {
                    typeof(Shell).GetField("parts",flags)!.SetValue(shell,Hardware.Inventory().ToList());
                    var body=(StackPanel)typeof(Shell).GetField("body",flags)!.GetValue(shell)!;
                    foreach(int mode in new[]{3,4,0})
                    {
                        typeof(Shell).GetField("filter",flags)!.SetValue(shell,mode);
                        typeof(Shell).GetMethod("Go",flags)!.Invoke(shell,[0]);
                        body.Measure(new Size(820,double.PositiveInfinity));
                        body.Arrange(new Rect(0,0,820,body.DesiredSize.Height));
                        body.UpdateLayout();
                        Assert.True(body.Children.Count>2);
                    }
                }
                var demo=new Settings();
                typeof(Shell).GetField("cfg",flags)!.SetValue(shell,demo);
                var root=(DockPanel)shell.Content;
                foreach(int tab in new[]{5,0,1,2,3,4,6,7}){
                    typeof(Shell).GetMethod("Go",flags)!.Invoke(shell,[tab]);
                    root.Measure(new Size(1080,768));
                    root.Arrange(new Rect(0,0,1080,768));root.UpdateLayout();
                    Assert.True(((StackPanel)typeof(Shell).GetField("body",flags)!.GetValue(shell)!).Children.Count>=2);

                }
                for(int i=0;i<5;i++){
                    typeof(Shell).GetField("hub",flags)!.SetValue(shell,i);
                    typeof(Shell).GetMethod("Go",flags)!.Invoke(shell,[6]);
                    root.Measure(new Size(1080,768));root.Arrange(new Rect(0,0,1080,768));root.UpdateLayout();
                }
                var header=(DockPanel)content.Children[0];
                var controls=(Panel)header.Children[0];
                var open=controls.Children.OfType<Button>().Single(b=>b.Content?.ToString()=="Открыть Brenido");
                // Closing can fire Deactivated while WPF is still tearing down the popup.
                bool closing=false;
                popup.Closing+=(_,_)=>{
                    closing=true;
                    typeof(Shell).GetMethod("DismissTray",flags)!.Invoke(shell,null);
                    Assert.False(shell.IsVisible);
                };
                open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(closing);
                Assert.Null(typeof(Shell).GetField("pop",flags)!.GetValue(shell));
                Assert.False(shell.IsVisible);
                app.Shutdown();
            }
            catch(Exception e){error=e;}
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(10000));
        Assert.Null(error);
    }
}

