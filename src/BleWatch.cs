using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;
sealed class BleWatch : IDisposable
{
    readonly List<Action> close = [];
    readonly Action<Battery> notify;
    readonly Dictionary<string, Battery> latest = [];
    bool disposed;
    public BleWatch(Action<Battery> receive) { notify = receive; }
    public void Dispose() { disposed = true; for (int i = close.Count - 1; i >= 0; i--) try { close[i](); } catch { } close.Clear(); }
    static int? Decode(IBuffer value) { if (value?.Length != 1) return null; using var reader = DataReader.FromBuffer(value); return Battery.Parse([reader.ReadByte()]); }
    public async Task Read(DeviceInformation info, List<Battery> results)
    {
        var dev = await BluetoothLEDevice.FromIdAsync(info.Id);
        if (dev == null) throw new UnauthorizedAccessException();
        if (disposed) { dev.Dispose(); return; }
        close.Add(dev.Dispose);
        var response = await dev.GetGattServicesForUuidAsync(GattServiceUuids.Battery, BluetoothCacheMode.Uncached);
        foreach (var service in response.Services) { if (disposed) service.Dispose(); else close.Add(service.Dispose); }
        if (disposed) return;
        if (response.Status == GattCommunicationStatus.AccessDenied) throw new UnauthorizedAccessException();
        foreach (var service in response.Services)
        {
            var chars = await service.GetCharacteristicsForUuidAsync(GattCharacteristicUuids.BatteryLevel, BluetoothCacheMode.Uncached);
            if (disposed) return;
            foreach (var c in chars.Characteristics)
            {
                string key = info.Id + "/" + c.AttributeHandle;
                var label = info.Name + " · BLE " + c.AttributeHandle;
                Battery New(int? n, string state) => new(key, label, n, state, Environment.TickCount64);
                void Changed(GattCharacteristic sender, GattValueChangedEventArgs data)
                {
                    var n = Decode(data.CharacteristicValue);
                    Application.Current?.Dispatcher.InvokeAsync(() =>
                    {
                        if (disposed || dev.ConnectionStatus != BluetoothConnectionStatus.Connected) return;
                        var updated = New(n, n == null ? "Некорректное сообщение" : DateTime.Now.ToString("HH:mm") + " · Notify");
                        latest[key] = updated; notify(updated);
                    });
                }
                bool listening = false;
                if (c.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Notify))
                {
                    c.ValueChanged += Changed; close.Add(() => c.ValueChanged -= Changed);
                    listening = await c.WriteClientCharacteristicConfigurationDescriptorAsync(GattClientCharacteristicConfigurationDescriptorValue.Notify) == GattCommunicationStatus.Success;
                    if (disposed) return;
                }
                int? initial = null; string state = listening ? "Ожидаем сообщение устройства" : "Чтение недоступно";
                if (c.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Read))
                {
                    var read = await c.ReadValueAsync(BluetoothCacheMode.Uncached); if (disposed) return;
                    if (read.Status == GattCommunicationStatus.Success && dev.ConnectionStatus == BluetoothConnectionStatus.Connected) initial = Decode(read.Value);
                    state = initial == null ? "Ошибка чтения" : DateTime.Now.ToString("HH:mm") + (listening ? " · Notify" : " · GATT");
                }
                results.Add(latest.GetValueOrDefault(key, New(initial, state)));
            }
        }
    }
    public void Merge(List<Battery> output) { for (int i = 0; i < output.Count; i++) if (latest.TryGetValue(output[i].Key, out var b)) output[i] = b; }
}
