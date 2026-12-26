using System.Security.Cryptography;
using System.Text.Json;
using System.Net.Http;
static class PreviewChecks
{
    sealed class NetworkFailure(bool offline) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (offline) throw new HttpRequestException("offline");
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.TooManyRequests));
        }
    }
    internal static async Task Run(Action<bool,string> check)
    {
        foreach (bool offline in new[] {true,false})
        {
            using var client = new HttpClient(new NetworkFailure(offline));
            try { await Releases.Latest(false,client); check(false,"expected network error"); }
            catch (HttpRequestException e) { check(offline ? e.Message == "offline" : e.Message.Contains("ограничил"),"offline/rate limit"); }
        }
        var dir = Directory.CreateTempSubdirectory("XPC-test-").FullName;
        var file = Path.Combine(dir,"settings.json");
        var prefs = Preferences.Load(file);
        check(prefs.Direct && prefs.Automatic && !prefs.Preview,"first launch");
        prefs.Direct = false; prefs.Automatic = false; prefs.Preview = true; prefs.Skip = "v2.0.0"; prefs.Write(file);
        check(Preferences.Load(file) is {Direct:false, Automatic:false, Preview:true, Skip:"v2.0.0"},"repeat launch");
        check(Releases.Newer("v1.2.2","1.2.2-preview"),"final after preview");
        check(!Releases.Newer("v1.2.2-preview.12","1.2.2"),"preview downgrade");
        check(Releases.Newer("v1.2.2-preview.10","1.2.2-preview.9"),"numeric preview");
        check(!Releases.Newer("v1.2.0",Core.Version) && !Releases.Newer(Core.Version,Core.Version),"no downgrade or repeat");
        check(Releases.Newer("v1.3.0-preview","1.2.3-preview") && !Releases.Newer("v1.3.0-preview","1.3.0"),"1.3 release order");
        check(Releases.Newer("v1.10.0","1.9.9"),"numeric minor");
        void Reject(Action action, string name)
        {
            try { action(); } catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { check(true,name); return; }
            check(false,name);
        }
        Reject(()=>Releases.Parse("v2.0.0/evil"),"invalid tag");
        check(!Releases.TrustedRedirect(new Uri("https://release-assets.githubusercontent.com.invalid/f")) &&
            !Releases.TrustedRedirect(new Uri("http://objects.githubusercontent.com/f")) &&
            Releases.TrustedRedirect(new Uri("https://release-assets.githubusercontent.com/f")), "cdn");
        JsonElement Fixture(string tag, bool preview, string spoof = "")
        {
            var url = new Release(tag,"",4,null).Url;
            return JsonSerializer.SerializeToElement(new { tag_name=tag, prerelease=preview, draft=false, body="notes",assets=new[]{
                new {name=Release.Asset,size=4,browser_download_url=spoof+url},
                new {name=Release.Asset+".sha256",size=128,browser_download_url=url+".sha256"} }});
        }
        var previous = new Release("v1.2.3-preview","",1,null);
        var candidate = Fixture("v1.3.0-preview",true);
        foreach (var channel in new[] {false,true})
            check(Releases.Select(Fixture("v1.3.0",false),channel,new Release("v1.3.0-preview","",1,null))?.Tag=="v1.3.0","preview to stable, previews enabled: "+channel);
        check(Releases.Select(candidate,false,previous)==previous && Releases.Select(candidate,true,previous)?.Tag=="v1.3.0-preview","1.3 opt-in");
        check(Releases.Select(Fixture("v9.1.0",false),false)?.Notes == "notes","stable available");
        check(Releases.Select(Fixture("v1.2.0",false),false)==null,"no update");
        check(Releases.Select(Fixture("v9.1.0-preview",true),false)==null && Releases.Select(Fixture("v9.1.0-preview",true),true)!=null,"preview opt-in");
        Reject(()=>Releases.Select(Fixture("v9.1.0",false,"https://other.invalid/"),false),"foreign origin");
        byte[] data = [1,2,3,4];
        var hash = Convert.ToHexString(SHA256.HashData(data));
        var sum = hash + "  " + Release.Asset + "\r\n";
        check(Releases.Checksum(sum,"sha256:"+hash.ToLowerInvariant()) == hash,"valid checksum");
        Reject(()=>Releases.Checksum(sum,"sha256:abc"),"digest mismatch");
        Reject(()=>Releases.Checksum(hash+"  bad.exe",null),"wrong asset");
        await Releases.Copy(new MemoryStream(data),Stream.Null,4,hash,null,default);
        Reject(()=>Releases.Copy(new MemoryStream([1,2,3,5]),Stream.Null,4,hash,null,default).GetAwaiter().GetResult(),"corrupt");
        Reject(()=>Releases.Copy(new MemoryStream(data),Stream.Null,5,hash,null,default).GetAwaiter().GetResult(),"interrupted");
        Reject(()=>Releases.Copy(new MemoryStream(data),Stream.Null,3,hash,null,default).GetAwaiter().GetResult(),"oversize");
        var target = Path.Combine(dir,"old.exe"); var stage = Path.Combine(dir,"new.exe");
        File.WriteAllText(target,"old"); File.WriteAllText(stage,"new");
        using (File.OpenRead(target)) Reject(()=>Installer.Swap(target,stage,()=>true),"locked target");
        check(File.ReadAllText(target)=="old","replace failure preserves old");
        Reject(()=>Installer.Swap(target,stage,()=>false),"startup failure");
        check(File.ReadAllText(target)=="old","rollback");
        File.WriteAllText(stage,"new");
        Installer.Swap(target,stage,()=>File.ReadAllText(target)=="new");
        check(File.ReadAllText(target)=="new","successful update");
        File.Delete(target); File.Delete(file); Directory.Delete(dir);
        var now = new DateTime(2026,1,16,12,0,0);
        Row Event(int hours) => new() { ["Дата"]=now.AddHours(-hours).ToString("s"), ["Описание"]="BSOD", ["Количество"]="1" };
        var old = Event(200); var fresh = Event(1);
        List<Block> blocks = [new("Windows",[new(){["Загрузка"]=now.AddHours(-2).ToString("s")}]),new("System",[old,fresh]),new("Проверка сети",[Network.Disabled()])];
        EventReview.Apply(blocks,now);
        check(EventReview.Matches(fresh,1,now) && !EventReview.Matches(old,1,now) && EventReview.Matches(old,4,now) && !EventReview.Matches(old,3,now),"boot and periods");
        check(Rules.Analyze(blocks).Single(x=>x.Id=="LOG-BSOD").Level==Status.Норма,"no current BSOD");
        blocks[1].Rows.Add(Event(2)); EventReview.Apply(blocks,now);
        check(Rules.Analyze(blocks).Single(x=>x.Id=="LOG-BSOD").Level==Status.Внимание,"repeated recent incidents");
        check(Rules.Analyze(blocks).Single(x=>x.Id=="NET") is {Level:Status.Пропущено, Completed:false},"offline skipped");
        check(Rules.Analyze([new("SMART",[],"отказано в доступе")]).Single(x=>x.Id=="SMART").Level==Status.Разрешение,"permission");
        check(Rules.Analyze([new("SMART",[],"NotSupportedException")]).Single(x=>x.Id=="SMART").Level==Status.НеПоддерживается,"unsupported");
    }
}
