using System.Windows.Media;

public class ClockTests
{
    [Theory]
    [InlineData(0,255)]
    [InlineData(1,135)]
    [InlineData(2,15)]
    [InlineData(4,255)]
    public void Lagoon(double t,byte expected)
    {
        var scene=Strip.From(Colors.Cyan,2);
        var board=DirectRgb.Reports(new(){[0]=scene,[2]=scene},t);
        var memory=Ene.Frame(NativeRam.Pack(scene.At(t,1)));
        Assert.Equal(expected,board[1][15]);
        Assert.Equal(expected,board[2][15]);
        Assert.Equal(expected,memory[2]);
    }
    [Theory]
    [InlineData(4)]
    [InlineData(6)]
    public void Spectrum(byte mode)
    {
        var s=Strip.From(Colors.Blue,mode);
        Assert.NotEqual(s.At(0),s.At(1));
        Assert.Equal(mode==4,s.At(0)==s.At(0,1));
    }
    [Fact]
    public void RestrictMotion()
    {
        var job=new NativeRam.Job(new(){[0]=[1,..Ene.Frame(255)]},[],new(){[0]=new(255,2)});
        Assert.True(NativeRam.Valid(job));
        Assert.False(NativeRam.Valid(job with {Motion=new(){[0]=new(256,2)}}));
        Assert.False(NativeRam.Valid(job with {Motion=new(){[1]=new(255,2)}}));
        Assert.False(NativeRam.Valid(job with {Expected=new(){[0]=new byte[24]}}));
    }
}
