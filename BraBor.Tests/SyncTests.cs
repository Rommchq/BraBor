using System.Windows.Media;
public class SyncTests
{
    [Fact]
    public void TrayHidesOffline()
    {
        long t=Environment.TickCount64;
        var list=Shell.LiveCells([new("radio","Bluetooth",null,"",t),new("bt","G435",null,"",t),
            new("usb","G435",78,"",t),new("mouse","HATOR",90,"",t),new("old","old",11,"",t-1300000)]);
        Assert.Equal(new[]{"usb","mouse"},list.Select(b=>b.Key));
    }
    [Fact]
    public void FullFrame()=>Assert.Equal(10,Kd68.Reports(Colors.Black).Length);
    [Theory]
    [InlineData("Цвет перечитан · #FF5DA8",true)]
    [InlineData("Приёмник отключён",false)]
    [InlineData("Профиль GCC изменён",false)]
    [InlineData("Нет связи",false)]
    [InlineData("Память подтверждена",true)]
    public void SummaryReflectsResult(string result,bool ok)=>Assert.Equal(ok,SyncLighting.Success(result));
    [Theory]
    [InlineData(0,0)]
    [InlineData(50,100)]
    [InlineData(100,200)]
    public void SameColorAcrossEveryZone(int brightness,byte red)
    {
        var c=SyncLighting.Scale(Color.FromRgb(200,40,100),brightness);
        Assert.Equal(red,c.R);
        var headers=SyncLighting.Headers(c);
        Assert.Equal(new[]{0,1,2},headers.Keys.ToArray());
        Assert.All(headers.Values,x=>Assert.Equal(c,x));
        var memory=SyncLighting.Memory(c);
        Assert.Equal(new[]{0,1},memory.Keys.ToArray());
        Assert.All(memory.Values,x=>Assert.Equal((uint)(c.R|c.G<<8|c.B<<16),x));
    }
    [Theory]
    [InlineData("Цвет перечитан",1)]
    [InlineData("Проверьте состояние",1)]
    [InlineData("Нет подтверждения связи",3)]
    public async Task OnlyRetrySleep(string status,int expected)
    {
        int n=0;
        await SyncLighting.Mouse("00FFFF",x=>{n++;return new Battery("","",null,status,0);},()=>Task.CompletedTask,3);
        Assert.Equal(expected,n);
    }
    [Fact]
    public async Task WakesWithoutDuplicateWrites()
    {
        int n=0;
        var result=await SyncLighting.Mouse("00FFFF",x=>new Battery("","",null,++n<3?"Нет подтверждения связи":x,0),()=>Task.CompletedTask);
        Assert.Equal(3,n);Assert.Equal("00FFFF",result);
    }
}
