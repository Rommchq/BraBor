using System.Windows.Media;
using System.Text.Json;
using System.Net.Http;

public class AmbientTests
{
    [Fact]
    public void Spatial()
    {
        var b=new byte[40*20*4];
        for(int y=4;y<16;y++)for(int x=0;x<40;x++)b[4*(y*40+x)+(x<12?2:x>=28?0:1)]=255;
        var c=AmbientMath.Sample(b,40,20,true);
        Assert.Equal(Colors.Red,c[1]);Assert.Equal(Colors.Lime,c[2]);Assert.Equal(Colors.Blue,c[3]);
        Assert.True(AmbientMath.Sample(b,40,20,false)[1].R<255);
    }
    [Theory]
    [InlineData(true,35)]
    [InlineData(false,204)]
    public void Limit(bool limit,int expected)
    {
        var o=new AmbientOptions{Smooth=0,Max=80,Limit=limit};
        Assert.Equal(expected,AmbientMath.Filter(Colors.Black,Colors.Red,o,100).R);
    }
    [Fact]
    public void Settings()
    {
        var o=new AmbientOptions();
        Assert.True(o.Match(@"C:\Games\CS2.EXE"));
        Assert.False(o.Match("cs20.exe"));
        Assert.False((o with {Zones=[-1]}).Valid);
        Assert.False((o with {Rate=0}).Valid);
    }
    [Fact]
    public void Events()
    {
        var cues=new GameCues();
        Color[] black=[Colors.Black];
        cues.Update(new(18,true,false),100);
        Assert.Equal(Colors.Red,cues.Detect(black,200));
        Assert.True(cues.Detect(black,650)?.R>0);
        Assert.Null(cues.Detect(black,4200));
        cues.Update(new(18,false,true),4300);
        Assert.True(cues.Detect(black,4400)?.G>0);
        Assert.Null(cues.Detect([Colors.Red],9000));
        Assert.NotNull(cues.Detect([Colors.Blue],9500));
    }
    [Fact]
    public void Cs2()
    {
        using var doc=JsonDocument.Parse("""{"player":{"team":"T","state":{"health":18}},"previously":{"player":{"state":{"health":40}}},"round":{"win_team":"T"}}""");
        Assert.Equal(new GameCues.State(18,true,true),GameCues.Parse(doc.RootElement));
    }
    [Fact]
    public async Task ScreenPipe()
    {
        var feed=new NativeRam.Feed();
        await feed.Read(new MemoryStream([2,10,20,30,40,50,60,1]));
        Assert.Equal(new byte[]{10,20,30,40,50,60},feed.Pair);
    }
    [Fact]
    public async Task GameIntegration()
    {
        using var receiver=new GameFeed();
        using var client=new HttpClient(new HttpClientHandler{UseProxy=false});
        using var content=new StringContent("""{"player":{"team":"T","state":{"health":18}},"previously":{"player":{"state":{"health":40}}},"round":{"win_team":"T"}}""");
        using var response=await client.PostAsync($"http://127.0.0.1:{GameFeed.Port}/brabor",content);
        response.EnsureSuccessStatusCode();
        for(int i=0;i<20&&receiver.Pending==null;i++)await Task.Delay(20);
        Assert.Equal(new GameCues.State(18,true,true),receiver.Pending);
    }
}
