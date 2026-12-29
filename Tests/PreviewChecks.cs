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
    sealed class Feed(Func<HttpRequestMessage,HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => Task.FromResult(respond(request));
    }
    internal static async Task Run(Action<bool,string> check)
    {
        foreach (bool offline in new[] {true,false})
        {
            using var client = new HttpClient(new NetworkFailure(offline));
            try { await Releases.Latest(false,client); check(false,"expected network error"); }
            catch (HttpRequestException e) { check(offline ? e.Message.Contains("недоступен") : e.Message.Contains("ограничил"),"offline/rate limit"); }
        }
        var dir = Directory.CreateTempSubdirectory("XPC-test-").FullName;
        var file = Path.Combine(dir,"settings.json");
        var prefs = Preferences.Load(file);
        check(prefs.Direct && prefs.Automatic && !prefs.Preview,"first launch");
        prefs.LastTag = "v1.3.1"; prefs.Last = DateTime.Now; prefs.LastPreview = false;
        prefs.Direct = false; prefs.Automatic = false; prefs.Preview = true; prefs.Skip = "v2.0.0"; prefs.Write(file);
        check(Preferences.Load(file) is {LastTag:"v1.3.1", LastPreview:false, Last:not null, Direct:false, Automatic:false, Preview:true, Skip:"v2.0.0"},"repeat launch");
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
        var stable132=new Release("v1.3.2","",4,null);
        var candidate14=Fixture("v1.4.0-preview.1",true);
        check(Releases.Select(candidate14,false,stable132)==stable132&&Releases.Select(candidate14,true,stable132)?.Tag=="v1.4.0-preview.1","1.4 preview channel");
        check(Releases.Newer("v1.4.0","1.4.0-preview.1")&&!Releases.Newer("v1.4.0-preview.1","1.4.0"),"1.4 release order");
        foreach (bool previews in new[]{ false, true })
        {
            var final = Fixture("v1.4.0",false);
            foreach (var oldVersion in new[]{stable132,new Release("v1.4.0-preview.1","",4,null)})
                check(Releases.Select(final,previews,oldVersion)?.Tag=="v1.4.0","stable upgrade");
            check(!Releases.Newer("v1.4.0","1.4.0"),"no update loop");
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
        check(Releases.Newer("v1.3.1","1.3.0") && Releases.Newer("1.3.2","v1.3.1"),"released upgrades");
        check(!Releases.Newer("1.3.2","v1.3.2") && !Releases.Newer("1.3.2-preview","v1.3.2"),"prefix and preview");
        HttpResponseMessage Json(object value) => new(System.Net.HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(value)) };
        using (var channel = new HttpClient(new Feed(req => req.RequestUri.Query == ""
            ? Json(Fixture("v9.0.0",false)) : Json(new[]{ Fixture("v9.1.0-preview",true), Fixture("v9.1.0-preview.2",true) }))))
        {
            check((await Releases.Check(false,channel)).Next.Tag == "v9.0.0","stable feed");
            check((await Releases.Check(true,channel)).Next.Tag == "v9.1.0-preview.2","preview feed");
        }
        using (var partial = new HttpClient(new Feed(req => req.RequestUri.Query == "" ? Json(Fixture("v9.0.0",false)) : new(System.Net.HttpStatusCode.Forbidden))))
            check((await Releases.Check(true,partial)) is { StableOnly:true, Next.Tag:"v9.0.0" },"preview failure retains stable");
        using (var current = new HttpClient(new Feed(_ => Json(Fixture("v1.3.0",false)))))
            check((await Releases.Check(false,current)) is {Next:null} state && state.Tag == "v1.3.0","latest without update");
        byte[] data = [1,2,3,4];
        var hash = Convert.ToHexString(SHA256.HashData(data));
        var sum = hash + "  " + Release.Asset + "\r\n";
        string latestLink = "https://github.com/" + Release.Repo + "/releases/tag/v9.0.0";
        using var fallbackClient = new HttpClient(new Feed(req =>
        {
            if (req.RequestUri.Host == "api.github.com") return new(System.Net.HttpStatusCode.Forbidden);
            if (req.RequestUri.AbsolutePath.EndsWith("/latest"))
                return new(System.Net.HttpStatusCode.Redirect) { Headers = { Location = new Uri(latestLink) } };
            if (req.RequestUri.AbsolutePath.EndsWith(".sha256")) return new(System.Net.HttpStatusCode.OK) { Content = new StringContent(sum) };
            if (req.Method != HttpMethod.Head) throw new Exception("EXE requested before confirmation");
            return new(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(data) };
        }));
        var backup = await Releases.Check(true,fallbackClient);
        check(backup.StableOnly && backup.Warning.Contains("403") && backup.Next is { Size:4,Tag:"v9.0.0" } && backup.Next.Digest == "sha256:"+hash,"public fallback");
        latestLink = "https://other.invalid/releases/tag/v9.0.0";
        Reject(()=>Releases.Check(false,fallbackClient).GetAwaiter().GetResult(),"foreign latest redirect");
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
        check(Rules.Analyze(blocks).Single(x=>x.Id=="LOG-BSOD").Level==Status.История,"no current BSOD");
        blocks[1].Rows.Add(Event(2)); EventReview.Apply(blocks,now);
        check(Rules.Analyze(blocks).Single(x=>x.Id=="LOG-BSOD").Level==Status.Внимание,"repeated recent incidents");
        check(Rules.Analyze(blocks).Single(x=>x.Id=="NET") is {Level:Status.Пропущено, Completed:false},"offline skipped");
        check(Rules.Analyze([new("SMART",[],"отказано в доступе")]).Single(x=>x.Id=="SMART").Level==Status.Разрешение,"permission");
        check(Rules.Analyze([new("SMART",[],"NotSupportedException")]).Single(x=>x.Id=="SMART").Level==Status.НеПоддерживается,"unsupported");
    }
}
