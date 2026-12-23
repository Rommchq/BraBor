public class MixerTests
{
    [Theory]
    [InlineData("Наушники гарнитуры (G435 Wireless Gaming Headset)", "Logitech G435")]
    [InlineData("Микрофон (7- fifine Microphone)", "FIFINE")]
    [InlineData("MAG 274Q X24 (NVIDIA High Definition Audio)", "MSI MAG 274Q")]
    [InlineData("USB Audio", "USB Audio")]
    public void ChannelLabels(string device,string label) => Assert.Equal(label,Shell.ChannelName(device));
}
