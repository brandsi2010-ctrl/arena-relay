using System.Buffers.Binary;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Channels;
var app=WebApplication.CreateBuilder(args).Build();
var rooms=new Dictionary<string,Room>();
var gate=new object();
var slots=new SemaphoreSlim(120);
app.UseWebSockets(new WebSocketOptions {KeepAliveInterval=TimeSpan.FromSeconds(15),KeepAliveTimeout=TimeSpan.FromSeconds(40)}); // 폰이 맵을 불러오는 동안 잠깐 응답이 없어도 유지
app.MapGet("/",()=>"Arena relay online");
app.MapGet("/rooms",(HttpContext c)=>{
 c.Response.Headers.CacheControl="no-store";
 c.Response.Headers.AccessControlAllowOrigin="*"; // 브라우저(아이패드) 판에서도 방 목록을 볼 수 있게
 lock(gate)return Results.Json(rooms.Values.Where(r=>!r.Started).Select(r=>new {
  code=r.Code,title=r.Title,players=r.Members.Count,locked=r.Password.Length>0
 }).ToArray());
});
app.Map("/match",async (HttpContext ctx)=>{
 if(!ctx.WebSockets.IsWebSocketRequest){ctx.Response.StatusCode=400;return;}
 if(!slots.Wait(0)){ctx.Response.StatusCode=503;return;}
 try{
 using var socket=await ctx.WebSockets.AcceptWebSocketAsync();
 var player=new Peer(socket);
 Room? room=null;
 using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
 lifetime.CancelAfter(TimeSpan.FromSeconds(20));
 var writer=Task.Run(async ()=>{
  try{await foreach(var (type,bytes) in player.Queue.Reader.ReadAllAsync(lifetime.Token))
   await socket.SendAsync(bytes,type,true,lifetime.Token);}
  catch{socket.Abort();}
 });
 try{
 const int TextMax=8192,BinaryMax=65536;
 var buf=new byte[TextMax];long window=0;int rate=0,volume=0;
 while(socket.State==WebSocketState.Open){
  int n=0;bool binary;
  while(true){
   var piece=await socket.ReceiveAsync(buf.AsMemory(n),lifetime.Token);
   if(piece.MessageType==WebSocketMessageType.Close)return;
   binary=piece.MessageType==WebSocketMessageType.Binary;
   if(binary&&room==null)return;
   n+=piece.Count;if(!binary&&n>TextMax)return;
   if(piece.EndOfMessage)break;if(n==buf.Length)return;
  }
  long now=Environment.TickCount64;
  if(now-window>=1000){window=now;rate=0;volume=0;}
  if(++rate>60||(volume+=n)>1_000_000)return;
  if(binary){lock(gate)room!.Relay(player,buf.AsSpan(0,n));continue;}
  using var doc=JsonDocument.Parse(buf.AsMemory(0,n),new JsonDocumentOptions{MaxDepth=6});
  var m=doc.RootElement;
  string S(string k)=>m.TryGetProperty(k,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString()!:"";
  string op=S("op");
  lock(gate){
   if(room==null){
    var name=S("name").Trim();var pw=S("password");var code=S("code").ToUpperInvariant();
    if(name.Length is <1 or >14||name.Any(char.IsControl)||(pw.Length>0 && pw.Length<6)||pw.Length>48){player.Error("invalid");continue;}
    var token=S("token");if(token.Length>64)token="";
    Room? r;
    if(op=="rejoin"){
     // 경기 중 끊긴 사람만, 방에 있을 때 쓰던 토큰으로 돌아올 수 있다
     if(token==""||!rooms.TryGetValue(code,out r)||!r.Keep||!r.Seats.TryGetValue(token,out int seat)){player.Error("gone");continue;}
     var old=r.Members.FirstOrDefault(p=>p.Token==token);
     if(old!=null){if(old==r.Members[0]){player.Error("denied");continue;}r.Members.Remove(old);r.Notify();old.Socket.Abort();}
     if(r.Members.Count>=10||r.Members.Any(p=>p.Id==seat)){player.Error("full");continue;}
     room=r;player.Name=name;player.Token=token;player.Id=seat;
     r.Members.Add(player);lifetime.CancelAfter(Timeout.Infinite);
     Array.Resize(ref buf,BinaryMax);
     player.Send(new {op="joined",id=player.Id,code});r.Notify();continue;
    }
    if(op=="create"){
     var title=S("title").Trim();
     if(title.Length is <1 or >32||title.Any(char.IsControl)||rooms.Values.Any(x=>x.Title==title)){player.Error("title");continue;}
     do{code=Convert.ToHexString(RandomNumberGenerator.GetBytes(5));}while(rooms.ContainsKey(code));
     rooms[code]=r=new Room(code,pw,title);
     r.Keep=m.TryGetProperty("keep",out var k)&&k.ValueKind==JsonValueKind.True;
    }else if(op!="join"||!rooms.TryGetValue(code,out r)||r.Password!=pw){player.Error("denied");continue;}
    if(r.Members.Count>=10){player.Error("full");continue;}
    if(r.Started){player.Error("started");continue;}
    if(r.Members.Any(p=>p.Name==name)){player.Error("duplicate");continue;}
    room=r;player.Name=name;player.Token=token;
    player.Id=Enumerable.Range(1,10).First(i=>!r.Members.Any(p=>p.Id==i));
    if(token!="")r.Seats[token]=player.Id;
    r.Members.Add(player);lifetime.CancelAfter(Timeout.Infinite);
    Array.Resize(ref buf,BinaryMax);
    player.Send(new {op="joined",id=player.Id,code});r.Notify();continue;
   }
   var host=room.Members[0];
   if(op=="start"&&host==player&&!room.Started&&(room.Keep||room.Members.Count>=2)){
    foreach(var gone in room.Seats.Where(q=>!room.Members.Any(p=>p.Token==q.Key)).ToArray())room.Seats.Remove(gone.Key);
    room.Started=true;room.Notify();continue;
   }
   if(op=="reopen"&&host==player&&room.Keep&&room.Started){room.Started=false;room.Notify();continue;}
   if(op=="kick"&&host==player&&m.TryGetProperty("id",out var kid)&&kid.TryGetInt32(out int target)){
    var bad=room.Members.FirstOrDefault(p=>p.Id==target&&p!=host);
    if(bad!=null){room.Seats.Remove(bad.Token);room.Members.Remove(bad);bad.Socket.Abort();room.Notify();}
    continue;
   }
   if(!room.Started)continue;
   if(op=="input"&&player!=host&&Numbers(m.GetProperty("input"),4,out var input)&&input[2] is >=0 and <=15&&input[3] is >=0 and <=10)
    host.Send(new {op="input",id=player.Id,input});
   if(op=="state"&&player==host){
    var rows=m.GetProperty("rows");
    if(rows.ValueKind!=JsonValueKind.Array||rows.GetArrayLength()!=room.Members.Count)continue;
    var list=new List<double[]>();
    foreach(var row in rows.EnumerateArray()){
     if(!Numbers(row,6,out var a)||!room.Members.Any(p=>p.Id==a[0])||list.Any(b=>b[0]==a[0]))break;
     list.Add(a);
    }
    if(list.Count==room.Members.Count)foreach(var peer in room.Members)if(peer!=host)peer.Send(new {op="state",rows=list});
   }
  }
 }
 }catch(Exception e) when(e is OperationCanceledException or WebSocketException or JsonException or InvalidOperationException or KeyNotFoundException){}
 finally{
  lock(gate){
   if(room!=null){
    // 이미 빠진 연결(내보냄, 같은 사람의 재접속)은 방에 영향을 주지 않는다
    bool inside=room.Members.Contains(player);
    bool ended=inside&&((room.Started&&!room.Keep)||room.Members[0]==player);
    room.Members.Remove(player);
    if(!inside){}
    else if(ended){
     if(rooms.GetValueOrDefault(room.Code)==room)rooms.Remove(room.Code);
     room.Started=false;
     foreach(var p in room.Members)p.Socket.Abort();
    }else room.Notify();
   }
  }
  player.Queue.Writer.TryComplete();lifetime.Cancel();await writer;
 }
 }finally{slots.Release();}
});
var port=Environment.GetEnvironmentVariable("PORT");
app.Run(port==null?"http://127.0.0.1:3100":"http://0.0.0.0:"+int.Parse(port));
static bool Numbers(JsonElement v,int n,out double[] a){
 a=new double[n];int i=0;
 if(v.ValueKind!=JsonValueKind.Array||v.GetArrayLength()!=n)return false;
 foreach(var x in v.EnumerateArray()){
  if(x.ValueKind!=JsonValueKind.Number||!x.TryGetDouble(out double d)||!double.IsFinite(d)||Math.Abs(d)>1e7)return false;
  a[i++]=d;
 }
 return true;
}
class Peer(WebSocket socket){
 public WebSocket Socket=socket;
 public int Id;public string Name="",Token="";
 public Channel<(WebSocketMessageType,byte[])> Queue=Channel.CreateBounded<(WebSocketMessageType,byte[])>(96);
 public void Send(object value){if(!Queue.Writer.TryWrite((WebSocketMessageType.Text,JsonSerializer.SerializeToUtf8Bytes(value))))Socket.Abort();}
 public void Send(byte[] data){if(!Queue.Writer.TryWrite((WebSocketMessageType.Binary,data)))Socket.Abort();}
 public void Error(string reason)=>Send(new {op="error",reason});
}
class Room(string code,string password,string title){
 public string Title=title;
 public string Code=code,Password=password;
 public bool Started;
 public bool Keep;                          // 경기 중 한 명이 끊겨도 방을 유지하고 재접속을 받는다
 public Dictionary<string,int> Seats=new(); // 기기 토큰 -> 플레이어 번호
 public List<Peer> Members=new();
 // 게임 자료 전달. 한 메시지 = [받을 번호 1바이트][길이 4바이트 LE][내용] 반복.
 // 방장은 아무에게나, 참가자는 방장에게만 보낼 수 있다. 받는 쪽에는 [보낸 번호][내용]으로 간다.
 public void Relay(Peer from,ReadOnlySpan<byte> d){
  if(!Members.Contains(from))return;
  var host=Members[0];
  while(d.Length>=5){
   int to=d[0];int len=BinaryPrimitives.ReadInt32LittleEndian(d[1..]);
   if(len<0||len>d.Length-5)return;
   var peer=from==host?Members.FirstOrDefault(p=>p.Id==to&&p!=host):host;
   if(peer!=null){
    var o=new byte[len+1];o[0]=(byte)from.Id;d.Slice(5,len).CopyTo(o.AsSpan(1));
    peer.Send(o);
   }
   d=d[(5+len)..];
  }
 }
 public void Notify(){
  var roster=Members.Select(p=>new {id=p.Id,name=p.Name,team=p.Id%2==1?"A":"B"}).ToArray();
  foreach(var p in Members)p.Send(new {op="roster",roster,started=Started});
 }
}

