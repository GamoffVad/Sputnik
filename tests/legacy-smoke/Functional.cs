#if NET40
using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Sputnik;

internal static class Functional
{
    static void Check(bool success, string step)
    {
        if (!success) throw new Exception("Failed: " + step);
        Console.WriteLine("PASS " + step);
    }

    internal static void Run(string[] args)
    {
        var root = Path.GetFullPath(args[0]);
        var first = Directory.CreateDirectory(Path.Combine(root,"first")).FullName;
        var second = Directory.CreateDirectory(Path.Combine(root,"second")).FullName;
        var folder = Directory.CreateDirectory(Path.Combine(root,"folder")).FullName;
        var transfers = new DataTransfer(first);
        var text = "Заметка 👋 <тест> & \"кавычки\" + \nстрока 2";
        var note = new StickyNotes.Note("n01", new[] {
            new StickyNoteContent.BlockData("text",new[] { new StickyNoteContent.InlineData("run",text,true) })
        }, Left:42.5, Pinned:true, Created:1786532529000L);
        File.WriteAllText(Path.Combine(first,"notes.json"),JsonSerializer.Serialize(new[]{note}));
        var dates = new PersonalDates(first);
        dates.Save(new PersonalDate("d1","День рождения","birthday",2,29,2000,540,new[]{0,1},"mar1"));
        Check(dates.Load().Single().LeapRule=="mar1","birthday and leap day");
        var history = new ChatHistory(first);
        string id=history.Create();
        history.Append(id,"user","Сообщение");
        history.Append(id,"assistant","Ответ");
        Check(new ChatHistory(first).Active()["messages"][1]["content"].GetValue<string>()=="Ответ","chat history");
        var settings = Path.Combine(first,"model.json");
        var draft = new JsonObject { ["url"]=args[1],["model"]="stub",["key"]="sample-test-key" };
        ModelClient.SaveModel(settings,draft);
        Check(!File.ReadAllText(settings).Contains("sample-test-key") &&
            ModelClient.SavedKey(settings)=="sample-test-key","DPAPI key round trip");
        using (var http = ModelClient.CreateHttpClient())
        {
            var models = ModelClient.ListModelsAsync(http,settings,null).GetAwaiter().GetResult();
            Check(models.Models.Single()=="stub","model discovery");
            string reply=ModelClient.SendAsync(http,settings,null,
                new JsonArray(new JsonObject{["role"]="user",["content"]="Привет!"}),false).GetAwaiter().GetResult();
            Check(reply=="Тестовый ответ","chat request and reply");
            using (var redirect=http.GetAsync(args[1]+"/redirect").GetAwaiter().GetResult())
                Check((int)redirect.StatusCode==302,"chat redirects blocked");
            using (var cancel=new System.Threading.CancellationTokenSource())
            {
                cancel.CancelAfter(200);
                bool canceled=false;
                try { http.GetAsync(args[1]+"/slow",cancel.Token).GetAwaiter().GetResult(); }
                catch (OperationCanceledException) { canceled=true; }
                Check(canceled,"cancel pending request");
            }
            if (args.Contains("--online"))
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("Sputnik-compatibility-test");
                using var response=http.GetAsync("https://api.github.com/").GetAwaiter().GetResult();
                var info=JsonNode.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
                Check(response.IsSuccessStatusCode && info["current_user_url"]!=null,"GitHub HTTPS with certificate validation");
            }
        }
        var github = new GitHubSettings("fixture/sample","","","example-token");
        var send = typeof(GitHubSettings).GetMethod("Send", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        HttpResponseMessage RepoCall(HttpMethod method, string path, string body=null) =>
            (HttpResponseMessage)send.Invoke(github,new object[]{method,args[1]+path,"application/vnd.github+json",body});
        using (var user = RepoCall(HttpMethod.Get,"/user"))
            Check(user.Headers.TryGetValues("X-OAuth-Scopes",out var scopes) && string.Join(",",scopes).Contains("repo"),
                "GitHub token scopes preserved on loopback");
        using (var put = RepoCall(HttpMethod.Put,"/contents","{\"message\":\"Сохранить\"}"))
            Check(put.IsSuccessStatusCode && !put.Headers.Contains("X-OAuth-Scopes"),"GitHub PUT and absence of optional headers on loopback");
        var a=new FolderSync(first);
        var b=new FolderSync(second);
        var local=a.Collect();
        var state=a.Merge("default",local,new JsonObject[0]);
        FolderSync.Publish(folder,state);
        var inbound=b.Merge("default",b.Collect(),FolderSync.ReadPeers(folder));
        Check(b.Apply("default",inbound),"folder sync");
        Check(StickyNotes.Load(second).Single().Content.Single().Inlines.Single().Text==text &&
            new PersonalDates(second).Load().Single().Day==29,"peer notes and dates");
        Check(!b.Apply("default",b.Merge("default",b.Collect(),FolderSync.ReadPeers(folder))),"idempotent sync");
        var third = Directory.CreateDirectory(Path.Combine(root,"third")).FullName;
        var import=new DataTransfer(third);
        Check(import.Import(transfers.Create("notes")).Count==1 &&
            StickyNotes.Load(third).Single().Pinned,"notes export/import");
        var sample = new JsonObject { ["b"] = 1, ["a"] = "Ж+<\"&👋\n" };
        Check(FolderSync.Canonical(sample) == """{"a":"\u0416\u002B\u003C\u0022\u0026\uD83D\uDC4B\n","b":1}""",
            "same canonical Unicode sync bytes as modern .NET");
        var package=PetPackages.Stage(Path.Combine(root,"sample.pet"),Path.Combine(root,"pending"),Path.Combine(root,"pets"));
        Check(package!=null && Directory.GetFiles(Path.Combine(root,"pending"),"*.png",SearchOption.AllDirectories).Length==1,"ZIP pet import");
        var pair=SshKeys.Generate();
        SshKeys.Validate(pair.Private);
        Check(pair.Public.StartsWith("ssh-rsa ") && pair.Private.Contains("BEGIN RSA PRIVATE KEY"),"key generation and import");
        string host="127.0.0.1";
        int port=int.Parse(args[2]);
        string seen=SftpKeyInstall.ProbeFingerprint(host,port);
        Check(seen==args[3],"SFTP host fingerprint");
        var server=new SftpSettings(host,port,"test","test-password","/sync",seen);
        server=SftpSettings.From(server.ToConfig(true));
        bool mismatch=false;
        try { SftpSync.Test(server with {Fingerprint="mismatch"},out _); }
        catch (InvalidOperationException e) { mismatch=e.Message.Contains("изменился"); }
        Check(mismatch,"reject changed SFTP host key");
        SftpSync.Test(server,out var pinned);
        Check(pinned==seen,"SFTP password login");
        SftpFolders.Create(server,"/","data");
        Check(SftpFolders.List(server,"/").Folders.Contains("data"),"SFTP folder browser");
        SftpKeyInstall.Install(host,port,"test","test-password",seen,pair.Public);
        var byKey=server with { Key=pair.Private,Password="" };
        SftpSync.Test(byKey,out _);
        var published=Directory.GetFiles(Path.Combine(folder,"Sputnik-sync-v1"),"*.json").Single();
        SftpSync.Upload(byKey,published);
        SftpSync.Upload(server,published);
        var cache=Path.Combine(root,"cache");
        SftpSync.Download(byKey,cache);
        Check(FolderSync.Canonical(FolderSync.ReadPeers(cache).Single())==FolderSync.Canonical(state),
            "SFTP key login, upload, overwrite, download");
        for (int i = 4; i + 1 < args.Length; i++)
            if (args[i] == "--pet-dir") ExercisePet(Path.GetFullPath(args[++i]));
    }

