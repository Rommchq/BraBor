using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using System.Runtime.InteropServices;

// Desktop pixels stay on the GPU. Only a small mip level reaches the CPU.
sealed class DesktopFrame:IDisposable
{
    ID3D11Device device;
    ID3D11DeviceContext context;
    IDXGIOutputDuplication screen;
    ID3D11Texture2D mip,small;
    ID3D11ShaderResourceView view;
    uint level;
    byte[] pixels;
    readonly string display;
    int turns;
    public DesktopFrame(string display="")
    {
        this.display=display;
        try
        {
            using var factory=DXGI.CreateDXGIFactory1<IDXGIFactory1>();
            for(uint i=0;factory.EnumAdapters1(i,out var adapter).Success;i++)
            using(adapter)
            for(uint j=0;adapter.EnumOutputs(j,out var output).Success;j++)
            using(output)
            {
                var info=output.Description;
                if(!info.AttachedToDesktop)continue;
                if(display=="" ? info.DesktopCoordinates.Left!=0||info.DesktopCoordinates.Top!=0 : info.DeviceName!=display)continue;
                turns=Math.Clamp((int)info.Rotation-1,0,3);
                using var monitor=output.QueryInterface<IDXGIOutput1>();
                D3D11.D3D11CreateDevice(adapter,DriverType.Unknown,DeviceCreationFlags.BgraSupport,
                    new[]{FeatureLevel.Level_11_0},out device,out context).CheckError();
                screen=monitor.DuplicateOutput(device);
                return;
            }
            throw new IOException("Основной экран недоступен");
        }
        catch{Dispose();throw;}
    }
    void Allocate(Texture2DDescription d)
    {
        uint w=d.Width,h=d.Height;
        while(w>112 && h>48){w>>=1;h>>=1;level++;}
        d.MipLevels=level+1;
        d.BindFlags=BindFlags.ShaderResource|BindFlags.RenderTarget;
        d.MiscFlags=ResourceOptionFlags.GenerateMips;
        d.CPUAccessFlags=CpuAccessFlags.None;
        d.Usage=ResourceUsage.Default;
        mip=device.CreateTexture2D(d);
        view=device.CreateShaderResourceView(mip);
        d.Width=w;d.Height=h;d.MipLevels=1;d.BindFlags=BindFlags.None;
        d.MiscFlags=ResourceOptionFlags.None;d.Usage=ResourceUsage.Staging;d.CPUAccessFlags=CpuAccessFlags.Read;
        small=device.CreateTexture2D(d);
        pixels=new byte[w*h*4];
    }
    DesktopFrame replacement;
    int lost;
    public Color[] Read(bool bars)
    {
        if(replacement!=null)return replacement.Read(bars);
        try{return Acquire(bars);}
        catch(SharpGen.Runtime.SharpGenException e) when(e.HResult==unchecked((int)0x887A0026) && lost<5)
        {
            Dispose();
            Thread.Sleep(120);
            replacement=new DesktopFrame(display){lost=lost+1};
            return null;
        }
    }
    Color[] Acquire(bool bars)
    {
        var result=screen.AcquireNextFrame(15,out var info,out var resource);
        if(result==Vortice.DXGI.ResultCode.WaitTimeout)return null;
        result.CheckError();
        try
        {
            // Cursor-only updates may carry a placeholder texture.
            if(info.LastPresentTime==0)return null;
            using var src=resource.QueryInterface<ID3D11Texture2D>();
            if(mip==null)Allocate(src.Description);
            context.CopySubresourceRegion(mip,0,0,0,0,src,0);
            context.GenerateMips(view);
            context.CopySubresourceRegion(small,0,0,0,0,mip,level);

            var d=small.Description;
            int w=(int)d.Width,h=(int)d.Height;
            var map=context.Map(small,0,MapMode.Read,Vortice.Direct3D11.MapFlags.None);
            try{for(int y=0;y<h;y++)Marshal.Copy(map.DataPointer+y*(int)map.RowPitch,pixels,y*w*4,w*4);}
            finally{context.Unmap(small,0);}
            if(turns==0)return AmbientMath.Sample(pixels,w,h,bars);
            var rotated=Rotate(pixels,w,h,turns);
            return AmbientMath.Sample(rotated,turns==2?w:h,turns==2?h:w,bars);
        }
        finally{resource.Dispose();screen.ReleaseFrame();}
    }
    internal static byte[] Rotate(byte[] src,int w,int h,int turn)
    {
        var dst=new byte[src.Length];
        for(int y=0;y<h;y++)for(int x=0;x<w;x++)
        {
            int index=turn switch{1=>x*h+h-1-y,2=>w*h-1-y*w-x,3=>(w-1-x)*h+y,_=>y*w+x};
            Buffer.BlockCopy(src,4*(y*w+x),dst,4*index,4);
        }
        return dst;
    }
    public void Dispose()
    {
        replacement?.Dispose();view?.Dispose();small?.Dispose();mip?.Dispose();screen?.Dispose();context?.Dispose();device?.Dispose();
    }
}
