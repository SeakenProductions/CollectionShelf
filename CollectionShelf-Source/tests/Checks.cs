using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
namespace CollectionShelf {
    // All fixtures are synthetic. No calls to Patreon, local account or browser.
    public class Fixture : ITransport {
        public bool More,Offline,Extra,UseMeta,Loop,FailImage;
        public int Calls,Members;
        public byte[] Clip;
        public List<string> Media=new List<string>();
        public string Item(string id,bool open,string title,string type) {
            return new JavaScriptSerializer().Serialize(new{
                id=id,type="post",attributes=new{title=title,current_user_can_view=open,post_type=type,
                    published_at="2026-03-"+(Int32.Parse(id)%20+1).ToString("00")+"T14:00:00Z",content="<p>Notes &amp; details</p>"},
                relationships=new{campaign=new{data=new{id="42"}},collections=new{data=new[]{new{id="123"}}},
                    images=new{data=new[]{new{id="500"}}},media=new{data=new[]{new{id="501"}}}}
            });
        }
        public Task<string> Page(string p,string session,CancellationToken ct) {
            Calls++;ct.ThrowIfCancellationRequested();
            if(Offline)throw new Notice("Offline test");
            if(!String.IsNullOrEmpty(session))Members++;
            if(p=="/collection/123?view=expanded")return Task.FromResult(UseMeta?"<html/>":"<title>Field Notes | Collection</title><script>{\"campaign\":{\"data\":{\"id\":\"42\"}}}</script>");
            if(p=="/api/collections/123?include=campaign")return Task.FromResult("{\"data\":{\"id\":\"123\",\"attributes\":{\"campaign_id\":\"42\",\"title\":\"Field Notes\"}}}");
            if(p.StartsWith("/api/posts/")) {
                string id=p.Split('/')[3].Split('?')[0];
                return Task.FromResult("{\"data\":"+Item(id,id!="112","Studio","image_file")+
                    ",\"included\":[{\"type\":\"media\",\"id\":\"500\",\"attributes\":{\"file_name\":\"art.png\",\"image_urls\":{\"original\":\"https://c10.patreonusercontent.com/file.png\"}}},"+
                    "{\"type\":\"media\",\"id\":\"501\",\"attributes\":{\"media_type\":\"video\",\"owner_relationship\":\"video_preview\",\"display\":{\"url\":\"https://stream.mux.com/teaser.m3u8\"}}}]}");
            }
            if(!p.Contains("campaign_id%5D=42")||!p.Contains("collection_id%5D=123"))throw new Exception("scope");
            var data=new List<string>();
            bool second=p.Contains("cursor%5D=");
            if(!second) {
                data.Add(Item("111",true,"The first cut","video_external_file"));
                data.Add(Item("112",false,"Studio session","audio_file"));
                data.Add(Item("113",true,"A study in color","image_file"));
                data.Add(Item("114",true,"Notes from the road","text_only"));
                data.Add(Item("115",true,"The long way home","podcast"));
                data.Add(Item("116",true,"Design files","image_file"));
            }
            if(Extra)data.Add(Item("118",true,"Weekend sketch","image_file"));
            if(second)data.Add(Item("117",true,"The final take","video_external_file"));
            string pages=Loop||(More&&!second)?",\"links\":{\"next\":\"https://outside.invalid/ignored\"},\"meta\":{\"pagination\":{\"cursors\":{\"next\":\"part2\"}}}":"";
            return Task.FromResult("{\"data\":["+String.Join(",",data)+"],\"included\":[{\"type\":\"campaign\",\"id\":\"42\",\"attributes\":{\"name\":\"North Studio\"}}]"+pages+"}");
        }
        public Task<string> Manifest(Uri u,CancellationToken ct){
            return Task.FromResult("#EXTM3U\n#EXTINF:2,\nsegment.ts\n#EXT-X-ENDLIST\n");
        }
        public Task<long> Copy(Uri u,Stream output,CancellationToken ct){
            ct.ThrowIfCancellationRequested();
            if(FailImage){output.WriteByte(1);throw new Notice("Image unavailable");}
            var b=Clip??Encoding.UTF8.GetBytes("Synthetic test data");
            Media.Add(u.AbsoluteUri);output.Write(b,0,b.Length);
            return Task.FromResult((long)b.Length);
        }
    }
    static class Checks {
        static int count;
        static void Check(bool ok,string name){if(!ok)throw new Exception(name);count++;}
        static void Reject(Action a,string name) {
            try {a();} catch(Notice){count++;return;}
            throw new Exception("Accepted "+name);
        }
        static void Pump(Task t) {
            var frame=new DispatcherFrame();
            t.ContinueWith(task=>frame.Continue=false);
            if(!t.IsCompleted)Dispatcher.PushFrame(frame);
            t.GetAwaiter().GetResult();
        }
        static void Snap(Desktop d,string file){
            if(Environment.GetEnvironmentVariable("SHELF_PREVIEW")!="1")return;
            var root=(FrameworkElement)d.View.Content;
            root.Measure(new Size(1024,750));root.Arrange(new Rect(0,0,1024,750));root.UpdateLayout();
            var bmp=new RenderTargetBitmap(1024,750,96,96,PixelFormats.Pbgra32);
            var vis=new DrawingVisual();
            using(var g=vis.RenderOpen()){
                g.DrawRectangle(d.View.Background,null,new Rect(0,0,1024,750));
                g.DrawRectangle(new VisualBrush(root),null,new Rect(0,0,1024,750));
            }
            bmp.Render(vis);
            var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
            using(var s=File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,file)))enc.Save(s);
        }
        [STAThread] static int Main(){
            string root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"CollectionShelf-tests-"+Guid.NewGuid().ToString("N"))).FullName;
            try{
                var app=new Application();app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
                string link="https://www.patreon.com/collection/123?view=expanded";
                Check(Catalog.CollectionId(link)=="123"&&Catalog.CollectionId("123")=="123","collection URL");
                Check(Catalog.CollectionId("patreon.com/creator/posts/test-1?collection=123")=="123","post URL");
                Reject(()=>Catalog.CollectionId("https://patreon.com.other.example/collection/123"),"other origin");
                Reject(()=>Catalog.CollectionId("https://user@patreon.com/collection/123"),"userinfo");
                Reject(()=>Network.Media("https://localhost/a.jpg"),"local URL");
                Reject(()=>Network.Media("https://other.example/x"),"outside hosts");
                Reject(()=>Catalog.Session("abc\r\nCookie: xyz"),"header");
                Check(Catalog.CampaignFromHtml("\\\"self\\\":\\\"https://www.patreon.com/api/campaigns/987\\\"")=="987","streaming bootstrap");
                Check(Names.Safe("CON",30)=="_CON" && !Names.Safe("../a\\b",30).Contains("\\"),"filename");
                Check(Names.Extension(new Asset{Kind="Attachment",Name="run.exe"})==".exe.download","file type");
                var f=new Fixture{More=true,UseMeta=true};var cat=new Catalog(f);
                var ct=CancellationToken.None;
                Shelf shelf=cat.Scan("123","",ct,n=>{}).GetAwaiter().GetResult();
                Check(shelf.Posts.Count==7&&shelf.Title=="Field Notes"&&shelf.Creator=="North Studio","pages");
                f.Loop=true;
                Reject(()=>cat.Scan("123","",ct,n=>{}).GetAwaiter().GetResult(),"pagination loop");
                f.Loop=false;
                var post=shelf.Posts.First();
                var files=cat.Files(shelf,post,"",ct).GetAwaiter().GetResult();
                Check(files.Count==2&&files[0].Kind=="Image"&&files[1].Text=="Notes & details","preview filtering");
                var extras=Json.Parse(@"{""data"":{""id"":""40"",""attributes"":{""current_user_can_view"":true},
                  ""relationships"":{""audio"":{""data"":{""id"":""20""}},""attachments_media"":{""data"":[{""id"":""21""}]}}},
                  ""included"":[{""id"":""20"",""type"":""media"",""attributes"":{""file_name"":""interview.mp3"",""image_urls"":{""original"":""https://c10.patreonusercontent.com/audio.mp3""}}},
                  {""id"":""21"",""type"":""media"",""attributes"":{""file_name"":""file.pdf"",""download_url"":""https://c10.patreonusercontent.com/file.pdf""}}]}");
                Check(Catalog.Assets(extras).Select(x=>x.Kind).SequenceEqual(new[]{"Attachment","Audio"}),"mixed attachments and audio");
                Check(!Catalog.Member(extras.At("data"),"123","42",true),"reject unconfirmed membership");
                Reject(()=>cat.Files(shelf,shelf.Posts[1],"",ct).GetAwaiter().GetResult(),"locked");
                string master="#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=9000,RESOLUTION=3840x2160\n4k.m3u8\n#EXT-X-STREAM-INF:BANDWIDTH=2000,RESOLUTION=1920x1080\nHD.m3u8\n";
                var url=new Uri("https://stream.mux.com/abc/master.m3u8");
                Check(Video.Choose(url,master,1080).Height==1080&&Video.Choose(url,master,0).Height==2160,"quality");
                Reject(()=>Video.Choose(url,master,720),"above limit");
                Reject(()=>Video.Segments(url,"#EXTM3U\n#EXT-X-KEY:METHOD=AES-128\n#EXT-X-ENDLIST"),"protected stream");
                Reject(()=>Video.Segments(url,"#EXTM3U\nfile:///bad.ts\n#EXT-X-ENDLIST"),"bad segment");
                Check(Video.Segments(url,"#EXTM3U\n#EXTINF:2,\n1.ts\n#EXT-X-ENDLIST")[0].AbsolutePath=="/abc/1.ts","relative segment");
                var c=new Choice{Folder=root,Filter="Video",Plex=true,Show="Field Notes",Season=2};
                var h=new History();
                int n1=h.Number(post,c);
                Check(h.Number(shelf.Posts[2],c)==2&&h.Number(post,c)==n1,"number stability");
                var dest=Names.PathFor(shelf,post,new Asset{Kind="Video",Id="1",Name="Test.mp4"},c,n1,1);
                Check(dest.Contains("Season 02")&&dest.Contains("S02E01"),"Plex naming");
                var ex=new Export(f);
                string copy=Path.Combine(root,"test.png");
                ex.Save(files[0],copy,0,x=>{},ct).GetAwaiter().GetResult();
                Reject(()=>ex.Save(files[0],copy,0,x=>{},ct).GetAwaiter().GetResult(),"overwrite");
                var token=new CancellationToken(true);
                try{ex.Save(files[0],copy+"2",0,x=>{},token).GetAwaiter().GetResult();throw new Exception("cancel");}
                catch(OperationCanceledException){Check(!File.Exists(copy+"2"),"cancel");}
                var clip=Environment.GetEnvironmentVariable("SHELF_TEST_CLIP");
                if(!String.IsNullOrEmpty(clip)){
                    f.Clip=File.ReadAllBytes(clip);
                    var video=new Asset{Kind="Video",Name="Test.mp4",Id="5",Duration=2,Url=url.AbsoluteUri};
                    ex.Save(video,dest,1080,x=>{},ct).GetAwaiter().GetResult();
                    Check(new FileInfo(dest).Length>0,"media integration");
                    f.Clip=null;
                    Console.WriteLine("FFmpeg media integration passed.");
                }
                f.More=false;f.UseMeta=false;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
                var d=new Desktop(f,root);
                d.View.Opacity=0;d.View.ShowInTaskbar=false;d.View.Show();
                var field=typeof(Desktop).GetField("folder",BindingFlags.Instance|BindingFlags.NonPublic);
                field.SetValue(d,root);
                Snap(d,"empty.png");
                d.Ui<TextBox>("Link").Text=link;
                Pump(d.Scan());
                var grid=d.Ui<DataGrid>("Posts");
                grid.UpdateLayout();
                d.View.Dispatcher.Invoke(new Action(()=>{}),DispatcherPriority.ApplicationIdle);
                Check(grid.Columns[1].ActualWidth>=240,"visible post title");
                Check(grid.Items.Count==6&&d.Ui<Button>("Download").IsEnabled,"window scan");
                d.Ui<TextBlock>("Folder").Text=@"C:\Media\Collections";
                Snap(d,"preview.png");
                d.Ui<CheckBox>("Remember").IsChecked=true;
                var password=Guid.NewGuid().ToString("N");
                d.Ui<PasswordBox>("Secret").Password=password;
                f.Extra=true;Pump(d.Scan());
                Check(d.Ui<TextBlock>("Message").Text.StartsWith("1 new"),"new post notice");
                Check(f.Members>0,"member scan");
                int members=f.Members;
                Pump(d.Scan(true));Check(f.Members==members,"anonymous startup");
                foreach(Post p in grid.Items)p.Selected=p.Id=="113";
                f.FailImage=true;
                Pump(d.Download());
                var selected=grid.Items.Cast<Post>().Single(p=>p.Id=="113");
                Check(selected.Status.StartsWith("Partial")&&selected.Selected,"partial save remains selected");
                Check(Directory.GetFiles(root,"*.txt",SearchOption.AllDirectories).Length==1&&
                    Directory.GetFiles(root,"*.part",SearchOption.AllDirectories).Length==0,"next asset saved and partial file removed");
                f.FailImage=false;
                Pump(d.Scan());
                foreach(Post p in grid.Items)p.Selected=p.Id=="113";
                Pump(d.Download());
                Check(grid.Items.Cast<Post>().Single(p=>p.Id=="113").Status=="Saved","window download");
                Check(d.Ui<TextBlock>("Message").Text=="1 file saved","retry only missing file");
                int requests=f.Media.Count;
                d.Ui<ComboBox>("Filter").SelectedIndex=3;
                foreach(Post p in grid.Items)p.Selected=p.Id=="113";
                Pump(d.Download());
                Check(grid.Items.Cast<Post>().Single(p=>p.Id=="113").Status=="Saved"&&f.Media.Count==requests,"reuse saved image with different filter");
                d.Ui<ComboBox>("Filter").SelectedIndex=0;
                Pump(d.Scan());Check(!grid.Items.Cast<Post>().Single(p=>p.Id=="113").Selected,"saved detection");
                Check(f.Media.Count==requests,"no automatic media transfers");
                var startWindow=new Desktop(f,root);
                int before=f.Calls;
                members=f.Members;
                startWindow.View.Opacity=0;startWindow.View.ShowInTaskbar=false;startWindow.View.Show();
                startWindow.View.Dispatcher.Invoke(new Action(()=>{}),DispatcherPriority.ApplicationIdle);
                Check(f.Calls>before&&f.Members==members&&f.Media.Count==requests&&startWindow.Ui<DataGrid>("Posts").Items.Count==7,"relaunch check without session or transfer");
                startWindow.View.Close();
                foreach(string path in Directory.GetFiles(root,"*.json",SearchOption.AllDirectories))Check(!File.ReadAllText(path).Contains(password),"secret written");
                f.Offline=true;
                Pump(d.Scan());Check(d.Ui<TextBlock>("Message").Text=="Could not check Patreon"&&grid.Items.Count==7,"offline message");
                d.View.Close();app.Shutdown();
                Console.WriteLine("Passed "+count+" checks.");return 0;
            }catch(Exception e){Console.Error.WriteLine(e);return 1;}
            finally{
                if(Path.GetDirectoryName(root)==Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\')&&Path.GetFileName(root).StartsWith("CollectionShelf-tests-"))
                    Directory.Delete(root,true);
            }
        }
    }
}
