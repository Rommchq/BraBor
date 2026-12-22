using System.Windows.Media;
using System.Text.Json;

public class SceneTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(6)]
    public void EffectPackets(byte mode)
    {
        var strip=Strip.From(Colors.Purple,mode,5,50);
        var frames=DirectRgb.Reports(new(){[0]=strip,[1]=strip,[2]=strip});
        Assert.Equal(5,frames.Count);
        Assert.Equal(224,frames[^1][2]);
        foreach(var b in frames.Skip(1).Take(3))
        {
            Assert.Equal(1,b[11]);
            Assert.Equal(0,BitConverter.ToUInt16(b,22));
            Assert.Equal(0,BitConverter.ToUInt16(b,24));
            if(mode==1)Assert.All(b[18..],x=>Assert.Equal(0,x));
        }
    }
    [Fact]
    public void OffOverridesEffects()=>Assert.Equal(new Strip(0),Strip.From(Colors.Black,4,8,0));
    [Fact]
    public void PresetsRoundTrip()
    {
        var s=new Settings{Scenes=Scene.BuiltIn.ToList(),BoardColors=new(){[0]=new(0xe22b8a,2,8)},MemoryColors=new(){[1]=0xe22b8a}};
        var copy=JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(s))!;
        Assert.All(copy.Scenes,x=>Assert.True(x.Valid));
        Assert.Equal(s.BoardColors,copy.BoardColors);
        Assert.Equal(s.MemoryColors,copy.MemoryColors);
        Assert.Equal(Colors.BlueViolet,copy.BoardColors[0].Color);
    }
    [Fact]
    public void FreshInstallDoesNotWrite()
    {
        var s=new Settings();
        Assert.Empty(s.MemoryColors);Assert.Empty(s.BoardColors);Assert.Null(s.HeldKeys);
    }
    [Fact]
    public void RestrictTargets()
    {
        Assert.False(NativeRam.ValidColors(new(){[2]=0}));
        Assert.False(NativeRam.ValidColors(new(){[1]=0x1000000}));
        Assert.Throws<InvalidDataException>(()=>DirectRgb.Reports(new(){[0]=new Strip(0,55)}));
        Assert.False(new Scene("bad","#abcdef",50,2,32).Valid);
    }
}
