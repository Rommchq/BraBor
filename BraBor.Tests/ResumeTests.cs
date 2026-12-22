using System.Text.Json;
using System.Windows.Media;

public class ResumeTests
{
    [Theory]
    [InlineData(true,true,true)]
    [InlineData(false,true,false)]
    [InlineData(true,false,false)]
    public void Restart(bool wanted,bool restore,bool expected)
    {
        var settings=new Settings{LiveWanted=wanted,RestoreLights=restore,LampIds=[1,2],LampSync=[true,true],
            LampLevels=[100,90],Ambient=new(){Layout=1,Mode=2,Gain=125,Lift=26,Saturation=152}};
        var saved=JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(settings))!;
        Assert.Equal(expected,saved.ResumeScreen);
        Assert.Equal(settings.LampIds,saved.LampIds);
        Assert.Equal(settings.LampLevels,saved.LampLevels);
        Assert.Equal(settings.LampSync,saved.LampSync);
        Assert.Equal(1,saved.Ambient.Zone(6));
        Assert.Equal(0,saved.Ambient.Zone(7));
        Assert.Equal(152,saved.Ambient.Saturation);
        Assert.Equal(26,saved.Ambient.Lift);
        Assert.True(saved.Ambient.Valid);
    }
    [Fact]
    public void LegacyDefaultDoesNotCapture()=>Assert.False(JsonSerializer.Deserialize<Settings>("{}")!.ResumeScreen);
    [Fact]
    public void RichColour()
    {
        var o=new AmbientOptions{Saturation=152,Lift=26,Warmth=0};
        var c=AmbientMath.Tone(Color.FromRgb(65,80,110),o);
        Assert.True(c.B>110 && c.B-c.R>45);
        Assert.True(c.R<c.G&&c.G<c.B);
        Assert.Equal(Colors.Black,AmbientMath.Tone(Colors.Black,o));
        Assert.Equal(Colors.White,AmbientMath.Tone(Colors.White,o));
        var gray=AmbientMath.Tone(Colors.Gray,o);
        Assert.Equal(gray.R,gray.B);
        Assert.Equal(Colors.Yellow,AmbientMath.Tone(Colors.Yellow,o));
        Assert.False((o with {Lift=46}).Valid);
    }
}
