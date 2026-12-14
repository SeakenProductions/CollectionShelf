using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Net.Http;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Globalization;
using System.Web.Script.Serialization;
using System.Security.Cryptography;

namespace CollectionShelf {
    public sealed class Choice {
        public string Folder,Filter,Show;
        public int Ceiling,Season;
        public bool Plex;
        public bool Matches(Asset a) {return Plex?a.Kind=="Video":Filter=="All" || Filter==a.Kind;}
        public string Key {get{return (Plex?"Plex|"+Show+"|"+Season:Filter)+"|"+(Plex||Filter=="Video"||Filter=="All"?Ceiling:0);}}
    }
    public static class Names {
        public static string Safe(string text,int max) {
            string clean=Regex.Replace(text??"", @"[<>:""/\\|?*\x00-\x1f\u202a-\u202e\u2066-\u2069]"," ");
            clean=Regex.Replace(clean,@"\s+"," ").Trim().TrimEnd('.',' ');
            if(clean.Length>max)clean=clean.Substring(0,max).TrimEnd(' ','.');
            if(clean.Length>0&&Char.IsHighSurrogate(clean.Last()))clean=clean.Substring(0,clean.Length-1);
            if(clean==""||clean=="..")return "Untitled";
            if(Regex.IsMatch(clean,@"^(?:con|prn|aux|nul|com\d|lpt\d)(?:\.|$)",RegexOptions.IgnoreCase))clean="_"+clean;
            return clean;
        }
        public static string Extension(Asset item) {
            if(item.Kind=="Text")return ".txt";
            Uri stream;
            if(item.Kind=="Video"&&Uri.TryCreate(item.Url,UriKind.Absolute,out stream)
                &&stream.AbsolutePath.EndsWith(".m3u8",StringComparison.OrdinalIgnoreCase))return ".mp4";
            var ext=Path.GetExtension(Safe(item.Name,160)).ToLowerInvariant();
            if(ext=="") {
                Uri u;
                if(Uri.TryCreate(item.Url,UriKind.Absolute,out u))ext=Path.GetExtension(u.AbsolutePath).ToLowerInvariant();
            }
            if(item.Kind=="Video" && !Regex.IsMatch(ext,@"^\.(mp4|mkv|mov|webm|m4v)$"))return ".mp4";
            if(!Regex.IsMatch(ext,@"^\.[a-z0-9]{1,10}$"))return ".bin";
            // Never create an executable, shortcut or script from a creator-supplied extension.
            if(!Regex.IsMatch(ext,@"^\.(jpg|jpeg|png|gif|webp|avif|bmp|heic|tiff?|psd|kra|clip|flac|ogg|opus|wav|aiff|aac|m4a|mp3|mp4|mkv|mov|webm|m4v|srt|vtt|zip|7z|rar|gz|tar|pdf|epub|txt|docx|xlsx|pptx|blend|stl|obj|fbx|glb)$"))
                return ext+".download";
            return ext;
        }
        public static string PathFor(Shelf shelf,Post post,Asset item,Choice options,int episode,int part) {
            string top=Path.GetFullPath(options.Folder);
            string ext=Extension(item);
            string dest;
            if(options.Plex) {
                string show=Safe(options.Show,48);
                string code="S"+options.Season.ToString("00")+"E"+episode.ToString("00");
                string name=show+" - "+code+" - "+Safe(post.Title,58)+(part>1?" - pt"+part:"");
                dest=Path.Combine(top,show,"Season "+options.Season.ToString("00"),name+ext);
            }else{
                string parent=Safe(shelf.Title,46)+" ["+shelf.Id+"]";
                string sub=Safe(post.Title,60)+" ["+post.Id+"]";
                string stem=Safe(Path.GetFileNameWithoutExtension(Safe(item.Name,100)),48);
                dest=Path.Combine(top,parent,sub,stem+" ["+item.Id+"]"+ext);
            }
            dest=Path.GetFullPath(dest);
            if(!dest.StartsWith(top.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase)||dest.Length>247)
                throw new Notice("Choose a shorter output path");
            return dest;
        }
    }
    public sealed class History {
        public Dictionary<string,int> Numbers=new Dictionary<string,int>();
        public Dictionary<string,Dictionary<string,long>> Saved=new Dictionary<string,Dictionary<string,long>>();
        public Dictionary<string,long> Completed=new Dictionary<string,long>();
        public List<string> Seen=new List<string>();
        public static string Settings {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CollectionShelf");}}
        public static History Read(string file) {
            try{return new JavaScriptSerializer{MaxJsonLength=33554432}.Deserialize<History>(File.ReadAllText(file))??new History();}catch{return new History();}
        }
        public static void Write(string file,object value) {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                File.WriteAllText(tmp,new JavaScriptSerializer{MaxJsonLength=33554432}.Serialize(value),new UTF8Encoding(false));
                if(File.Exists(file))File.Replace(tmp,file,null);else File.Move(tmp,file);
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
        public bool Done(Post p,Choice c) {
            Dictionary<string,long> files;
            string k=Key(p,c);
            try {
                return Saved.TryGetValue(k,out files)&&files.Count>0&&files.All(f=>f.Value>0&&File.Exists(f.Key)&&new FileInfo(f.Key).Length==f.Value);
            }catch{return false;}
        }
        public static string Key(Post p,Choice c){return Path.GetFullPath(c.Folder).TrimEnd('\\').ToUpperInvariant()+"|"+c.Key+"|"+p.Id;}
        public static string FileKey(string path,Asset item,Choice c) {
            return path.ToUpperInvariant()+"|"+(item.Kind=="Video"?c.Ceiling:0);
        }
        public int Number(Post p,Choice c) {
            string prefix=c.Show+"|"+c.Season+"|";
            string key=prefix+p.Id;
            int n;
            if(!Numbers.TryGetValue(key,out n)){
                n=Numbers.Where(x=>x.Key.StartsWith(prefix,StringComparison.Ordinal)).Select(x=>x.Value).DefaultIfEmpty(0).Max()+1;
                Numbers[key]=n;
            }
            return n;
        }
    }
    public sealed class Video {
        public sealed class Variant {public Uri Url,Audio;public int Height; public long Rate;}
        readonly ITransport net;
        public Video(ITransport t){net=t;}
        public static string Tool(string name) {
            var paths=(Environment.GetEnvironmentVariable("PATH")??"").Split(';').Select(s=>s.Trim().Trim('"'));
            paths=new[]{Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"tools")}.Concat(paths);
            foreach(string p in paths)try{
                if(Path.IsPathRooted(p)&&File.Exists(Path.Combine(p,name+".exe")))return Path.Combine(p,name+".exe");
            }catch{}
            return null;
        }
        static string Attr(string line,string key) {
            var m=Regex.Match(line,"(?:^|[:,])"+key+"=(?:\"([^\"]*)\"|([^,]*))",RegexOptions.IgnoreCase);
            return Json.First(m.Groups[1].Value,m.Groups[2].Value);
        }
        static Uri Resolve(Uri origin,string relative) {
            Uri u;
            if(!Uri.TryCreate(origin,relative,out u)||!Network.Allowed(u))throw new Notice("Unrecognized stream host");
            return u;
        }
        static string[] Lines(string text) {
            if(!text.TrimStart().StartsWith("#EXTM3U"))throw new Notice("Invalid playlist");
            var lines=text.Split('\n').Select(x=>x.Trim()).Where(x=>x!="").ToArray();
            if(lines.Any(x=>x.StartsWith("#EXT-X-KEY")||x.StartsWith("#EXT-X-SESSION-KEY")||x.Contains("KEYFORMAT=")))
                throw new Notice("Protected stream skipped");
            return lines;
        }
        public static Variant Choose(Uri url,string text,int cap) {
            var lines=Lines(text);
            var variants=new List<Variant>();
            for(int i=0;i<lines.Length;i++) {
                string l=lines[i];if(!l.StartsWith("#EXT-X-STREAM-INF:"))continue;
                if(i+1>=lines.Length||lines[i+1].StartsWith("#"))throw new Notice("Malformed stream entry");
                int h;Int32.TryParse(Attr(l,"RESOLUTION").Split('x').Last(),out h);
                long rate;long.TryParse(Attr(l,"BANDWIDTH"),out rate);
                var entry=new Variant{Height=h,Rate=rate,Url=Resolve(url,lines[i+1])};
                var group=Attr(l,"AUDIO");
                if(group!="") {
                    var track=lines.Where(x=>x.StartsWith("#EXT-X-MEDIA:")&&Attr(x,"TYPE")=="AUDIO"&&Attr(x,"GROUP-ID")==group&&Attr(x,"URI")!="")
                        .OrderByDescending(x=>Attr(x,"DEFAULT")=="YES").FirstOrDefault();
                    if(track!=null)entry.Audio=Resolve(url,Attr(track,"URI"));
                }
                if(cap==0||h<=cap)variants.Add(entry);
            }
            if(variants.Count==0&&lines.Any(x=>x.StartsWith("#EXT-X-STREAM-INF:")))throw new Notice("No stream at selected limit");
            return variants.OrderByDescending(v=>v.Height).ThenByDescending(v=>v.Rate).FirstOrDefault()??new Variant{Url=url};
        }
        public static List<Uri> Segments(Uri url,string text) {
            var lines=Lines(text);
            if(!lines.Contains("#EXT-X-ENDLIST"))throw new Notice("Live stream skipped");
            var parts=new List<Uri>();
            foreach(string line in lines) {
                if(line.StartsWith("#EXT-X-BYTERANGE")||line.Contains("BYTERANGE=")||line.StartsWith("#EXT-X-DISCONTINUITY"))
                    throw new Notice("Unsupported playlist layout");
                if(line.StartsWith("#EXT-X-MAP:"))parts.Add(Resolve(url,Attr(line,"URI")));
                else if(!line.StartsWith("#"))parts.Add(Resolve(url,line));
            }
            if(parts.Count==0)throw new Notice("No playable segments");
            return parts;
        }
        async Task Track(Uri url,string file,string prior,Action<string> progress,CancellationToken ct) {
            var parts=Segments(url,prior??await net.Manifest(url,ct));
            int i=0;
            using(var stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true)) {
                foreach(var part in parts) {
                    ct.ThrowIfCancellationRequested();
                    long pos=stream.Position;
                    for(int attempt=0;;attempt++) {
                        try {await net.Copy(part,stream,ct);break;}
                        catch(HttpRequestException) {
                            if(attempt>=2)throw;
                            stream.SetLength(pos);stream.Position=pos;
                        }
                        await Task.Delay(750*(attempt+1),ct);
                    }
                    progress("Stream "+(++i)+" of "+parts.Count);
                }
            }
        }
        static string Q(string s){return "\""+s+"\"";}
        static string Run(string tool,string args,CancellationToken ct) {
            ct.ThrowIfCancellationRequested();
            var exe=Tool(tool);
            if(exe==null)throw new Notice("Missing "+tool);
            var start=new ProcessStartInfo(exe,args){CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true};
            using(var p=Process.Start(start)) {
                var output=p.StandardOutput.ReadToEndAsync();p.BeginErrorReadLine();
                try{
                    for(int t=0;!p.WaitForExit(200);t++){
                        ct.ThrowIfCancellationRequested();
                        if(t>4500)throw new Notice("Video processing timed out");
                    }
                    ct.ThrowIfCancellationRequested();
                    if(p.ExitCode!=0)throw new Notice("Video processing failed");
                    return output.GetAwaiter().GetResult();
                }finally{try{if(!p.HasExited)p.Kill();}catch{}}
            }
        }
        public static void Verify(string file,double expected,bool requireAudio,CancellationToken ct) {
            string result=Run("ffprobe","-v error -protocol_whitelist file -show_entries stream=codec_type,width,height:format=duration -of json "+Q(file),ct);
            var info=Json.Parse(result);
            double length;
            if(expected>100000)expected/=1000;
            if(!Double.TryParse(info.Str("format.duration"),NumberStyles.Float,CultureInfo.InvariantCulture,out length)||
                length<=0||!info.Items("streams").Any(x=>x.Str("codec_type")=="video")||
                (requireAudio&&!info.Items("streams").Any(x=>x.Str("codec_type")=="audio")) ||
                (expected>0 && Math.Abs(length-expected)>Math.Max(3,expected*0.003)))
                throw new Notice("Video check failed");
        }
        public async Task Save(Asset item,string dest,int cap,Action<string> progress,CancellationToken ct) {
            Uri url=Network.Media(item.Url);
            bool hls=url.AbsolutePath.EndsWith(".m3u8",StringComparison.OrdinalIgnoreCase);
            if(Tool("ffprobe")==null || (hls&&Tool("ffmpeg")==null))throw new Notice("Video tools needed");
            if(!hls) {
                using(var output=new FileStream(dest,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true))
                    await net.Copy(url,output,ct);
            } else {
                var text=await net.Manifest(url,ct);var choice=Choose(url,text,cap);
                string v=dest+".v",a=dest+".a";
                try {
                    await Track(choice.Url,v,choice.Url==url?text:null,progress,ct);
                    if(choice.Audio!=null)await Track(choice.Audio,a,null,progress,ct);
                    progress("Joining tracks");
                    string input="-protocol_whitelist file -i "+Q(v);
                    if(choice.Audio!=null)input+=" -protocol_whitelist file -i "+Q(a)+" -map 0:v:0 -map 1:a:0";
                    else input+=" -map 0:v:0 -map 0:a:0?";
                    Run("ffmpeg","-nostdin -n -v error -xerror "+input+" -c copy -movflags +faststart -f mp4 "+Q(dest),ct);
                }finally{if(File.Exists(v))File.Delete(v);if(File.Exists(a))File.Delete(a);}
            }
            progress("Checking video");
            Verify(dest,item.Duration,hls,ct);
        }
    }
    public sealed class Export {
        readonly ITransport net;
        public Export(ITransport transport){net=transport;}
        public async Task Save(Asset item,string dest,int cap,Action<string> progress,CancellationToken ct) {
            ct.ThrowIfCancellationRequested();
            if(File.Exists(dest))throw new Notice("File already exists");
            var folder=Path.GetDirectoryName(dest);
            Directory.CreateDirectory(folder);
            string tmp=Path.Combine(folder,"."+Guid.NewGuid().ToString("N")+".part");
            try{
                if(item.Kind=="Video")await new Video(net).Save(item,tmp,cap,progress,ct);
                else if(item.Kind=="Text") File.WriteAllText(tmp,item.Text,new UTF8Encoding(false));
                else using(var stream=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true)) {
                    await net.Copy(Network.Media(item.Url),stream,ct);
                }
                ct.ThrowIfCancellationRequested();
                if(new FileInfo(tmp).Length==0)throw new Notice("Empty file");
                File.Move(tmp,dest);
            } finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
    }
}
