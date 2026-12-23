using System.Diagnostics;
using Microsoft.Win32;
using Row5=RustMeter.ProcessRow;
public class SystemTests
{
    [Fact]
    public void TreeIgnoresReusedParentIds(){
        var root=new Row5("root",120,0,0,500,0);
        var child=root with {Pid=121,Parent=120,Born=501};
        var old=root with {Pid=122,Parent=120,Born=450};
        var grandchild=child with {Pid=123,Parent=121,Born=502};
        Assert.Equal(new uint[]{123,121,120},ProcessView.Descendants(root,[root,old,child,grandchild]).Select(p=>p.Pid));
    }
    [Fact]
    public void CombineUnknownAndKnown(){
        var r=new Row5("BD",1,5,111);
        var total=ProcessView.Combine([r,r with{Pid=2,Cpu=7,Gpu=17,Tcp=2}]);
        Assert.Equal(222ul,total.Memory);Assert.Equal(12,total.Cpu);
        Assert.Equal(17,total.Gpu);Assert.Equal(2,total.Tcp);Assert.Equal(-1,total.Io);
    }
    [Theory]
    [InlineData("msBetweenPresents")]
    [InlineData("MsBetweenPresents")]
    [InlineData("FrameTime")]
    public void PresentMonVariants(string header){
        Assert.Equal(1,FrameStats.Column(new[]{"ProcessID",header},"MsBetweenPresents","FrameTime"));
        string file=System.IO.Path.GetTempFileName();
        try{
            System.IO.File.WriteAllLines(file,new[]{"ProcessID,"+header}.Concat(Enumerable.Repeat("3,4",1100)));
            Assert.Equal(250,FrameStats.Read(file).Fps);
        }finally{System.IO.File.Delete(file);}
    }
    [Fact]
    public void SlowFrames(){
        var f=FrameStats.Measure(Enumerable.Repeat(10d,999).Append(100));
        Assert.Equal(10,f.LowPointOne);Assert.Equal(1000d/19,f.Low,4);
    }
    [Theory]
    [InlineData("\"C:\\Test App\\abc.exe\" --tray","C:\\Test App\\abc.exe")]
    [InlineData("C:\\Program Files\\Audio\\test.exe -run","C:\\Program Files\\Audio\\test.exe")]
    public void ExePath(string raw,string file)=>Assert.Equal(file,LoginItems.FileOf(raw));
    [Fact]
    public void RegistryRoundTrip(){
        string path=@"Software\BrenidoTest"+Guid.NewGuid().ToString("N");
        try{
            using(var key=Registry.CurrentUser.CreateSubKey(path+@"\A"))key.SetValue("Demo","%TEMP%\\demo.exe",RegistryValueKind.ExpandString);
            var original=LoginItems.Read(path+@"\A").Single();
            LoginItems.Move(original,path+@"\B");
            Assert.Empty(LoginItems.Read(path+@"\A"));
            LoginItems.Move(LoginItems.Read(path+@"\B").Single(),path+@"\A");
            Assert.Equal(original,LoginItems.Read(path+@"\A").Single());
        }finally{Registry.CurrentUser.DeleteSubKeyTree(path,false);}
    }
    [Fact]
    public async Task IsolatedTree(){
        if(Environment.GetEnvironmentVariable("BRENIDO_CHECK_PARTS")!="1")return;
        using var root=Process.Start(new ProcessStartInfo("python.exe","-c \"import sys,subprocess,time; p=subprocess.Popen([sys.executable,'-c','import time;time.sleep(30)']); print(p.pid,flush=True);time.sleep(30)\""){RedirectStandardOutput=true,CreateNoWindow=true,UseShellExecute=false})!;
        try{
            int id=int.Parse(await root.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(4))??throw new InvalidOperationException());
            using var child=Process.GetProcessById(id);
            var rows=RustMeter.Read(true,true).rows;
            var tree=ProcessView.Descendants(rows.Single(x=>x.Pid==root.Id),rows);
            Assert.Equal(new[]{(uint)id,(uint)root.Id},tree.Select(x=>x.Pid));
            foreach(var item in tree)Assert.Equal(1,RustMeter.Control(item,1));
            Assert.True(root.WaitForExit(3000));Assert.True(child.WaitForExit(3000));
        }finally{if(!root.HasExited)root.Kill(true);}
    }
    [Fact]
    public void CaptureFixture(){
        var file=Environment.GetEnvironmentVariable("BRENIDO_TEST_CSV");
        if(!string.IsNullOrEmpty(file)){
            var f=FrameStats.Read(file);
            Assert.True(f.Fps>0&&f.LowPointOne>0&&f.Count>100);
        }
    }
    [Fact]
    public async Task IsolatedProcess(){
        if(Environment.GetEnvironmentVariable("BRENIDO_CHECK_PARTS")!="1")return;
        using var child=Process.Start(new ProcessStartInfo("python.exe","-c \"import time;time.sleep(40)\""){CreateNoWindow=true,UseShellExecute=false})!;
        try{
            await Task.Delay(350);
            var row=RustMeter.Read(true,true).rows.Single(x=>x.Pid==child.Id);
            Assert.Equal((ulong)child.StartTime.ToFileTimeUtc(),row.Born);
            Assert.Equal(-1,RustMeter.Control(row with {Born=row.Born-1},1));
            Assert.Equal(1,RustMeter.Control(row,0));
            Assert.Equal(1,RustMeter.Control(row,2,16384));
            Assert.Equal(16384,RustMeter.Control(row,6));
            Assert.Equal(1,RustMeter.Control(row,2,32));
            var mask=(nuint)RustMeter.Control(row,7);Assert.True(mask>0);
            Assert.Equal(1,RustMeter.Control(row,3,mask&(~mask+1)));
            Assert.Equal(1,RustMeter.Control(row,3,mask));
            Assert.Equal(1,RustMeter.Control(row,4));
            Assert.Equal(1,RustMeter.Control(row,5));
            Assert.Equal(1,RustMeter.Control(row,1));
            Assert.True(child.WaitForExit(2500));
        }finally{if(!child.HasExited)child.Kill();}
    }
}
