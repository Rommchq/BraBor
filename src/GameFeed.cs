using System.Net;
using System.Net.Sockets;
using System.Text;

// A local, receive-only CS2 game state integration. No game memory access.
sealed class GameFeed:IDisposable
{
    internal const int Port=42873;
    internal const string Config="""
"BraBor"
{
    "uri" "http://127.0.0.1:42873/brabor"
    "timeout" "1.0"
    "buffer" "0.1"
    "throttle" "0.1"
    "heartbeat" "1.0"
    "data"
    {
        "player_id" "1"
        "player_state" "1"
        "round" "1"
    }
}
""";
    readonly TcpListener server=new(IPAddress.Loopback,Port);
    readonly CancellationTokenSource stop=new();
    internal volatile GameCues.State Pending;
    internal GameFeed()
    {
        server.Server.ExclusiveAddressUse=true;
        server.Start(3);
        _=Listen(stop.Token);
    }
    async Task Listen(CancellationToken token)
    {
        while(!token.IsCancellationRequested)
        {
            try
            {
                using var client=await server.AcceptTcpClientAsync(token);
                using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
                limit.CancelAfter(900);
                using var stream=client.GetStream();
                var b=new byte[4096];
                int n=0,split=-1;
                while(n<b.Length && split<0)
                {
                    int count=await stream.ReadAsync(b.AsMemory(n),limit.Token);
                    if(count==0)break;
                    n+=count;
                    split=b.AsSpan(0,n).IndexOf("\r\n\r\n"u8);
                }
                if(split<0)continue;
                var lines=Encoding.ASCII.GetString(b,0,split).Split("\r\n");
                if(!lines[0].StartsWith("POST /brabor HTTP/1."))continue;
                var length=lines.FirstOrDefault(x=>x.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase));
                if(length==null||!int.TryParse(length[15..],out int size)||size is <2 or >65536)continue;
                int have=n-split-4;
                if(have>size)continue;
                var body=new byte[size];
                Array.Copy(b,split+4,body,0,have);
                await stream.ReadExactlyAsync(body.AsMemory(have),limit.Token);
                await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(),limit.Token);
                using var json=JsonDocument.Parse(body,new(){MaxDepth=12});
                Pending=GameCues.Parse(json.RootElement);
            }
            catch(Exception e) when(e is IOException or SocketException or OperationCanceledException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException or InvalidDataException)
            {if(token.IsCancellationRequested)return;}
        }
    }
    public void Dispose(){stop.Cancel();server.Stop();stop.Dispose();}
}
