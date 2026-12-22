using System.Runtime.InteropServices;
using System.Management;
using System.Security.Cryptography;

sealed class Ene: IDisposable
{
    const string Lib=@"C:\Program Files\PawnIO\PawnIOLib.dll";
    [DllImport(Lib)] static extern int pawnio_open(out IntPtr h);
    [DllImport(Lib)] static extern int pawnio_load(IntPtr h,byte[] blob,nuint n);
    [DllImport(Lib)] static extern int pawnio_execute(IntPtr h,string name,ulong[] input,nuint n,[Out] ulong[] result,nuint size,out nuint written);
    [DllImport(Lib)] static extern int pawnio_close(IntPtr h);
    readonly Mutex bus=new(false,@"Global\Access_SMBUS.HTP.Method");
    IntPtr handle;
    bool held;
    static void Check(int hr)=>Marshal.ThrowExceptionForHR(hr);
    static string[] Values(string table,string key)
    {
        using var search=new ManagementObjectSearcher($"SELECT {key} FROM Win32_{table}");
        using var rows=search.Get();
        return rows.Cast<ManagementObject>().Select(m=>m[key]?.ToString()?.Trim()).ToArray();
    }
    public Ene()
    {
        try
        {
            if(!Values("BaseBoard","Product").SequenceEqual(new[]{"B850 AORUS ELITE WIFI7"}) ||
               !Values("PhysicalMemory","PartNumber").SequenceEqual(new[]{"BL.9BWWR.327","BL.9BWWR.327"}))
                throw new IOException("Оборудование не совпадает");
            using var stream=typeof(Ene).Assembly.GetManifestResourceStream("piix4")??throw new IOException();
            using var buf=new MemoryStream();stream.CopyTo(buf);var bytes=buf.ToArray();
            if(Convert.ToHexString(SHA256.HashData(bytes))!="91F9B4B1C39E3D399CE48477A89D8F6BD3E58A2241064A4DAEC3A1513DFF56E5")
                throw new IOException("Модуль PIIX4 изменён");
            Check(pawnio_open(out handle));
            Check(pawnio_load(handle,bytes,(nuint)bytes.Length));
            try{held=bus.WaitOne(1500);}catch(AbandonedMutexException){held=true;throw;}
            if(!held)throw new IOException("SMBus занята");
            Check(pawnio_execute(handle,"ioctl_piix4_port_sel",[0],1,new ulong[1],1,out _));
        }
        catch {Dispose();throw;}
    }
    byte Tx(int slot,bool read,byte cmd,ulong size,ulong data=0)
    {
        ulong addr=slot switch{0=>0x71,1=>0x73,_=>throw new ArgumentOutOfRangeException()};
        ulong[] result=new ulong[5];
        Check(pawnio_execute(handle,"ioctl_smbus_xfer",[addr,read?1UL:0,cmd,size,data,0,0,0,0],9,result,5,out var n));
        if(read && n==0) throw new IOException("Нет ответа ENE");
        return (byte)result[0];
    }
    void Select(int slot,int reg)=>Tx(slot,false,0,3,System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(checked((ushort)reg)));
    byte Read(int slot,int reg){Select(slot,reg);return Tx(slot,true,0x81,2);}
    internal byte[] ReadRange(int slot,int start,int length)=>Enumerable.Range(start,length).Select(reg=>Read(slot,reg)).ToArray();
    public void Dispose()
    {
        if(held){held=false;bus.ReleaseMutex();}
        if(handle!=IntPtr.Zero){pawnio_close(handle);handle=IntPtr.Zero;}
        bus.Dispose();
    }
    internal static byte[] Frame(uint rgb)
    {
        if(rgb>0xffffff)throw new ArgumentOutOfRangeException();
        return Enumerable.Range(0,8).SelectMany(_=>new[]{(byte)rgb,(byte)(rgb>>16),(byte)(rgb>>8)}).ToArray();
    }
    internal static bool Known(byte[] name,byte[] cfg)=>
        System.Text.Encoding.ASCII.GetString(name).TrimEnd('\0')=="AUDA0-E6K5-0101" &&
        Convert.ToHexString(cfg)=="010108080000";
    internal void Unlock(){if(held){held=false;bus.ReleaseMutex();}}
    internal void Lock()
    {
        if(held)throw new InvalidOperationException();
        try{held=bus.WaitOne(120);}catch(AbandonedMutexException){held=true;throw;}
        if(!held)throw new IOException("SMBus занята");
        Check(pawnio_execute(handle,"ioctl_piix4_port_sel",[0],1,new ulong[1],1,out _));
    }
    internal void Buffer(int slot,byte[] data)
    {
        if(!held || data.Length!=24)throw new InvalidDataException();
        for(int p=0;p<24;p+=3)
        {
            Select(slot,0x8100+p);
            ulong rgb=3UL|((ulong)data[p]<<8)|((ulong)data[p+1]<<16)|((ulong)data[p+2]<<24);
            Tx(slot,false,3,5,rgb);
        }
    }
    internal byte[] Snapshot(int slot)
    {
        if(!Known(ReadRange(slot,0x1000,16),ReadRange(slot,0x1c00,6)))throw new IOException("Неизвестный контроллер ENE");
        byte mode=Read(slot,0x8020);
        if(mode>1)throw new IOException("Неизвестный режим ENE");
        return [mode,..ReadRange(slot,0x8100,24)];
    }
    void Write(int slot,byte[] state)
    {
        if(state.Length!=25||state[0]>1)throw new InvalidDataException();
        Buffer(slot,state[1..]);
        if(Read(slot,0x8020)!=state[0])
        {
            Select(slot,0x8020);Tx(slot,false,1,2,state[0]);
            Select(slot,0x80a0);Tx(slot,false,1,2,1);
        }
        if(!Snapshot(slot).SequenceEqual(state))throw new IOException("ENE не подтвердил цвет");
    }
    internal Dictionary<int,byte[]> Apply(Dictionary<int,byte[]> target,Dictionary<int,byte[]> expected)
    {
        if(target.Count is <1 or >2 || target.Any(x=>x.Key is <0 or >1||x.Value.Length!=25||x.Value[0]>1))throw new InvalidDataException();
        var original=target.Keys.ToDictionary(i=>i,Snapshot);
        if(expected.Any(x=>!original[x.Key].SequenceEqual(x.Value)))throw new IOException("Цвет памяти изменён извне");
        var touched=new Stack<int>();
        try
        {
            foreach(var (i,data) in target)
            {
                if(original[i].SequenceEqual(data))continue;
                touched.Push(i);Write(i,data);
            }
            return original;
        }
        catch(Exception ex)
        {
            var errors=new List<Exception>{ex};
            foreach(var i in touched)try{Write(i,original[i]);}catch(Exception restore){errors.Add(restore);}
            throw new AggregateException(errors);
        }
    }
    internal void Animate(Dictionary<int,Strip> scenes,Task stop,NativeRam.Feed feed=null)
    {
        int n=0;
        var last=scenes.ToDictionary(x=>x.Key,x=>Frame(x.Value.Rgb));
        Unlock();
        while(!stop.IsCompleted)
        {
            var start=Environment.TickCount64;
            Lock();
            try
            {
                var pair=feed?.Pair;
                foreach(var (slot,strip) in scenes)
                {
                    if(n%12==0 && (Read(slot,0x8020)!=1 || !ReadRange(slot,0x8100,3).SequenceEqual(last[slot][..3])))
                        throw new IOException("DDR5 изменена извне");
                    int offset=slot*3;
                    var next=Frame(feed==null?NativeRam.Pack(strip.At(Strip.Now+0.01,slot)):
                        pair==null?strip.Rgb:(uint)(pair[offset]|pair[offset+1]<<8|pair[offset+2]<<16));
                    if(!last[slot].SequenceEqual(next))Buffer(slot,next);
                    last[slot]=next;
                }
            }
            finally{Unlock();}
            n++;
            try{stop.Wait((int)Math.Clamp(115-(Environment.TickCount64-start),10,115));}
            catch(AggregateException){break;}
        }
        Lock();
        foreach(var (slot,strip) in scenes)
        {
            var now=Snapshot(slot);
            if(now[0]==1 && now[1..].SequenceEqual(last[slot]))Write(slot,[1,..Frame(strip.Rgb)]);
        }
    }
}
