using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Web.Script.Serialization;

[assembly: AssemblyTitle("CollectionShelf")]
[assembly: AssemblyProduct("CollectionShelf")]
[assembly: AssemblyDescription("Personal Patreon collection manager")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace CollectionShelf {
    public sealed class Preferences {
        public string Id="",Folder="",Show="";
        public int Season=1,Filter=0,Quality=0;
        public bool Plex;
    }
    sealed class Desktop {
        internal readonly Window View;
        readonly ITransport transport;
        readonly string settings;
        readonly string preferences;
        readonly Catalog catalog;
        readonly DataGrid posts;
        readonly TextBox link,show,season;
        readonly PasswordBox secret;
        readonly CheckBox remember,plex;
        readonly ComboBox filter,quality;
        readonly ProgressBar progress;
        CancellationTokenSource active;
        bool updating,closing;
        History history=new History();
        Shelf shelf;
        string folder;
        readonly HashSet<string> fresh=new HashSet<string>();
        internal T Ui<T>(string name) where T:FrameworkElement {return (T)View.FindName(name);}
        TextBlock Label(string name){return Ui<TextBlock>(name);}
        Button ButtonOf(string name){return Ui<Button>(name);}
        static BitmapSource Logo(int pixels){
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("CollectionShelf.ico")) {
                var image=new IconBitmapDecoder(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
                var frame=image.Frames.OrderBy(f=>Math.Abs(f.PixelWidth-pixels)).First();
                frame.Freeze();return frame;
            }
        }
        internal Desktop(ITransport api,string home) {
            transport=api;catalog=new Catalog(api);settings=home;
            preferences=Path.Combine(settings,"startup.json");
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Window.xaml"))View=(Window)XamlReader.Load(stream);
            View.Icon=Logo(32);Ui<Image>("Logo").Source=Ui<Image>("EmptyIcon").Source=Logo(128);
            posts=Ui<DataGrid>("Posts");link=Ui<TextBox>("Link");secret=Ui<PasswordBox>("Secret");
            remember=Ui<CheckBox>("Remember");plex=Ui<CheckBox>("Plex");show=Ui<TextBox>("Show");season=Ui<TextBox>("Season");
            filter=Ui<ComboBox>("Filter");quality=Ui<ComboBox>("Quality");progress=Ui<ProgressBar>("Progress");
            folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),"CollectionShelf");
            if(!Path.IsPathRooted(folder))folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"CollectionShelf");
            bool tools=Video.Tool("ffmpeg")!=null&&Video.Tool("ffprobe")!=null;
            Label("Tools").Text=tools?"Video tools ready":"Video tools missing";
            if(!tools)Ui<System.Windows.Shapes.Ellipse>("ToolDot").Fill=Brushes.Orange;
            ButtonOf("Help").Click+=delegate{Help();};
            ButtonOf("Clear").Click+=delegate{secret.Clear();};
            ButtonOf("Scan").Click+=async delegate{await Scan();};
            ButtonOf("Download").Click+=async delegate{await Download();};
            ButtonOf("Missing").Click+=delegate{ResetSelection();};
            ButtonOf("None").Click+=delegate{if(shelf!=null){updating=true;foreach(var p in shelf.Posts)p.Selected=false;updating=false;Refresh();}};
            ButtonOf("ViewPost").Click+=delegate{
                var item=posts.SelectedItem as Post;
                if(item==null&&shelf==null)return;
                Open("https://www.patreon.com/"+(item==null?"collection/"+shelf.Id:"posts/"+item.Id));
            };
            ButtonOf("Stop").Click+=delegate{if(active!=null){active.Cancel();Message("Canceling...","Completed files are kept.");}};
            ButtonOf("Browse").Click+=delegate{
                using(var dialog=new System.Windows.Forms.FolderBrowserDialog {Description="Select the destination folder",SelectedPath=folder}) {
                    if(dialog.ShowDialog()!=System.Windows.Forms.DialogResult.OK)return;
                    folder=dialog.SelectedPath;ResetSelection();
                }
            };
            ButtonOf("Open").Click+=delegate{try{Directory.CreateDirectory(folder);Open(folder);}catch{Message("Folder unavailable","Choose a writable destination.");}};
            secret.PasswordChanged+=delegate{Label("SecretHint").Visibility=secret.SecurePassword.Length==0?Visibility.Visible:Visibility.Collapsed;};
            link.TextChanged+=delegate{
                Label("Hint").Visibility=link.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
                if(shelf!=null){shelf=null;posts.ItemsSource=null;fresh.Clear();show.Clear();Refresh();Message("Ready to scan","Check the new collection before saving.");}
            };
            remember.Unchecked+=delegate{try{if(File.Exists(preferences))File.Delete(preferences);}catch{Message("Could not clear startup preference","Check your local settings folder.");}};
            remember.Checked+=delegate{if(shelf!=null)SavePreferences();};
            plex.Checked+=delegate{Layout();};plex.Unchecked+=delegate{Layout();};
            filter.SelectionChanged+=delegate{if(!updating)ResetSelection();};
            quality.SelectionChanged+=delegate{if(!updating)ResetSelection();};
            show.TextChanged+=delegate{if(!updating)ResetSelection();};
            season.TextChanged+=delegate{if(!updating)ResetSelection();};
            View.Closing+=delegate(object s,System.ComponentModel.CancelEventArgs e){
                if(active!=null){closing=true;e.Cancel=true;active.Cancel();} else secret.Clear();
            };
            View.Loaded+=async delegate{await Restore();};
            Refresh();
        }
        void Help(){
            MessageBox.Show(View,"Paste a Patreon collection URL or number and select Scan collection. Click a row and Open on Patreon to see the original post.\n\n"+
                "For member posts, enter only your own session_id in the masked field before scanning. Treat it like a password. It stays in this window until cleared or closed.\n\n"+
                "Choose a content type, then select posts to save. Select unsaved skips saved posts for the current options. Existing files are never replaced.\n\n"+
                "Video requires ffprobe and streamed video also needs FFmpeg. Add both programs to PATH or place them in a tools folder beside this app. Quality limits apply to streams only.\n\n"+
                "Plex mode saves videos in season folders. New numbers are assigned oldest first to selected video posts. Protected content, previews and third-party players are skipped.",
                "Using CollectionShelf",MessageBoxButton.OK,MessageBoxImage.Information);
        }
        void Open(string target){try{Process.Start(new ProcessStartInfo(target){UseShellExecute=true});}catch{Message("Could not open this location","Check the default browser or folder.");}}
        void Message(string title,string detail) {
            Label("Message").Text=title;Label("Message").ToolTip=title;
            Label("Detail").Text=detail;Label("Detail").ToolTip=detail;
        }
        void Layout(){
            bool enabled=plex.IsChecked==true;
            Ui<DockPanel>("PlexOptions").Visibility=enabled?Visibility.Visible:Visibility.Collapsed;
            Label("LayoutHint").Visibility=enabled?Visibility.Collapsed:Visibility.Visible;
            if(enabled)filter.SelectedIndex=1;
            ResetSelection();
        }
        Choice Options() {
            int n;int.TryParse(season.Text,out n);
            return new Choice{Folder=folder,Show=Names.Safe(show.Text,48),Season=n,Plex=plex.IsChecked==true,
                Filter=new[]{"All","Video","Audio","Image","Attachment","Text"}[Math.Max(filter.SelectedIndex,0)],
                Ceiling=new[]{1080,0,720}[Math.Max(quality.SelectedIndex,0)]};
        }
        string HistoryPath(string id){return Path.Combine(settings,"history",id+".json");}
        void SavePreferences(){
            if(remember.IsChecked!=true||shelf==null)return;
            try{
                var c=Options();
                History.Write(preferences,new Preferences{Id=shelf.Id,Folder=folder,Plex=c.Plex,Show=show.Text,Season=c.Season,
                    Filter=filter.SelectedIndex,Quality=quality.SelectedIndex});
            }catch{Message("Startup settings unavailable","Check write access to the local settings folder.");}
        }
        async Task Restore(){
            if(!File.Exists(preferences)){link.Focus();return;}
            try {
                var p=new JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(preferences));
                if(!Catalog.Numeric(p.Id))throw new Notice("Invalid saved ID");
                if(!String.IsNullOrEmpty(p.Folder)&&Path.IsPathRooted(p.Folder))folder=p.Folder;
                remember.IsChecked=true;
                link.Text="https://www.patreon.com/collection/"+p.Id;
                show.Text=p.Show??"";season.Text=Math.Max(1,Math.Min(99,p.Season)).ToString();
                filter.SelectedIndex=Math.Max(0,Math.Min(5,p.Filter));quality.SelectedIndex=Math.Max(0,Math.Min(2,p.Quality));
                plex.IsChecked=p.Plex;
            }catch{Message("Startup check unavailable","Paste a collection URL to begin.");return;}
            // A startup scan never supplies a session or starts a download.
            await Scan(true);
        }
        void Refresh() {
            bool idle=active==null,loaded=shelf!=null;
            int n=loaded?shelf.Posts.Count:0;
            int selected=loaded?shelf.Posts.Count(x=>x.Selected&&x.Viewable):0;
            int locked=loaded?shelf.Posts.Count(x=>!x.Viewable):0;
            Label("Folder").Text=folder;Label("Folder").ToolTip=folder;
            Label("Title").Text=loaded?shelf.Title:"Collection preview";
            Label("Title").ToolTip=Label("Title").Text;
            Label("Counts").Text=loaded?(String.IsNullOrWhiteSpace(shelf.Creator)?"":shelf.Creator+"   /   ")+n+" posts   ·   "+selected+" selected   ·   "+locked+" locked":"Review posts before saving";
            Ui<StackPanel>("Empty").Visibility=n>0?Visibility.Collapsed:Visibility.Visible;
            Label("EmptyHead").Text=loaded?"No posts found":idle?"Choose a collection":"Reading collection";
            Label("EmptyText").Text=loaded?"This collection has no visible posts.":idle?"Paste a collection link above to review the available posts.":"Checking Patreon for posts and access.";
            ButtonOf("Download").IsEnabled=idle && selected>0;
            ButtonOf("Download").Content=selected>0?"Download selected ("+selected+")":"Download selected";
            ButtonOf("Stop").Visibility=idle?Visibility.Collapsed:Visibility.Visible;
            ButtonOf("Missing").IsEnabled=ButtonOf("None").IsEnabled=idle&&n>0;
            ButtonOf("ViewPost").IsEnabled=loaded;
            Ui<Grid>("Source").IsEnabled=Ui<StackPanel>("Destination").IsEnabled=posts.IsEnabled=idle;
            filter.IsEnabled=idle&&plex.IsChecked!=true;
            quality.IsEnabled=idle&&(filter.SelectedIndex==0||filter.SelectedIndex==1);
        }
        void ResetSelection(){
            if(shelf!=null) {
                var c=Options();updating=true;
                foreach(var p in shelf.Posts){
                    bool saved=history.Done(p,c);
                    p.Selected=p.Viewable&&!saved;
                    p.Status=saved?"Saved":!p.Viewable?"Locked":fresh.Contains(p.Id)?"New":"Available";
                }
                updating=false;
            }
            Refresh();
            SavePreferences();
        }
        CancellationToken Start(bool scan) {
            active=new CancellationTokenSource();
            progress.IsIndeterminate=scan;progress.Value=0;progress.Visibility=Visibility.Visible;Refresh();
            return active.Token;
        }
        void Finish(){
            active.Dispose();active=null;
            progress.Visibility=Visibility.Collapsed;Refresh();
            if(closing)View.Close();
        }
        static string Error(Exception e) {
            if(e is Notice)return e.Message;
            if(e is OperationCanceledException || e is TimeoutException)return "Request timed out";
            if(e is HttpRequestException || e is WebException)return "Connection failed";
            if(e is UnauthorizedAccessException)return "Folder access denied";
            if(e is IOException)return "File or transfer error";
            return "Unexpected response";
        }
        internal async Task Scan(bool startup=false) {
            if(active!=null)return;
            string input,session;
            try{input=Catalog.CollectionId(link.Text);session=startup?"":Catalog.Session(secret.Password);}
            catch(Notice e){Message("Check the input",e.Message);return;}
            var ct=Start(true);
            Message("Reading collection...","Checking post titles and access. No files will be downloaded.");
            try{
                var result=await catalog.Scan(input,session,ct,count=>Message("Reading collection...",count+" posts found"));
                ct.ThrowIfCancellationRequested();
                shelf=result;fresh.Clear();
                string file=HistoryPath(input);
                history=History.Read(file);
                if(history.Seen==null||history.Numbers==null||history.Saved==null||history.Completed==null)history=new History();
                var known=new HashSet<string>(history.Seen);
                foreach(var p in shelf.Posts) {
                    if(known.Count>0&&!known.Contains(p.Id))fresh.Add(p.Id);
                    p.PropertyChanged+=delegate(object sender,System.ComponentModel.PropertyChangedEventArgs e){
                        if(e.PropertyName=="Selected"&&!updating)Refresh();
                    };
                }
                history.Seen=known.Union(shelf.Posts.Select(p=>p.Id)).ToList();
                updating=true;
                if(String.IsNullOrWhiteSpace(show.Text))show.Text=Names.Safe(shelf.Title,48);
                posts.ItemsSource=shelf.Posts;
                updating=false;
                ResetSelection();
                if(fresh.Count>0)posts.ScrollIntoView(shelf.Posts.First(p=>fresh.Contains(p.Id)));
                string message=fresh.Count>0?fresh.Count+" new "+(fresh.Count==1?"post":"posts")+" found":known.Count>0?"No new posts":"Collection loaded";
                Message(message,shelf.Posts.Any(p=>!p.Viewable)?"For member posts, enter your session and scan again.":"Select the posts and content type to save.");
                try{History.Write(file,history);}catch{Message("Collection loaded","Could not save the post index. Check local app data access.");}
            }catch(Exception e){
                Message(ct.IsCancellationRequested?"Scan canceled":"Could not check Patreon",
                    ct.IsCancellationRequested?"No download was started.":Error(e)+(shelf==null?"":" · Showing the previous list."));
            }finally{session=null;Finish();}
        }
        internal async Task Download(){
            if(active!=null||shelf==null)return;
            string session;
            try{session=Catalog.Session(secret.Password);}
            catch(Notice e){Message("Check the input",e.Message);return;}
            var c=Options();
            if(c.Plex&&(String.IsNullOrWhiteSpace(show.Text)||c.Season<1||c.Season>99)){
                Message("Check Plex settings","Enter a show title and season from 1 to 99.");return;
            }
            var queue=shelf.Posts.Where(p=>p.Selected&&p.Viewable).OrderBy(p=>p.Published).ThenBy(p=>p.Id).ToList();
            if(queue.Count==0)return;
            SavePreferences();
            var ct=Start(false);progress.Maximum=queue.Count;
            var exporter=new Export(transport);
            int done=0,failed=0,skipped=0;
            Post current=null;
            try {
                foreach(var p in queue){
                    current=null;
                    if(progress.Value>0)await Task.Delay(500,ct);
                    ct.ThrowIfCancellationRequested();
                    current=p;
                    posts.ScrollIntoView(p);
                    Message("Saving "+(progress.Value+1)+" of "+queue.Count,p.Title);
                    p.Status="Checking access";
                    try {
                        if(history.Done(p,c)){p.Status="Saved";p.Selected=false;skipped++;continue;}
                        var assets=(await catalog.Files(shelf,p,session,ct)).Where(c.Matches).ToList();
                        if(assets.Count==0){p.Status=p.Type=="video_embed"?"External player":"No matching files";skipped++;continue;}
                        string index=HistoryPath(shelf.Id);
                        int number=c.Plex?history.Number(p,c):0;
                        if(c.Plex)History.Write(index,history);
                        var records=new Dictionary<string,long>();
                        int part=0;bool existing=false;string issue=null;
                        foreach(var asset in assets) {
                            ct.ThrowIfCancellationRequested();
                            try {
                                string path=Names.PathFor(shelf,p,asset,c,number,++part);
                                string key=History.FileKey(path,asset,c);
                                if(File.Exists(path)){
                                    long length;
                                    if(history.Completed.TryGetValue(key,out length)&&length>0&&new FileInfo(path).Length==length)
                                        records[path]=length;
                                    else existing=true;
                                    continue;
                                }
                                p.Status="Saving "+part+" / "+assets.Count;
                                Action<string> report=s=>View.Dispatcher.Invoke(new Action(()=>p.Status=s));
                                await Task.Run(()=>exporter.Save(asset,path,c.Ceiling,report,ct),ct);
                                records[path]=history.Completed[key]=new FileInfo(path).Length;
                                done++;
                                History.Write(index,history);
                            }catch(Exception e){
                                if(ct.IsCancellationRequested||Error(e).Contains("rate limit"))throw;
                                if(issue==null)issue=Error(e);
                            }
                        }
                        if(issue!=null){p.Status=(records.Count>0?"Partial - ":"")+issue;failed++;continue;}
                        if(existing){p.Status="Existing files kept";skipped++;}
                        else{history.Saved[History.Key(p,c)]=records;p.Status="Saved";}
                        p.Selected=false;
                        History.Write(index,history);
                    } catch(Exception e) {
                        if(ct.IsCancellationRequested)throw new OperationCanceledException();
                        p.Status=Error(e);failed++;
                        if(p.Status.Contains("rate limit"))break;
                    } finally {progress.Value+=1;}
                }
                Message(done+" file"+(done==1?"":"s")+" saved",skipped+" posts skipped   ·   "+failed+" with errors. See each row for details.");
            }catch(OperationCanceledException){
                if(current!=null&&current.Selected)current.Status="Canceled";
                Message("Download canceled",done+" completed files kept.");
            }finally{session=null;Finish();}
        }
    }
    static class Program {
        [STAThread] public static int Main() {
            ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
            try {
                var app=new Application();
                using(var network=new Network()){
                    var window=new Desktop(network,History.Settings);
                    return app.Run(window.View);
                }
            }catch(Exception){
                MessageBox.Show("CollectionShelf could not start. Check .NET Framework 4.8 and folder access.","CollectionShelf");
                return 1;
            }
        }
    }
}