    // Read existing installed assets in place. Never load a live user's settings.
    private static void ExercisePet(string source)
    {
        var manifest=JsonNode.Parse(File.ReadAllText(Path.Combine(source,"pet.json")));
        var renderer=new PetFrameRenderer();
        int frames=0, sheets=0, clips=0;
        long peak=0;
        byte[] buffer=null;
        foreach (var clip in manifest["animations"].AsArray())
        {
            int width=clip["frameWidth"].GetValue<int>(), height=clip["frameHeight"].GetValue<int>();
            int columns=clip["columns"].GetValue<int>(), expected=clip["frameCount"].GetValue<int>();
            int shown=0;
            var parts=clip["sheets"] as JsonArray ?? new JsonArray(new JsonObject { ["file"]=clip["file"].ToString(),["frames"]=expected });
            foreach (var part in parts)
            {
                string path=Path.GetFullPath(Path.Combine(source,part["file"].ToString()));
                if (!path.StartsWith(source.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("A sheet is outside the pet directory");
                var atlas=PetAtlas.Read(path,buffer);
                buffer=atlas.Pixels;
                sheets++;
                int count=part["frames"].GetValue<int>();
                for(int index=0; index<count; index++)
                {
                    var cell=renderer.ReadFrame(atlas,index,columns,width,height);
                    if(cell.PixelWidth!=width || cell.PixelHeight!=height) throw new InvalidDataException("Wrong cell dimensions");
                    shown++;
                }
                using(var process=System.Diagnostics.Process.GetCurrentProcess())
                    peak=Math.Max(peak,process.PrivateMemorySize64);
            }
            if(shown!=expected) throw new InvalidDataException("Unexpected number of frames");
            frames+=shown;
            clips++;
        }
        renderer.Release();
        Check(clips>0 && frames>0,manifest["id"]+" decoded "+clips+" animations, "+sheets+" sheets, "+frames+" frames, peak private "+(peak/1048576)+" MiB");
    }
}
#endif
