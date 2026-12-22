public class RadioTests
{
    [Theory]
    [InlineData("08030000000101CAEC8C00000000000006", 3, true)]
    [InlineData("08030000000100CAEC8C00000000000007", 3, true)]
    [InlineData("0804000000025F000FF8000000000000E1", 4, true)]
    [InlineData("0804000000025F000FF8000000000000E0", 4, false)]
    [InlineData("0804000000025F000FF8000000000000E1", 3, false)]
    [InlineData("080400", 4, false)]
    public void MouseReport(string report, int op, bool valid) => Assert.Equal(valid, Pulsar.Valid(Convert.FromHexString(report), op));
    [Fact] public void SameTerminalTimes() { Assert.False(Rule.Within(new(0, 0), new(7, 0), new(9, 0))); }
    [Fact] public void InvalidPipe() => Assert.False(NativeRam.Valid(new(new(){[2]=new byte[25]},[],[])));
}
