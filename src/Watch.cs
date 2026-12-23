using Windows.Devices.Bluetooth;
partial class Shell
{
    int session;
    bool rescan;
    List<DeviceWatcher> watchers = [];
    void Watch()
    {
        void Schedule(){settle.Stop();settle.Start();}
        settle.Tick+=async (_,_)=>{settle.Stop();if(!exit){
            _=PollUsb();await Inventory();
            if(!exit&&!syncing&&!changingKeyboard&&cfg.RestoreLights&&!kd.Connected&&physical.Any(i=>i.Interface=="0416&PID_C345"))ResumeKeys();
        }};
        HwndSource.FromHwnd(hwnd).AddHook((IntPtr h,int msg,IntPtr code,IntPtr data,ref bool handled)=>{
            if(msg==0x219 && code.ToInt64() is 7 or 0x8000 or 0x8004)Schedule();
            return IntPtr.Zero;
        });
        void Change(string id)
        {
            Dispatcher.InvokeAsync(() =>
            {
                if(exit)return;
                if(id==null)Schedule();
                ble?.Dispose(); session++; rescan = true;
                cells.RemoveAll(b => id == null || b.Key == id || b.Key.StartsWith(id + "/", StringComparison.Ordinal));
                UpdateTray(); if(page is 0 or 1)RefreshList(); if (pop?.IsVisible == true) Fill();
                _ = Scan();
            });
        }
        foreach (string query in new[] { BluetoothLEDevice.GetDeviceSelectorFromPairingState(true), BluetoothDevice.GetDeviceSelectorFromPairingState(true) })
        {
            try
            {
                var watcher = DeviceInformation.CreateWatcher(query, new[] { "System.Devices.Aep.IsConnected" });
                bool classic=query==BluetoothDevice.GetDeviceSelectorFromPairingState(true);
                watcher.Added+=(_,d)=>{
                    var name=d.Name+(classic?" · Classic":"");
                    var connected=d.Properties.GetValueOrDefault("System.Devices.Aep.IsConnected") is true;
                    Dispatcher.InvokeAsync(()=>pairedDevices[d.Id]=(name,connected));
                    if(watcher.Status==DeviceWatcherStatus.EnumerationCompleted)Change(d.Id);
                };
                watcher.EnumerationCompleted+=(_,_)=>Dispatcher.InvokeAsync(()=>{if(!exit&&page==0&&filter==3)RefreshList();});
                watcher.Updated+=(_,d)=>{
                    if(d.Properties.GetValueOrDefault("System.Devices.Aep.IsConnected") is not bool connected)return;
                    Dispatcher.InvokeAsync(()=>{
                        if(pairedDevices.TryGetValue(d.Id,out var prior))
                        {
                            if(prior.connected==connected)return;
                            pairedDevices[d.Id]=(prior.name,connected);
                        }
                        Change(d.Id);
                    });
                };
                watcher.Removed+=(_,d)=>{Dispatcher.InvokeAsync(()=>pairedDevices.Remove(d.Id));Change(d.Id);};
                watcher.Start(); watchers.Add(watcher);
            }
            catch { Toast("Автообновление Bluetooth недоступно"); }
        }
        void Power(object sender, Microsoft.Win32.PowerModeChangedEventArgs e) { if (e.Mode == Microsoft.Win32.PowerModes.Resume) Change(null); }
        Microsoft.Win32.SystemEvents.PowerModeChanged += Power;
        Closed += (_, _) => { settle.Stop();Microsoft.Win32.SystemEvents.PowerModeChanged -= Power; foreach (var w in watchers) if (w.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted) w.Stop(); };
    }
}
