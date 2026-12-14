using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Linq;
using System.Globalization;
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.ComponentModel;
using Dict = System.Collections.Generic.Dictionary<string,object>;

namespace CollectionShelf {
    public class Notice : Exception { public Notice(string message):base(message){} }
    static class Json {
        public static object Parse(string text) {
            return new JavaScriptSerializer {MaxJsonLength=33554432,RecursionLimit=120}.DeserializeObject(text);
        }
        public static object At(this object root, string keys) {
            foreach(var k in keys.Split('.')) {
                var d=root as Dict;
                if(d==null || !d.TryGetValue(k,out root))return null;
            }
            return root;
        }
        public static string Str(this object item,string key) {
            return Convert.ToString(item.At(key),CultureInfo.InvariantCulture)??"";
        }
        public static IEnumerable<object> Items(this object item,string key) {
            var x=item.At(key);
            if(x is Dict)return new[]{x};
            return x as object[] ?? new object[0];
        }
        public static bool Yes(this object item,string key) {return true.Equals(item.At(key));}
        public static string First(params string[] values) {
            return values.FirstOrDefault(x=>!String.IsNullOrWhiteSpace(x))??"";
        }
        public static string Plain(string html) {
            string s=Regex.Replace(html??"",@"(?i)<(?:br\s*/?|/p|/li|/div|/h[1-6])\s*>","\n");
            s=WebUtility.HtmlDecode(Regex.Replace(s,@"<[^>]*>",""));
            return Regex.Replace(s,@"[\r\n]{3,}","\n\n").Trim();
        }
    }
    public sealed class Post : INotifyPropertyChanged {
        public string Id, Campaign, Type;
        public bool Viewable {get;set;}
        public string Title {get;set;}
        public string Kind {get;set;}
        public DateTime Published {get;set;}
        public string Date {get{return Published==DateTime.MinValue?"":Published.ToString("MMM d, yyyy");}}
        bool chosen;
        string state;
        public bool Selected {get{return chosen;} set{if(chosen!=value){chosen=value;Changed("Selected");}}}
        public string Status {get{return state;}set{state=value;Changed("Status");}}
        public event PropertyChangedEventHandler PropertyChanged;
        void Changed(string key){var h=PropertyChanged;if(h!=null)h(this,new PropertyChangedEventArgs(key));}
    }
    public sealed class Shelf {
        public string Id,Campaign,Title,Creator;
        public readonly List<Post> Posts=new List<Post>();
    }
    public sealed class Asset {
        public string Id,Name,Kind,Url,Text;
        public double Duration;
    }
    public interface ITransport {
        Task<string> Page(string path,string session,CancellationToken cancel);
        Task<string> Manifest(Uri url,CancellationToken cancel);
        Task<long> Copy(Uri url,Stream writer,CancellationToken cancel);
    }
    public sealed class Network : ITransport, IDisposable {
        const string Site="https://www.patreon.com";
        readonly HttpClient client;
        public Network() {
            var handler=new HttpClientHandler{UseCookies=false,AllowAutoRedirect=false,
                AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate};
            client=new HttpClient(handler){Timeout=TimeSpan.FromSeconds(45)};
        }
        public void Dispose(){client.Dispose();}
        public static bool Allowed(Uri url) {
            if(url==null || !url.IsAbsoluteUri || url.Scheme!="https" || !url.IsDefaultPort ||
               url.UserInfo.Length!=0 || url.HostNameType!=UriHostNameType.Dns) return false;
            string host=url.IdnHost.ToLowerInvariant();
            return new[]{"patreon.com","patreonusercontent.com","mux.com","muxed.dev","muxed.com","muxcdn.com","muxvideo.com","mux-data.com",
                "patreon-media.s3.amazonaws.com","patreon-media.s3.us-west-1.amazonaws.com","patreon-attachments.s3.amazonaws.com"}
                .Any(d=>host==d || host.EndsWith("."+d,StringComparison.Ordinal));
        }
        public static Uri Media(string raw) {
            Uri u;
            if(!Uri.TryCreate(raw,UriKind.Absolute,out u) || !Allowed(u))
                throw new Notice("Unsupported media host");
            return u;
        }
        async Task<HttpResponseMessage> Get(Uri url,string session,bool page,CancellationToken ct) {
            for(int hop=0;hop<=4;hop++) {
                if(!Allowed(url) || (page && url.Host!="www.patreon.com"))throw new Notice("Unexpected redirect");
                using(var req=new HttpRequestMessage(HttpMethod.Get,url)) {
                    req.Headers.UserAgent.ParseAdd("CollectionShelf/1.0 (Windows)");
                    req.Headers.Accept.ParseAdd(page && url.AbsolutePath.StartsWith("/api/")?"application/vnd.api+json":"*/*");
                    if(page && !String.IsNullOrEmpty(session))
                        req.Headers.TryAddWithoutValidation("Cookie","session_id="+session);
                    if(!page)req.Headers.Referrer=new Uri(Site+"/");
                    var res=await client.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false);
                    int code=(int)res.StatusCode;
                    if(code>=300 && code<400 && res.Headers.Location!=null) {
                        using(res)url=new Uri(url,res.Headers.Location);
                        continue;
                    }
                    if(res.IsSuccessStatusCode)return res;
                    res.Dispose();
                    if(code==429)throw new Notice("Patreon rate limit reached. Please try later.");
                    if(code==401 || code==403)throw new Notice("Access denied. Check Patreon access or session.");
                    if(code==404)throw new Notice("Collection, post or file unavailable.");
                    throw new Notice("Request failed (HTTP "+code+").");
                }
            }
            throw new Notice("Too many redirects");
        }
        async Task<string> Read(Uri url,string session,bool page,CancellationToken ct) {
            using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct)) {
                deadline.CancelAfter(TimeSpan.FromSeconds(40));
                using(var res=await Get(url,session,page,deadline.Token).ConfigureAwait(false))
                using(var input=await res.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using(var reg=deadline.Token.Register(input.Dispose))
                using(var buffer=new MemoryStream()) {
                    int n;byte[] chunk=new byte[65536];
                    while((n=await input.ReadAsync(chunk,0,chunk.Length,deadline.Token).ConfigureAwait(false))>0) {
                        if(buffer.Length+n>(page?33554432:4194304))throw new Notice("Response too large");
                        buffer.Write(chunk,0,n);
                    }
                    return System.Text.Encoding.UTF8.GetString(buffer.ToArray()).TrimStart('\uFEFF');
                }
            }
        }
        public Task<string> Page(string path,string session,CancellationToken ct) {
            if(!Regex.IsMatch(path,@"^/(collection/\d+|api/(posts(/\d+)?|collections/\d+))(\?|$)"))
                throw new Notice("Invalid request");
            return Read(new Uri(Site+path),session,true,ct);
        }
        public Task<string> Manifest(Uri url,CancellationToken ct){return Read(url,null,false,ct);}
        public async Task<long> Copy(Uri url,Stream output,CancellationToken ct) {
            using(var limit=CancellationTokenSource.CreateLinkedTokenSource(ct))
            using(var res=await Get(url,null,false,limit.Token).ConfigureAwait(false)) {
                string mime=res.Content.Headers.ContentType==null?"":res.Content.Headers.ContentType.MediaType;
                if(mime=="text/html" || mime.Contains("mpegurl") || mime=="application/json")
                    throw new Notice("Unexpected file response");
                using(var input=await res.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using(var reg=limit.Token.Register(input.Dispose)) {
                    long size=0;var bytes=new byte[81920];int n;
                    for(;;) {
                        limit.CancelAfter(TimeSpan.FromSeconds(60));
                        n=await input.ReadAsync(bytes,0,bytes.Length,limit.Token).ConfigureAwait(false);
                        if(n==0)break;
                        await output.WriteAsync(bytes,0,n,ct).ConfigureAwait(false);size+=n;
                    }
                    long? expected=res.Content.Headers.ContentLength;
                    if(size==0 || (expected.HasValue&&expected!=size))throw new Notice("Incomplete transfer");
                    return size;
                }
            }
        }
    }
    public sealed class Catalog {
        readonly ITransport net;
        public Catalog(ITransport transport){net=transport;}
        public static bool Numeric(string s){return s!=null && Regex.IsMatch(s,@"^[1-9][0-9]{0,17}$");}
        public static string CollectionId(string raw) {
            string input=(raw??"").Trim();
            if(Numeric(input))return input;
            if(!input.Contains("://"))input="https://"+input;
            Uri uri;
            if(Uri.TryCreate(input,UriKind.Absolute,out uri)&&uri.IsDefaultPort&&uri.Scheme=="https"&&
                uri.UserInfo==""&&(uri.IdnHost=="www.patreon.com"||uri.IdnHost=="patreon.com")) {
                var m=Regex.Match(uri.AbsolutePath,@"^/(?:[a-z0-9_.-]+/){0,2}collections?/([0-9]+)/?$",RegexOptions.IgnoreCase);
                if(m.Success && Numeric(m.Groups[1].Value))return m.Groups[1].Value;
                m=Regex.Match(uri.Query,@"[?&]collection=(\d+)(?:&|$)");
                if(uri.AbsolutePath.Contains("/posts/")&&m.Success&&Numeric(m.Groups[1].Value))return m.Groups[1].Value;
            }
            throw new Notice("Paste a Patreon collection link or its numeric ID.");
        }
        public static string Session(string raw) {
            string s=(raw??"").Trim();
            if(s.StartsWith("session_id=",StringComparison.OrdinalIgnoreCase))s=s.Substring(11);
            if(s!=""&&!Regex.IsMatch(s,@"\A[A-Za-z0-9._%+/=~-]{12,512}\z"))
                throw new Notice("Use only your session_id value. Do not enter your password.");
            return s;
        }
        public static string CampaignFromHtml(string html) {
            string s=html.Replace("\\\"","\"").Replace("\\/","/");
            foreach(string pattern in new[]{@"(?i)""campaign""\s*:\s*\{\s*""data""\s*:\s*\{[^{}]{0,180}?""id""\s*:\s*""?(\d+)",
                @"/api/campaigns/(\d+)",@"""campaign_id""\s*:\s*""?(\d+)"}) {
                var m=Regex.Match(s,pattern);
                if(m.Success && Numeric(m.Groups[1].Value))return m.Groups[1].Value;
            }
            return "";
        }
        static string Kind(string type) {
            switch(type) {
                case "video_external_file":case "video_file":return "Video";
                case "video_embed":return "Embed";
                case "podcast":return "Podcast";
                case "audio_file":return "Audio";
                case "image_file":return "Image";
                case "link":return "Link";
                case "text_only":return "Text";
                default:return "Post";
            }
        }
        static object Decode(string text) {
            if(!text.TrimStart().StartsWith("{"))throw new Notice("Patreon returned a webpage. Check the link and access.");
            var obj=Json.Parse(text);
            if(obj.At("data")==null)throw new Notice("Patreon did not return a collection or post.");
            return obj;
        }
        public static bool Member(object p,string id,string campaign,bool require) {
            string c=p.Str("relationships.campaign.data.id");
            if(c!="" && c!=campaign)return false;
            var groups=p.Items("relationships.collections.data").ToList();
            return groups.Count==0 ? !require : groups.Any(x=>x.Str("id")==id);
        }
        public async Task<Shelf> Scan(string input,string session,CancellationToken ct,Action<int> progress) {
            string id=CollectionId(input);
            session=Session(session);
            string html="";
            try{html=await net.Page("/collection/"+id+"?view=expanded",session,ct);}
            catch(Notice ex){if(ex.Message.Contains("rate limit"))throw;}
            string campaign=CampaignFromHtml(html);
            var title=Regex.Match(html,@"(?is)<title[^>]*>([^<|]+)");
            string name=title.Success?WebUtility.HtmlDecode(title.Groups[1].Value).Trim():"";
            if(!Numeric(campaign)) {
                object meta=Decode(await net.Page("/api/collections/"+id+"?include=campaign",session,ct));
                if(meta.Str("data.id")!=id)throw new Notice("Collection ID mismatch");
                campaign=Json.First(meta.Str("data.relationships.campaign.data.id"),meta.Str("data.attributes.campaign_id"),
                    meta.Items("included").Where(i=>i.Str("type")=="campaign").Select(i=>i.Str("id")).FirstOrDefault());
                name=meta.Str("data.attributes.title");
            }
            if(!Numeric(campaign))throw new Notice("Could not identify this creator. Check the collection link.");
            var shelf=new Shelf{Id=id,Campaign=campaign,Title=Json.First(name,"Collection "+id),Creator=""};
            var visited=new HashSet<string>();
            var ids=new HashSet<string>();
            string cursor="";int total=0;
            do {
                ct.ThrowIfCancellationRequested();
                if(!visited.Add(cursor)||visited.Count>1000)throw new Notice("Pagination did not finish. Please retry.");
                string query="/api/posts?filter%5Bcampaign_id%5D="+campaign+"&filter%5Bcollection_id%5D="+id+
                    "&filter%5Bcontains_exclusive_posts%5D=true&filter%5Bis_draft%5D=false&sort=collection_order&include=collections,campaign&json-api-version=1.0";
                if(cursor!="")query+="&page%5Bcursor%5D="+Uri.EscapeDataString(cursor);
                var obj=Decode(await net.Page(query,session,ct));
                if(!(obj.At("data") is object[]))throw new Notice("Unexpected collection format");
                foreach(var x in obj.Items("included")) {
                    if(x.Str("type")=="collection"&&x.Str("id")==id)shelf.Title=Json.First(x.Str("attributes.title"),shelf.Title);
                    if(x.Str("type")=="campaign"&&x.Str("id")==campaign)shelf.Creator=x.Str("attributes.name");
                }
                foreach(var p in obj.Items("data")) {
                    string pid=p.Str("id");
                    object a=p.At("attributes");
                    if(!Numeric(pid)||p.Str("type")!="post"||a.Yes("is_draft")||!Member(p,id,campaign,false)||!ids.Add(pid))continue;
                    DateTime published;
                    DateTime.TryParse(a.Str("published_at"),CultureInfo.InvariantCulture,DateTimeStyles.AdjustToUniversal,out published);
                    bool access=a.Yes("current_user_can_view");
                    string type=a.Str("post_type");
                    shelf.Posts.Add(new Post{Id=pid,Campaign=campaign,Title=Json.First(a.Str("title"),"Post "+pid),
                        Viewable=access,Type=type,Kind=Kind(type),Published=published,Selected=access,Status=access?"Available":"Locked"});
                }
                progress(shelf.Posts.Count);
                int count;
                if(int.TryParse(obj.Str("meta.pagination.total"),out count))total=Math.Max(total,count);
                string next=Json.First(obj.Str("links.next.href"),obj.Str("links.next"));
                cursor=obj.Str("meta.pagination.cursors.next");
                if(next!=""&&cursor=="") {
                    var m=Regex.Match(Uri.UnescapeDataString(next),@"[?&]page\[cursor\]=([^&]+)");
                    if(!m.Success)throw new Notice("Patreon returned an incomplete page. Retry the scan.");
                    cursor=m.Groups[1].Value;
                }
                if(cursor.Length>4096)throw new Notice("Invalid collection cursor.");
                if(cursor!="")await Task.Delay(350,ct);
            } while(cursor!="");
            if(total>shelf.Posts.Count)throw new Notice("Only part of the collection was returned. Check access and retry.");
            return shelf;
        }
        public async Task<List<Asset>> Files(Shelf shelf,Post post,string session,CancellationToken ct) {
            if(!post.Viewable || !Numeric(post.Id)||!shelf.Posts.Contains(post))throw new Notice("Locked");
            var obj=Decode(await net.Page("/api/posts/"+post.Id+"?include=collections,campaign,attachments_media,audio,images,media&json-api-version=1.0",Session(session),ct));
            var p=obj.At("data");
            if(p.Str("id")!=post.Id||p.Str("type")!="post"||!Member(p,shelf.Id,shelf.Campaign,true))
                throw new Notice("Post moved or unavailable");
            if(!p.Yes("attributes.current_user_can_view"))throw new Notice("Locked");
            return Assets(obj);
        }
        public static List<Asset> Assets(object obj) {
            var list=new List<Asset>();
            var p=obj.At("data");var a=p.At("attributes");
            if(!a.Yes("current_user_can_view"))return list;
            var seen=new HashSet<string>();
            var file=a.At("post_file");
            string type=a.Str("post_type"),primary=file.Str("media_id");
            bool video=type=="video_external_file" || type=="video_file" || (type=="podcast" &&
                (file.At("width")!=null || file.At("viewer_playback_data")!=null));
            if(video && file!=null) {
                double duration;
                Double.TryParse(Json.First(file.Str("full_content_duration"),file.Str("duration")),NumberStyles.Float,CultureInfo.InvariantCulture,out duration);
                string url=Json.First(file.Str("url"),file.Str("viewer_playback_data.url"));
                if(url!="") {
                    list.Add(new Asset{Id=Numeric(primary)?primary:"main",Kind="Video",Url=url,Name="Video.mp4",Duration=duration});
                    if(primary!="")seen.Add(primary);
                }
            }
            var index=obj.Items("included").Where(m=>m.Str("type")=="media").GroupBy(m=>m.Str("id")).ToDictionary(g=>g.Key,g=>g.First());
            foreach(var rel in new[]{"attachments_media","images","audio","media"}) {
                foreach(var link in p.Items("relationships."+rel+".data")) {
                    object entry;string mid=link.Str("id");
                    if(!Numeric(mid)||!index.TryGetValue(mid,out entry)||!seen.Add(mid))continue;
                    var m=entry.At("attributes");
                    string role=m.Str("owner_relationship"), mime=Json.First(m.Str("mimetype"),m.Str("mime_type"),m.Str("media_type"));
                    if(Regex.IsMatch(role,"preview|cover|thumb|clip_start|teaser",RegexOptions.IgnoreCase))continue;
                    if(m.Str("owner_id")!=""&&m.Str("owner_id")!=p.Str("id"))continue;
                    string kind=rel=="attachments_media"||role=="attachment"?"Attachment":
                        rel=="images"||mime.StartsWith("image")?"Image":rel=="audio"||mime.StartsWith("audio")?"Audio":
                        mime.StartsWith("video")?"Video":"Attachment";
                    string url=kind=="Video"?m.Str("display.url"):Json.First(m.Str("image_urls.original"),m.Str("download_url"),
                        m.Str("image_urls.default"),m.Str("display.url"));
                    if(url==""||list.Any(f=>f.Url==url))continue;
                    list.Add(new Asset{Id=mid,Kind=kind,Name=Json.First(m.Str("file_name"),kind),Url=url});
                }
            }
            string text=Json.Plain(a.Str("content"));
            if(text!="")list.Add(new Asset{Id="body",Kind="Text",Name="Post.txt",Text=text});
            return list;
        }
    }
}
