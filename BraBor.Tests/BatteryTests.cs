public class AcceptanceCases
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(9, 9)]
    [InlineData(10, 10)]
    [InlineData(99, 99)]
    [InlineData(100, 100)]
    [InlineData(101, null)]
    [InlineData(255, null)]
    public void BatteryLevel(int value, int? expected) => Assert.Equal(expected, Battery.Parse([(byte)value]));
    [Fact] public void InvalidSizes() { Assert.Null(Battery.Parse([])); Assert.Null(Battery.Parse([5, 2])); }
    [Fact] public void OldValue() { Assert.Null(new Battery("a", "", 90, "", Environment.TickCount64 - 1200010).Fresh); }
    [Theory]
    [InlineData(4101, 90)]
    [InlineData(4107, 91)]
    [InlineData(4200, 100)]
    [InlineData(3400, 0)]
    [InlineData(3900, 70)]
    public void Lightspeed(int mv, int expected) => Assert.Equal(expected, Receiver.Estimate(mv));
    [Theory]
    [InlineData(0, true)]
    [InlineData(22, true)]
    [InlineData(7, false)]
    [InlineData(21, false)]
    public void Overnight(int hour, bool ok) => Assert.Equal(ok, Rule.Within(new(hour, 0), new(22, 0), new(7, 0)));
    [Fact]
    public void Hysteresis()
    {
        int state = 0; List<int> alerts = [];
        foreach (int v in new[] { 21, 20, 19, 10, 9, 9, 15, 10, 25, 20 }) { var next = Shell.Alert(state, v, 20, 10, false); if (next > state) alerts.Add(v); state = next; }
        Assert.Equal(new[] { 20, 10, 10, 20 }, alerts);
        Assert.Equal(0, Shell.Alert(0, 8, 20, 10, true));
        Assert.Equal(2, Shell.Alert(0, 8, 20, 10, false));
    }
}
