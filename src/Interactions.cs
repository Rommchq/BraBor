partial class Shell
{
    static void DragSliders(Window host)
    {
        Slider held=null;
        double grabOffset=0;
        void Move(MouseEventArgs e)
        {
            if(held==null)return;
            var point=e.GetPosition(held);
            bool vertical=held.Orientation==Orientation.Vertical;
            double size=vertical?held.ActualHeight:held.ActualWidth;
            if(size<=16)return;
            double ratio=Math.Clamp(((vertical?size-point.Y:point.X)-7.5-grabOffset)/(size-15),0,1);
            if(held.IsDirectionReversed)ratio=1-ratio;
            double value=held.Minimum+(held.Maximum-held.Minimum)*ratio;
            if(held.IsSnapToTickEnabled&&held.TickFrequency>0)
                value=held.Minimum+Math.Round((value-held.Minimum)/held.TickFrequency)*held.TickFrequency;
            held.SetCurrentValue(Slider.ValueProperty,Math.Clamp(value,held.Minimum,held.Maximum));
        }
        host.PreviewMouseLeftButtonDown+=(_,e)=>{
            var obj=e.OriginalSource as DependencyObject;
            while(obj is Visual && obj is not Slider)obj=VisualTreeHelper.GetParent(obj);
            if(obj is not Slider s||!s.IsEnabled||s.Maximum<=s.Minimum)return;
            s.Focus();
            if(!s.CaptureMouse())return;
            held=s;e.Handled=true;
            var point=e.GetPosition(s);
            bool vert=s.Orientation==Orientation.Vertical;
            double length=vert?s.ActualHeight:s.ActualWidth;
            double ratio=(s.Value-s.Minimum)/(s.Maximum-s.Minimum);
            var delta=(vert?length-point.Y:point.X)-7.5-(length-15)*(s.IsDirectionReversed?1-ratio:ratio);
            grabOffset=Math.Abs(delta)<=8?delta:0;
            Move(e);
        };
        host.PreviewMouseMove+=(_,e)=>{if(held?.IsMouseCaptured==true&&e.LeftButton==MouseButtonState.Pressed){Move(e);e.Handled=true;}};
        host.PreviewMouseLeftButtonUp+=(_,e)=>{if(held==null)return;Move(e);var s=held;held=null;s.ReleaseMouseCapture();};
        host.LostMouseCapture+=(_,_)=>{if(held?.IsMouseCaptured!=true)held=null;};
    }
    void InstallSliders()
    {
        DragSliders(this);
        IsVisibleChanged+=(_,_)=>{if(!IsVisible)StopMetrics();};
        StateChanged+=(_,_)=>{if(WindowState==WindowState.Minimized)StopMetrics();};
    }

    sealed class PeakLine:FrameworkElement
    {
        readonly double[] history=new double[15];
        readonly Brush[] shades=Enumerable.Range(0,15).Select(i=>{
            var brush=new SolidColorBrush(Color.FromRgb((byte)(145+i*7),(byte)(148+i*7),(byte)(153+i*7)));
            brush.Freeze();return (Brush)brush;
        }).ToArray();
        internal PeakLine(){IsHitTestVisible=false;Height=16;Width=60;VerticalAlignment=VerticalAlignment.Center;Margin=new(6,0,2,0);}
        internal void Push(double input)
        {
            double next=!double.IsFinite(input)||input<.001?0:Math.Clamp(1+Math.Log10(input)/2.8,0,1);
            if(next==0&&history.All(x=>x==0))return;
            Array.Copy(history,1,history,0,history.Length-1);
            history[^1]=next;
            InvalidateVisual();
        }
        protected override void OnRender(DrawingContext dc)
        {
            if(history.All(x=>x==0))return;
            int bars=(int)Math.Min(15,ActualWidth/4);
            for(int i=0;i<bars;i++){
                double level=history[15-bars+i];
                double h=2+level*14;
                dc.DrawRoundedRectangle(shades[i],null,new Rect(i*4,(16-h)*.5,2.5,h),1.25,1.25);
            }
        }
    }
}
