// DBSM: see the game servers and start, stop or restart them from another PC.
// Nothing secret is in here: the access code and the AMP token are pasted on the first start.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

[assembly: AssemblyTitle("DBSM")]
[assembly: AssemblyProduct("DBSM")]
[assembly: AssemblyDescription("Shows, starts and stops the Da Bude Smurt game servers")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

class Server
{
    public string Id, Name, Who = "", Why = ""; public bool Suspended, Mine; public int Status, Online, Max; public double Memory, Cpu;
    public int Spikes = -1; public double Worst;   // -1: not known
}

// The panel gave no answer. Off: Cloudflare cannot even reach the PC.
class NoAnswer : Exception { public readonly bool Off; public NoAnswer(bool off) : base(off ? "The server PC is off, or it has no internet." : "The server PC is on, but AMP does not answer. It may still be starting.") { Off = off; } }
class Song { public bool Online, Paused; public string Title; public int Queued; }
class Route { public string Id, Name, Address, Ports; public bool Minecraft, Friend; }   // Friend: added with this app, so it may be removed with it
class Plan { public string Id, Name, Action; public DateTime At; public bool Last; }

// What the console knows about a server, put in by build.ps1. The addresses come from the server PC, through the Worker.
class Known
{
    public string Title, Name, Address = "", Ports = ""; public bool Minecraft;
    public static readonly string[] Lines = Program.Text("servers.txt");
    public static readonly double PcMemory = double.Parse(Lines[0], CultureInfo.InvariantCulture);
    static readonly List<Known> all = Lines.Skip(1).Select(l => l.Split('\t')).Where(p => p.Length == 3).Select(p => new Known { Title = p[0], Name = p[1], Minecraft = p[2] == "True" }).ToList();
    public static Known Find(string name) { return all.FirstOrDefault(k => string.Equals(k.Title, name, StringComparison.OrdinalIgnoreCase) || string.Equals(k.Name, name, StringComparison.OrdinalIgnoreCase)) ?? new Known { Title = name, Name = name }; }
    public static List<Route> Routes;   // null: not known yet
    public static Route RouteOf(Server s) { var l = Routes; return l == null ? null : l.FirstOrDefault(r => r.Id.Length == 8 && s.Id.StartsWith(r.Id)); }
    public static Known Of(Server s)
    {
        var k = Find(s.Name); var r = RouteOf(s); if (r == null) return k;
        return new Known { Title = k.Title, Name = k.Name, Address = r.Address, Ports = r.Ports, Minecraft = r.Minecraft };
    }
}

// The numbers on a card. They change without building the list again, so the focus stays.
public class Numbers : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler PropertyChanged;
    public string Memory { get; set; } public double Share { get; set; } public double Processor { get; set; } public Visibility ShowUse { get; set; }
    public string Lag { get; set; } public string Longest { get; set; } public Brush LagColor { get; set; } public Visibility ShowLag { get; set; }
    public void Changed() { if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs("")); }
}

// One card, with the names the console's card uses.
public class Row
{
    public Visibility ShowDelete { get; set; } public string Id { get; set; } public string RouteText { get; set; } public string RouteTip { get; set; } public Visibility ShowRoute { get; set; }
    public string Name { get; set; } public string Letters { get; set; } public string Status { get; set; } public Brush Color { get; set; } public ImageSource Icon { get; set; } public double IconOpacity { get; set; }
    public string Address { get; set; } public string Ports { get; set; } public string Players { get; set; } public double PlayersShare { get; set; } public string Who { get; set; } public string WhoIcon { get; set; } public Numbers Live { get; set; }
    public Visibility ShowLetters { get; set; } public Visibility ShowAddress { get; set; } public Visibility ShowStart { get; set; } public Visibility ShowStop { get; set; } public Visibility ShowPlayers { get; set; } public Visibility ShowWho { get; set; }
}

// Talks to AMP through Cloudflare. The access code holds the address and Cloudflare's id and secret; the token is the person's own, from AMP.
class Panel
{
    string url, id, secret, token, name, key, once, me;   // name and key: only in a second-level code; once: the number of a full access key; me: the person's number in AMP
    public string Token { get { return token; } }
    public string Url { get { return url; } }
    public bool Level2 { get { return key != ""; } }
    public string Domain { get { return Regex.Replace(url, @"^https?://(panel\.)?", ""); } }

    public static Panel Parse(string code, string token)
    {
        code = Regex.Replace(code, @"\s", ""); token = token.Trim();
        if (!code.StartsWith("DBS1.")) throw new Exception("This is not an access code. It starts with DBS1.");
        Dictionary<string, object> d = null;
        try { d = Json(Encoding.UTF8.GetString(Convert.FromBase64String(code.Substring(5)))) as Dictionary<string, object>; } catch (Exception) { }
        var p = new Panel { url = Text(d, "u"), id = Text(d, "i"), secret = Text(d, "s"), token = token, name = Text(d, "n"), key = Text(d, "k"), once = Text(d, "o") };
        if (p.url == "" || p.id == "" || p.secret == "") throw new Exception("The access code is not complete. Copy all of it and try again.");
        if (!Regex.IsMatch(p.url, @"^(https://[a-z0-9.-]+|http://127\.0\.0\.1:\d+)$")) throw new Exception("The access code has an address that is not safe.");
        if ((token == "" && p.once == "") || !Regex.IsMatch(token, @"^[\x21-\x7E]*$")) throw new Exception("Paste your AMP token too. You make it in AMP, under your own account.");
        return p;
    }

    static object Json(string text) { return new JavaScriptSerializer { MaxJsonLength = 20000000 }.DeserializeObject(text); }
    static object Get(object o, string key) { object v; var d = o as Dictionary<string, object>; return d != null && d.TryGetValue(key, out v) ? v : null; }
    static string Text(object o, string key) { return Convert.ToString(Get(o, key), CultureInfo.InvariantCulture); }
    static double Number(object o, string key) { var v = Get(o, key); return v == null ? 0 : Convert.ToDouble(v, CultureInfo.InvariantCulture); }

    // No redirects: Cloudflare answers a bad code with one, and the keys must never travel to another address.
    // $music: the owner's Cloudflare Worker, next to the panel. Most of its answers are public, so it only gets the keys where it has to check them at the panel.
    object Ask(string method, string path, object body = null, bool music = false)
    {
        var q = (HttpWebRequest)WebRequest.Create((music ? url.Replace("://panel.", "://music.") : url) + path); bool keys = !music || method == "POST" || path == "/route/list";
        q.Method = method; q.AllowAutoRedirect = false; q.Timeout = q.ReadWriteTimeout = 20000; q.Accept = "application/json"; q.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate; q.UserAgent = "DBSM";
        if (keys) { q.Headers["Authorization"] = "Bearer " + (path == "/wake" ? WakeKey : token); q.Headers[music ? "X-Access-Id" : "CF-Access-Client-Id"] = id; q.Headers[music ? "X-Access-Secret" : "CF-Access-Client-Secret"] = secret; }
        HttpWebResponse a;
        try
        {
            if (body != null) { var b = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(body)); q.ContentType = "application/json"; using (var w = q.GetRequestStream()) w.Write(b, 0, b.Length); }
            else if (method == "POST") q.ContentLength = 0;
            a = (HttpWebResponse)q.GetResponse();
        }
        catch (WebException e) { a = e.Response as HttpWebResponse; if (a == null) throw new Exception(method == "POST" && e.Status == WebExceptionStatus.Timeout ? "The answer took too long. It may have worked all the same, so look at the servers before you try again." : "The servers cannot be reached. Check your internet connection."); }
        using (a)
        {
            int code = (int)a.StatusCode;
            if (music && (code == 500 || path == "/wake" && code > 500)) throw new Exception("The service behind this app does not answer right now. Try again in a minute.");
            if (!music && (code == 530 || code >= 502 && code <= 504)) throw new NoAnswer(code == 530);   // 530: the tunnel of the PC is gone; 502 to 504: it is there, AMP is not
            if (code >= 500) throw new Exception("The PC with the servers does not answer. It may be off.");
            if (code == 401 && path == "/wake") throw new Exception("Your access code may not turn on the PC. It may have run out, or it is not a second-level code.");
            bool cloudflare = false; if (code == 401) using (var r = new StreamReader(a.GetResponseStream())) cloudflare = r.ReadToEnd().Contains("\"aud\"");   // it refuses a dead code with 401, as AMP does a dead token
            if (cloudflare || (code >= 300 && code < 400) || (a.ContentType ?? "").StartsWith("text/html")) throw new Exception("The access code does not work any more. Ask for a new one.");
            if (code == 401) throw new Exception("AMP does not accept your token. It may have expired: make a new one in AMP.");
            if (code == 403) throw new Exception("Your AMP account is not allowed to do this.");
            if (code == 429) throw new Exception("Too many requests are waiting. Try again later.");
            if (code >= 400) throw new Exception("AMP refused this (HTTP " + code + ").");
            using (var r = new StreamReader(a.GetResponseStream(), Encoding.UTF8)) { var t = r.ReadToEnd(); return t == "" ? null : Json(t); }
        }
    }

    // Made from the secret in the code, so the secret itself stays here. The same as Get-WakeHash in routes.ps1 of the console, before its SHA-256.
    string WakeKey { get { using (var h = new HMACSHA256(Encoding.UTF8.GetBytes(key))) return string.Concat(h.ComputeHash(Encoding.UTF8.GetBytes("wake")).Select(b => b.ToString("x2"))); } }
    // Leaves a request for the router next to the server PC, which looks every 10 seconds and turns it on.
    public string Wake()
    {
        var j = Ask("POST", "/wake", null, true); if (Get(j, "on") as bool? == true) return "The PC is on already. It should show here in a moment.";
        return Get(j, "seen") == null || Number(j, "seen") >= 180 ? "The request is waiting, but the router next to the PC has not looked lately. It may be off or without internet." : "The request is on its way. The PC needs a few minutes to start, and then this page shows the servers by itself. If nothing happens, try again.";
    }
    // A full access key brings its AMP token, which the Worker hands out once.
    public void Fetch()
    {
        if (token != "") return;
        token = Text(Ask("POST", "/key/take", new Dictionary<string, object> { { "id", once } }, true), "token");
        if (token == "") throw new Exception("This key was already used, or it is older than an hour. Make a new one in the Management Console.");
    }
    public Song Music() { var j = Ask("GET", "/", null, true); return new Song { Online = Get(j, "online") as bool? == true, Title = Text(j, "title"), Paused = Get(j, "paused") as bool? == true, Queued = (int)Number(j, "queued") }; }
    public int NewestApp(out string sha256) { var j = Ask("GET", "/app", null, true); sha256 = Text(j, "sha256"); return (int)Number(j, "version"); }
    // With the title, so a song that starts just now is not skipped by mistake.
    public void Command(string what, string title) { Ask("POST", "/command", new Dictionary<string, object> { { "do", what }, { "title", title } }, true); }
    public List<Route> Routes()
    {
        var l = Get(Ask("GET", "/route/list", null, true), "routes") as object[];
        return l == null ? null : l.Select(r => new Route { Id = Text(r, "id"), Name = Text(r, "name"), Address = Text(r, "address"), Ports = Text(r, "ports"), Minecraft = Get(r, "minecraft") as bool? == true, Friend = Get(r, "friend") as bool? == true }).ToList();
    }
    // Asks the server PC to add or remove an address. It checks the signature, so nobody on the way can change or make up a request (routes.ps1 of the console).
    public string Change(string what, string server, string sub)
    {
        var number = Guid.NewGuid().ToString();
        var body = new JavaScriptSerializer().Serialize(new Dictionary<string, object> { { "id", number }, { "name", name }, { "time", DateTimeOffset.UtcNow.ToUnixTimeSeconds() }, { "do", what }, { "server", server }, { "sub", sub } });
        body = Regex.Replace(body, @"[^\x00-\x7F]", m => "\\u" + ((int)m.Value[0]).ToString("x4"));   // plain letters only: the signature must survive every program on the way
        using (var h = new HMACSHA256(Encoding.UTF8.GetBytes(key)))
            Ask("POST", "/route", new Dictionary<string, object> { { "id", number }, { "body", body }, { "sig", string.Concat(h.ComputeHash(Encoding.UTF8.GetBytes(body)).Select(b => b.ToString("x2"))) } }, true);
        return number;
    }
    // null: not finished yet
    public string Answer(string number, out bool ok) { var j = Ask("GET", "/route?id=" + number, null, true); ok = Get(j, "ok") as bool? == true; return Text(j, "state") == "done" ? Text(j, "text") : null; }
    // AMP installs the game, then starts it. Checked first: what AMP could only make with more than a name. The server PC runs Windows, which is 1 in "os" and "steamLoginPlatforms".
    public void Create(string game, string title)
    {
        var t = Ask("GET", "/api/templates/" + Uri.EscapeDataString(game)); var about = Get(t, "metadata");
        if (((int)Number(about, "os") & 1) == 0 || ((int)Number(about, "containerPolicy") & 64) != 0) throw new Exception("This game does not run on the server PC as it is set up now.");   // 64: only in a container
        var body = new Dictionary<string, object> { { "templateSlug", game }, { "displayName", title }, { "description", "" }, { "spireId", null }, { "startNow", true }, { "startOnBoot", false } };
        if (((int)Number(t, "steamLoginPlatforms") & 1) != 0)   // AMP signs in to Steam with an account that was saved there; the app only gets its number
        {
            // shortcut: the first one, the person's own before the owner's. Let them choose when there are more accounts with different games.
            var steam = List(Ask("GET", "/api/credentials")).Where(c => Text(c, "kind") == "SteamCmd" && (Get(c, "mine") as bool? == true || Text(c, "visibility") == "Public")).OrderBy(c => Get(c, "mine") as bool? != true).FirstOrDefault();
            if (steam == null) throw new Exception("This game can only be downloaded with a Steam account that owns it, and AMP has none you may use. Ask the owner to add one in AMP and make it Public.");
            body["credentialId"] = Text(steam, "id");
        }
        Ask("POST", "/api/shards", body);
    }
    bool IsMine(object shard) { return !string.IsNullOrEmpty(me) && Text(shard, "createdByUserId") == me; }
    public static bool CanDelete(int status) { return status == 0 || status == 110 || status >= 200; }   // stopped, failed, or waiting for an answer before its first start
    // AMP keeps the files of a deleted server until somebody purges it there, so the owner can bring it back. Looked up again first: the list may be old.
    public void Delete(string server)
    {
        var path = "/api/shards/" + Guid.Parse(server);
        if (!IsMine(Ask("GET", path))) throw new Exception("You can only delete servers you made yourself.");
        if (!CanDelete((int)Number(Ask("GET", path + "/state"), "status"))) throw new Exception("It is not stopped. Stop it first.");
        Ask("DELETE", path);
    }
    public void Say(string server, string text) { Ask("POST", "/api/shards/" + server + "/console", new Dictionary<string, object> { { "command", "say " + text } }); }

    class Seen { public DateTime At; public int Status = -1, Spikes = -1; public double Worst; public string Why = ""; }
    readonly Dictionary<string, Seen> seen = new Dictionary<string, Seen>();   // the console is long, so it is read once a minute, and once when a server stopped

    static object[] List(object o) { return o as object[] ?? new object[0]; }

    public List<Server> Servers()
    {
        var list = new List<Server>();
        var all = List(Ask("GET", "/api/shards?includeDeleted=false"));
        if (me == null && Level2) try { me = Text(Ask("GET", "/api/profile"), "id"); } catch (Exception) { }   // only for Delete server; the rest works without
        foreach (var s in all)
        {
            var x = new Server { Id = Guid.Parse(Text(s, "id")).ToString(), Name = Text(s, "displayName"), Suspended = Get(s, "suspended") as bool? == true, Mine = IsMine(s) }; list.Add(x);
            if (x.Suspended) continue;
            var path = "/api/shards/" + x.Id; x.Status = (int)Number(Ask("GET", path + "/state"), "status");
            // The rest is extra: without the right for it, the card just shows less.
            if (x.Status == 25) try
            {
                var m = List(Ask("GET", path + "/metrics?minutes=1")).LastOrDefault();
                x.Online = (int)Number(m, "activeUsers"); x.Max = (int)Number(m, "maxUsers"); x.Memory = Number(m, "memoryMb"); x.Cpu = Number(m, "cpuPercent");
                if (x.Online > 0) x.Who = string.Join(", ", List(Ask("GET", path + "/users")).Select(u => Text(u, "name")).Where(n => n != "").Distinct());
            }
            catch (Exception) { }
            if (Known.Of(x).Minecraft) try { Console(x, path); } catch (Exception) { }
        }
        return list;
    }

    void Console(Server x, string path)
    {
        Seen k; if (!seen.TryGetValue(x.Id, out k)) seen[x.Id] = k = new Seen();
        bool down = x.Status == 0 || x.Status >= 200;
        if (down ? k.Status != x.Status : x.Status == 25 && (k.Status != 25 || DateTime.Now > k.At.AddMinutes(1)))
        {
            var lines = List(Get(Ask("GET", path + "/console/history?limit=500"), "lines"));
            if (down) k.Why = Why(lines);
            else
            {
                var ms = lines.Where(l => When(l) > DateTimeOffset.UtcNow.AddMinutes(-10)).Select(l => Regex.Match(Text(l, "text"), @"Can't keep up!.*Running (\d+)ms")).Where(m => m.Success).Select(m => double.Parse(m.Groups[1].Value)).ToList();
                k.Spikes = ms.Count; k.Worst = ms.Count == 0 ? 0 : ms.Max(); k.Why = "";
            }
            k.At = DateTime.Now;
        }
        k.Status = x.Status;
        if (x.Status == 25) { x.Spikes = k.Spikes; x.Worst = k.Worst; } else if (down) x.Why = k.Why;
    }

    static DateTimeOffset When(object line) { DateTimeOffset t; return DateTimeOffset.TryParse(Text(line, "timestamp"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out t) ? t : DateTimeOffset.MinValue; }

    // As Get-StopReason in the console's amp.ps1: nothing for a normal stop, and the chat does not count.
    static string Why(object[] lines)
    {
        lines = lines.Where(l => Text(l, "text") != "" && !Regex.IsMatch(Text(l, "text"), @"^(<|\[\w+\] <)") && Text(l, "kind") != "error" && Text(l, "kind") != "marker").ToArray(); if (lines.Length == 0) return "";
        var from = When(lines.Last()).AddMinutes(-10); var text = lines.Where(l => When(l) >= from).Select(l => Text(l, "text")).ToList();
        foreach (var c in Program.Text("causes.txt").Select(c => c.Split('\t'))) if (text.Any(t => Regex.IsMatch(t, c[0], RegexOptions.IgnoreCase))) return c[1];
        if (!text.Any(t => t.Contains("crash report has been saved") || t.Contains("---- Minecraft Crash Report"))) return "";
        var what = text.Select(t => Regex.Match(t, @"^\s*Description: (.{3,120})")).LastOrDefault(m => m.Success);
        return "It crashed. " + (what == null ? "" : "Minecraft calls it \"" + what.Groups[1].Value.Trim() + "\". ") + "The console in AMP says more.";
    }

    public void Power(string server, string action) { Ask("POST", "/api/shards/" + Guid.Parse(server) + "/" + action); }
}

class Program
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attribute, ref int value, int size);
    class Doing { public string Text; public DateTime Until; }

    static readonly string KeyFile = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA"), "DaBudeSmurtServers", "key.dat");   // the first name of the app; kept, so nobody has to paste their keys again
    static readonly bool Dark = Equals(Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1), 0);

    readonly Window win = Load("window");
    readonly Dictionary<string, Doing> doing = new Dictionary<string, Doing>();
    readonly Dictionary<string, Numbers> live = new Dictionary<string, Numbers>(); readonly Dictionary<string, ImageSource> icons = new Dictionary<string, ImageSource>();
    readonly Dictionary<string, Plan> planned = new Dictionary<string, Plan>();   // a stop or restart the players were told about
    static readonly string Exe = Assembly.GetExecutingAssembly().Location;
    int version = int.Parse(Text("version.txt")[0]); bool restart; Song song; string sent = ""; bool readingSong; DateTime nextSong, nextVersion, sentUntil;
    Panel panel; List<Server> servers = new List<Server>(); DateTime next, errorUntil; string error = "", shown = ""; bool reading;

    string trusted = "";   // the panel address the person said yes to: a false code must not get the AMP token
    string asked = ""; DateTime askedAt, nextRoutes; bool readingRoutes;   // asked: the number of a request the server PC has not answered yet

    static Stream Resource(string name) { return Assembly.GetExecutingAssembly().GetManifestResourceStream(name); }
    public static string[] Text(string name) { using (var r = new StreamReader(Resource(name))) return r.ReadToEnd().Replace("\r", "").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries); }
    static ImageSource Icon(string name) { var s = Resource("icon " + name + ".png"); return s == null ? null : BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad); }
    static Window Load(string name)
    {
        var w = (Window)XamlReader.Load(Resource(name + (Dark ? "-dark.xaml" : "-light.xaml")));
        if (Dark) w.SourceInitialized += (s, e) => { int on = 1; DwmSetWindowAttribute(new WindowInteropHelper(w).Handle, 20, ref on, 4); };
        return w;
    }
    T El<T>(string name) where T : class { return (T)win.FindName(name); }
    void Show(string name, bool on) { El<UIElement>(name).Visibility = Seen(on); }
    static Visibility Seen(bool on) { return on ? Visibility.Visible : Visibility.Collapsed; }
    void Say(string box, string text, string color) { var t = El<TextBlock>(box); if (t.Text != text) t.Text = text; t.Foreground = (Brush)win.FindResource("c" + color); }

    [STAThread]
    static void Main()
    {
        try
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            new Program().Run();
        }
        catch (Exception e) { MessageBox.Show(e.Message, "DBSM", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    void Run()
    {
        El<Image>("LogoImg").Source = win.Icon = BitmapFrame.Create(Resource("logo.png"), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        El<Button>("KeySave").Click += (s, e) => Connect();
        El<Button>("KeyBtn").Click += (s, e) => { if (MayDrop("Change the keys?", "Change keys")) { planned.Clear(); ShowKeys(""); } };
        El<Button>("PanelBtn").Click += (s, e) => { try { System.Diagnostics.Process.Start(panel.Url); } catch (Exception x) { Say("Note", "The browser could not be opened. " + x.Message, "Text"); } };   // Parse only lets web addresses through
        El<Button>("WakeBtn").Click += (s, e) => Wake();
        El<Button>("NewsBtn").Click += (s, e) => { var d = News(); d.Owner = win; d.ShowDialog(); };
        El<Button>("MakeBtn").Click += (s, e) => NewServer();
        El<Button>("CheckBtn").Click += (s, e) => { error = ""; Read(); };
        El<ImageBrush>("MusicIcon").ImageSource = Icon("Music bot");
        El<Button>("MusicPause").Click += (s, e) => Order(song.Paused ? "resume" : "pause");
        El<Button>("MusicSkip").Click += (s, e) => Order("skip");
        win.Closing += (s, e) => e.Cancel = !MayDrop("Close the app?", "Close");
        win.Closed += (s, e) => { if (restart) System.Diagnostics.Process.Start(Exe); };
        El<Button>("NewStart").Click += (s, e) => { restart = true; win.Close(); restart = false; };   // closing can be called off
        El<Button>("KeyBack").Click += (s, e) => ShowHome();
        El<Button>("KeyForget").Click += (s, e) => { File.Delete(KeyFile); panel = null; planned.Clear(); Clear(); NoRoutes(); ShowKeys(""); };
        El<ItemsControl>("List").AddHandler(Button.ClickEvent, new RoutedEventHandler((s, e) => { var b = (Button)e.OriginalSource; if (b.Uid == "copy") Copy(b); else if (b.Uid == "route") Change((string)b.Tag); else if (b.Uid == "delete") Delete((string)b.Tag); else Power(((Row)b.DataContext).Id, b.Uid); }));
        ShowKeys("");
        if (File.Exists(KeyFile)) try
        {
            var t = Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(KeyFile), null, DataProtectionScope.CurrentUser)).Split('\n');
            panel = Panel.Parse(t[0], t[1]); trusted = panel.Url; ShowHome();
        }
        catch (Exception) { ShowKeys("The saved keys cannot be read. Paste them again."); }
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (s, e) => { RunPlans(); if (panel != null && DateTime.Now >= nextSong && win.WindowState != WindowState.Minimized) ReadSong(); if (panel != null && DateTime.Now >= next && win.WindowState != WindowState.Minimized) Read(); if (panel != null && DateTime.Now >= nextRoutes && win.WindowState != WindowState.Minimized) ReadRoutes(); };
        timer.Start();
        new Application().Run(win);
    }

    // A planned stop only happens while the app stays open with the same keys.
    bool MayDrop(string head, string button) { return planned.Count == 0 || Ask(head, string.Join("\n", planned.Values.Select(x => x.Name + ": " + When(x) + ".")) + "\n\nThis will not happen then, but the players were told.", button) == 1; }
    void ShowHome() { Show("MakeBtn", panel.Level2); Show("MakeNote", false); Show("KeyPage", false); Show("Home", true); Show("KeyBtn", true); Show("PanelBtn", true); }
    void ShowKeys(string why)
    {
        El<PasswordBox>("CodeBox").Clear(); El<PasswordBox>("TokenBox").Clear(); Say("KeyNote", why, "fail"); El<Button>("KeySave").IsEnabled = true;
        Show("KeyPage", true); Show("Home", false); Show("KeyBtn", false); Show("PanelBtn", false); Show("KeyBack", panel != null); Show("KeyForget", panel != null); El<PasswordBox>("CodeBox").Focus();
    }
    void Clear() { servers = new List<Server>(); shown = ""; El<ItemsControl>("List").ItemsSource = null; }

    async void Connect()
    {
        var save = El<Button>("KeySave"); string code = El<PasswordBox>("CodeBox").Password, token = El<PasswordBox>("TokenBox").Password;
        try
        {
            var p = Panel.Parse(code, token); Say("KeyNote", "", "Dim");
            if (p.Url != trusted && Ask("Send your keys to " + new Uri(p.Url).Host + "?", "Your access code leads to this address, and your AMP token goes there. Only continue if you know it as the address of the server owner. If you are not sure, ask them first.", "Send keys") != 1) return;
            trusted = p.Url; save.IsEnabled = false; Say("KeyNote", "Checking...", "Dim");
            await Task.Run(() => p.Fetch()); El<PasswordBox>("TokenBox").Password = token = p.Token;   // kept in the box: if the next step fails, the used key can still be tried again
            var list = await Task.Run(() => p.Servers());
            Directory.CreateDirectory(Path.GetDirectoryName(KeyFile));
            File.WriteAllBytes(KeyFile, ProtectedData.Protect(Encoding.UTF8.GetBytes(Regex.Replace(code, @"\s", "") + "\n" + token.Trim()), null, DataProtectionScope.CurrentUser));
            Clear(); NoRoutes(); panel = p; servers = list; doing.Clear(); planned.Clear(); nextSong = DateTime.MinValue; error = ""; next = DateTime.Now.AddSeconds(10); El<PasswordBox>("CodeBox").Clear(); El<PasswordBox>("TokenBox").Clear(); ShowHome(); Draw();
        }
        catch (Exception e) { Say("KeyNote", e.Message, "fail"); }
        save.IsEnabled = true;
    }

    async void Read()
    {
        if (reading) return;
        reading = true; next = DateTime.Now.AddSeconds(10); var p = panel;
        try { var list = await Task.Run(() => p.Servers()); if (p == panel) { servers = list; Draw(); } }
        catch (Exception e) { if (p == panel) NoServers(e); }
        reading = false;
    }

    // Never old buttons without a connection.
    void NoServers(Exception e)
    {
        var no = e as NoAnswer; bool off = no != null && no.Off; Clear();
        if (off) Say("State", "PC is off", "Dim"); else if (no != null) Say("State", "PC is on", "todo"); else Say("State", "Problem", "fail");
        Say("Note", off ? "" : e.Message, "Text"); Show("OffCard", off); Show("WakeBtn", panel.Level2); if (!off) Show("WakeNote", false);
    }

    // The bot is apart from the servers: its card also works while their PC is off, and is just not there when nothing is known.
    async void ReadSong()
    {
        if (readingSong) return;
        readingSong = true; nextSong = DateTime.Now.AddSeconds(DateTime.Now < sentUntil ? 3 : 10); var p = panel;
        try { song = await Task.Run(() => p.Music()); } catch (Exception) { song = null; }
        DrawSong(); readingSong = false;
        if (DateTime.Now >= nextVersion) { nextVersion = DateTime.Now.AddHours(1); Update(p); }
    }

    // A new version is put in place while the app runs, and used from the next start. So it never interrupts anything.
    async void Update(Panel p)
    {
        try { File.Delete(Exe + ".old"); } catch (Exception) { }   // the last version; it can still be closing
        try
        {
            string sha256 = ""; int v = await Task.Run(() => p.NewestApp(out sha256)); if (v <= version) return;
            try { await Task.Run(() => Install(v, sha256)); version = v; Say("NewVersion", "A new version is installed. It is used the next time you open the app.", "ok"); Show("NewStart", true); }
            catch (Exception) { Say("NewVersion", "There is a newer version of this app, but it could not be installed. It tries again in an hour.", "todo"); }
            Show("NewRow", true);
        }
        catch (Exception) { nextVersion = DateTime.Now.AddMinutes(10); }
    }

    static string Hash(byte[] b) { using (var h = SHA256.Create()) return string.Concat(h.ComputeHash(b).Select(x => x.ToString("x2"))); }
    // The file comes from the release page and its checksum from the owner's Worker, so changing one of them is not enough to get a false program in here.
    static void Install(int v, string sha256)
    {
        if (File.Exists(Exe) && Hash(File.ReadAllBytes(Exe)) == sha256) return;   // another open copy of the app already did it, and keeps the .old file in use
        byte[] b; using (var w = new WebClient()) b = w.DownloadData(string.Format(Text("version.txt")[1], v));
        if (Hash(b) != sha256) throw new Exception("The file is not the one that was announced.");
        File.WriteAllBytes(Exe + ".new", b); File.Delete(Exe + ".old"); File.Move(Exe, Exe + ".old");   // Windows lets a running program be renamed, not replaced
        try { File.Move(Exe + ".new", Exe); } catch (Exception) { File.Move(Exe + ".old", Exe); throw; }
    }

    void DrawSong()
    {
        Show("MusicCard", song != null); if (song == null) return;
        bool on = song.Online && song.Title != "";
        Say("MusicState", !song.Online ? "Offline" : !on ? "Nothing playing" : song.Paused ? "Paused" : "Playing", !on ? "Dim" : song.Paused ? "todo" : "ok"); Show("MusicPlayer", on);
        Say("MusicTitle", song.Title, "Text"); Say("MusicNext", song.Queued == 0 ? "Nothing queued" : song.Queued == 1 ? "1 song queued" : song.Queued + " songs queued", "Dim");
        if (sent != "" && (DateTime.Now >= sentUntil || sent != song.Title + song.Paused)) { sent = ""; sentUntil = DateTime.MinValue; Show("MusicNote", false); }
        var b = El<Button>("MusicPause"); b.Content = song.Paused ? "\uE768" : "\uE769"; b.ToolTip = song.Paused ? "Go on" : "Pause"; AutomationProperties.SetName(b, (string)b.ToolTip);
        b.IsEnabled = El<Button>("MusicSkip").IsEnabled = sent == "";
    }

    async void Order(string what)
    {
        var p = panel; var title = song.Title; sent = title + song.Paused; sentUntil = DateTime.Now.AddSeconds(25); DrawSong();
        Say("MusicNote", "Sent. The bot does it within about 10 seconds.", "Dim"); Show("MusicNote", true);
        try { await Task.Run(() => p.Command(what, title)); nextSong = DateTime.Now.AddSeconds(3); }
        catch (Exception e) { sentUntil = DateTime.Now.AddSeconds(8); Say("MusicNote", e.Message, "fail"); }
    }

    void NoRoutes() { Known.Routes = null; asked = ""; nextRoutes = DateTime.MinValue; Show("RouteNote", false); }
    void RouteNote(string text, string color) { Say("RouteNote", text, color); Show("RouteNote", true); }

    async void ReadRoutes()
    {
        if (readingRoutes) return;
        readingRoutes = true; nextRoutes = DateTime.Now.AddSeconds(asked != "" ? 5 : 300); var p = panel; var number = asked;
        try
        {
            bool ok = false; var text = number == "" ? null : await Task.Run(() => p.Answer(number, out ok)); if (p == panel && number == asked && number != "")
            {
                if (text == null && DateTime.Now > askedAt.AddMinutes(65)) { text = "The server PC did not answer. It may be off. Try again later."; ok = false; }   // the request is void after an hour
                if (text != null) { asked = ""; RouteNote(text, ok ? "ok" : "fail"); }
            }
            if (asked == "") { var l = await Task.Run(() => p.Routes()); if (p == panel) { Known.Routes = l; if (servers.Count > 0) Draw(); } }
        }
        catch (Exception) { if (p == panel && asked != "sending") nextRoutes = DateTime.Now.AddSeconds(asked != "" ? 5 : 30); }
        readingRoutes = false;
    }

    async void Change(string id)
    {
        var s = servers.FirstOrDefault(x => x.Id == id); if (s == null || asked != "") return;
        var p = panel; var r = Known.RouteOf(s); var name = Known.Find(s.Name).Name; string sub = "";
        if (r == null)
        {
            sub = Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-"); if (sub.Length > 30) sub = sub.Substring(0, 30); sub = sub.Trim('-');
            if (Ask("Add an address for " + name + "?", "The server PC opens the ports of this server to the internet, and players join with this address. Players on all servers may be disconnected for about 2 seconds.", "Add address", "", ref sub) != 1) return;
        }
        else if (!r.Friend || Ask("Remove the address of " + name + "?", "Players cannot join with " + r.Address + " any more. The server itself stays in AMP. Players on all servers may be disconnected for about 2 seconds.", "Remove address") != 1) return;
        asked = "sending"; nextRoutes = DateTime.MaxValue; RouteNote("Sending...", "Dim"); Draw();
        try
        {
            var number = await Task.Run(() => r == null ? p.Change("add", s.Id, sub) : p.Change("remove", r.Name, "")); if (p != panel) return;
            asked = number; askedAt = DateTime.Now; nextRoutes = DateTime.Now.AddSeconds(5); RouteNote(name + ": sent. The server PC does this within about 5 minutes. It also happens if you close the app.", "Dim");
        }
        catch (Exception e) { if (p != panel) return; asked = ""; nextRoutes = DateTime.Now.AddSeconds(30); RouteNote(name + ": " + e.Message, "fail"); }
        if (servers.Count > 0) Draw();
    }

    async void Delete(string id)
    {
        var s = servers.FirstOrDefault(x => x.Id == id); if (s == null || asked != "") return;
        var p = panel; var name = Known.Find(s.Name).Name; Action<Route> check = x => { if (x != null) throw new Exception(x.Friend ? "Remove its address first." : "The owner gave it an address. Ask them to remove that first."); };
        try { check(Known.RouteOf(s)); } catch (Exception e) { Say("MakeNote", name + ": " + e.Message, "fail"); Show("MakeNote", true); return; }
        if (Ask("Delete " + name + "?", "It disappears from AMP with its worlds and settings. Only the owner can bring it back, and only until they remove its files for good.", "Delete server") != 1) return;
        doing[id] = new Doing { Text = "Deleting...", Until = DateTime.Now.AddSeconds(60) }; Show("MakeNote", false); Draw();
        try
        {
            var l = await Task.Run(() => p.Routes()); if (p != panel) return;   // asked again: an address without a server would keep its ports open
            Known.Routes = l;
            if (l == null) throw new Exception("The addresses are not known right now. Try again in a few minutes.");
            check(Known.RouteOf(s));
            await Task.Run(() => p.Delete(id)); if (p != panel) return;
            servers = servers.Where(x => x.Id != id).ToList(); Say("MakeNote", name + " is deleted. The owner can bring it back in AMP.", "ok");
        }
        catch (Exception e) { if (p != panel) return; Say("MakeNote", name + ": " + e.Message, "fail"); }
        doing.Remove(id); Show("MakeNote", true); Draw();
    }

    async void Wake()
    {
        var p = panel; var b = El<Button>("WakeBtn"); b.IsEnabled = false; Say("WakeNote", "Sending...", "Dim"); Show("WakeNote", true); int wait = 0;
        try { var said = await Task.Run(() => p.Wake()); if (p == panel) Say("WakeNote", said, "Text"); wait = 20000; }   // the router needs up to 10 seconds
        catch (Exception e) { if (p == panel) Say("WakeNote", e.Message, "fail"); }
        await Task.Delay(wait); b.IsEnabled = true;
    }

    // Shows CHANGELOG.md like New-ChangesDialog in the console: "## " is a version, "### " a group of changes and "- **Name:** text" one change.
    Window News()
    {
        var d = Load("news"); var rows = (StackPanel)d.FindName("Rows"); StackPanel to = null;
        foreach (var line in Text("CHANGELOG.md"))
        {
            var item = Regex.Match(line, @"^- \*\*(.+?):?\*\* (.+)");
            if (line.StartsWith("## ")) Line(rows, line.Substring(3), 18, "Text", 18, 4).FontWeight = FontWeights.SemiBold;
            else if (line.StartsWith("### "))
            {
                var box = new StackPanel(); to = box; rows.Children.Add(new Border { Style = (Style)d.FindResource("Card"), Margin = new Thickness(0, 8, 0, 4), Child = box });
                var name = line.Substring(4); var color = (Brush)d.FindResource(name == "New" ? "cok" : name == "Improved" ? "cAccent" : "ctodo");
                box.Children.Add(new Border { BorderBrush = color, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 2, 10, 2), HorizontalAlignment = HorizontalAlignment.Left, Child = new TextBlock { Text = name, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = color } });
            }
            else if (item.Success) { Line(to, item.Groups[1].Value, 14, "Text", 10, 0); Line(to, char.ToUpper(item.Groups[2].Value[0]) + item.Groups[2].Value.Substring(1), 13, "Dim", 1, 0); }
        }
        ((UIElement)d.FindName("Scroll")).Focus(); return d;
    }
    TextBlock Line(StackPanel to, string text, double size, string color, double above, double below) { var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = size, Foreground = (Brush)win.FindResource("c" + color), Margin = new Thickness(0, above, 0, below) }; to.Children.Add(t); return t; }

    static readonly string[][] Games = Text("games.txt").Select(l => l.Split('\t')).ToArray();   // title and AMP's name for it
    // The window that asks for the game and the name. $create gets both.
    Window AskServer(Action<string[], string> create)
    {
        var d = Load("new"); d.Title = "DBSM"; var find = (TextBox)d.FindName("Find"); var list = (ListBox)d.FindName("Games"); var name = (TextBox)d.FindName("Title"); var go = (Button)d.FindName("Go"); var hint = (TextBlock)d.FindName("Hint"); string auto = "";
        Action check = () =>
        {
            bool twice = servers.Any(s => string.Equals(s.Name, name.Text.Trim(), StringComparison.OrdinalIgnoreCase) || string.Equals(Known.Find(s.Name).Name, name.Text.Trim(), StringComparison.OrdinalIgnoreCase));
            hint.Text = twice ? "There is a server with this name already." : "English letters, numbers, spaces, dots and dashes.";
            go.IsEnabled = list.SelectedItem != null && !twice && Regex.IsMatch(name.Text.Trim(), @"\A[A-Za-z0-9][A-Za-z0-9 ._-]{0,39}\z");   // what an address can be made for, see Get-CleanName in the console
        };
        Action fill = () =>
        {
            var t = find.Text.Trim(); list.ItemsSource = Games.Where(g => (g[0] + " " + g[1]).IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0).OrderBy(g => !g[0].StartsWith(t, StringComparison.OrdinalIgnoreCase)).ToList();   // stays in order of title otherwise
            list.SelectedIndex = t != "" && list.Items.Count > 0 ? 0 : -1; ((UIElement)d.FindName("None")).Visibility = Seen(list.Items.Count == 0); check();
        };
        list.SelectionChanged += (s, e) =>
        {
            var g = list.SelectedItem as string[]; if (g != null) list.ScrollIntoView(g);
            if (g != null && name.Text == auto) { auto = Regex.Replace(Regex.Replace(g[0], "[^A-Za-z0-9 ._-]", ""), @"\s+", " ").TrimStart(' ', '.', '_', '-'); name.Text = auto = auto.Substring(0, Math.Min(40, auto.Length)).Trim(); }   // until the person types a name
            check();
        };
        find.TextChanged += (s, e) => fill(); name.TextChanged += (s, e) => check();
        list.PreviewMouseLeftButtonUp += (s, e) => { var x = e.OriginalSource as FrameworkElement; var g = x == null ? null : x.DataContext as string[]; if (g != null) list.SelectedItem = g; };   // the rows take no focus, so they do not select themselves
        find.PreviewKeyDown += (s, e) => { int step = e.Key == Key.Down ? 1 : e.Key == Key.Up ? -1 : 0; if (step == 0) return; list.SelectedIndex = Math.Max(0, Math.Min(list.Items.Count - 1, list.SelectedIndex + step)); e.Handled = true; };
        go.Click += (s, e) => { create((string[])list.SelectedItem, name.Text.Trim()); d.Close(); };
        fill(); find.Focus(); return d;
    }
    void NewServer() { string[] game = null; string name = ""; var d = AskServer((g, n) => { game = g; name = n; }); d.Owner = win; d.ShowDialog(); if (game != null) Create(game, name); }
    async void Create(string[] game, string name)
    {
        var p = panel; var b = El<Button>("MakeBtn"); b.IsEnabled = false; Say("MakeNote", "Creating " + name + "...", "Dim"); Show("MakeNote", true);
        try { await Task.Run(() => p.Create(game[1], name)); if (p == panel) Say("MakeNote", name + " is created. AMP installs it now and then starts it. That can take a while, also if you close the app. Players can join once it has an address.", "ok"); }
        catch (Exception e) { if (p == panel) Say("MakeNote", name + ": " + e.Message, "fail"); }
        b.IsEnabled = true; next = DateTime.Now.AddSeconds(1);   // also after an error: AMP may have made it all the same
    }

    static string When(Plan p) { return (p.Action == "stop" ? "Stops" : "Restarts") + " in " + Math.Max(1, (int)Math.Ceiling((p.At - DateTime.Now).TotalMinutes)) + " min"; }
    async void RunPlans()
    {
        foreach (var x in planned.Values.ToList())
        {
            var left = x.At - DateTime.Now; var p = panel;
            if (left <= TimeSpan.Zero) { planned.Remove(x.Id); Do(x.Id, x.Name, x.Action); }
            else if (left.TotalMinutes <= 1 && !x.Last) { x.Last = true; try { await Task.Run(() => p.Say(x.Id, "The server " + (x.Action == "stop" ? "stops" : "restarts") + " in 1 minute.")); } catch (Exception) { } }   // they were told already
        }
    }

    // AMP's status numbers: 0 stopped, 25 running, 200 and up failed, everything else is on its way.
    string Look(Server s, out string color)
    {
        Doing d; doing.TryGetValue(s.Id, out d); color = "todo";
        if (d != null && DateTime.Now < d.Until) return d.Text;   // AMP needs a moment before its status changes
        if (s.Suspended) { color = "Dim"; return "Suspended"; }
        if (s.Status == 0) { color = "Dim"; return "Stopped"; }
        if (s.Status == 25) { color = "ok"; return "Running"; }
        if (s.Status >= 200) { color = "fail"; return "Failed"; }
        if (s.Status == 100) return "Updating...";   // also the first installation
        if (s.Status == 110) return "Waiting for you in AMP";   // such as a licence to accept
        return d != null ? d.Text : "Busy...";
    }
    static string Letters(string name) { var l = Regex.Replace(name, @"[^\p{Lu}]", ""); if (l == "") l = name.Trim().ToUpper(); return l.Substring(0, Math.Min(2, l.Length)); }

    void Draw()
    {
        Show("OffCard", false); Show("WakeNote", false);
        var en = CultureInfo.InvariantCulture;
        var rows = servers.Select(s =>
        {
            var k = Known.Of(s); string color, text = Look(s, out color); bool up = text == "Running", down = text == "Stopped" || text == "Failed";
            Plan plan; if (up && planned.TryGetValue(s.Id, out plan)) { text = When(plan); color = "todo"; }
            Numbers n; if (!live.TryGetValue(s.Id, out n)) live[s.Id] = n = new Numbers();
            n.Memory = (s.Memory / 1024).ToString("0.0", en) + " GB"; n.Share = 100 * s.Memory / Known.PcMemory; n.Processor = Math.Min(100, Math.Round(s.Cpu)); n.ShowUse = Seen(up && s.Memory > 0);
            n.Lag = s.Spikes <= 0 ? "None" : s.Spikes + (s.Spikes == 1 ? " spike" : " spikes"); n.Longest = s.Spikes <= 0 ? "" : "longest " + (s.Worst / 1000).ToString("0.0", en) + " s";
            n.LagColor = (Brush)win.FindResource(s.Spikes > 0 ? "ctodo" : "cText"); n.ShowLag = Seen(up && s.Spikes >= 0); n.Changed();
            ImageSource icon; if (!icons.TryGetValue(k.Name, out icon)) icons[k.Name] = icon = Icon(k.Name);
            bool why = down && s.Why != ""; var route = Known.RouteOf(s);
            return new Row
            {
                Id = s.Id, RouteText = route == null ? "Add address" : "Remove address", RouteTip = route == null ? "Open this server to players, with an address of its own" : "Close this server to players from the internet",
                ShowRoute = Seen(panel.Level2 && Known.Routes != null && asked == "" && (route == null || route.Friend)),
                ShowDelete = Seen(panel.Level2 && s.Mine && asked == "" && (down || s.Suspended || text == "Waiting for you in AMP")),
                Name = k.Name, Letters = Letters(k.Name), Status = text, Color = (Brush)win.FindResource("c" + color), Icon = icon, IconOpacity = up ? 1 : 0.5, ShowLetters = Seen(icon == null), Live = n,
                Address = k.Address, ShowAddress = Seen(k.Address != ""), Ports = k.Ports, ShowStart = Seen(down), ShowStop = Seen(up),
                Players = s.Max > 0 ? s.Online + " of " + s.Max : s.Online.ToString(), PlayersShare = s.Max > 0 ? 100.0 * s.Online / s.Max : 0, ShowPlayers = Seen(up && (s.Max > 0 || s.Online > 0)),   // many games cannot count players and say 0
                Who = why ? "Why it stopped: " + s.Why : "Online: " + s.Who, WhoIcon = why ? "\uE7BA" : "\uE716", ShowWho = Seen(why || (up && s.Who != ""))
            };
        }).ToList();
        var now = string.Join("\n", rows.Select(r => string.Join("|", r.Name, r.Status, r.Players, r.Who, r.ShowWho, r.Address, r.RouteText, r.ShowRoute, r.ShowDelete)));
        if (now != shown) { shown = now; El<ItemsControl>("List").ItemsSource = rows; }   // only when something changed, so the focus stays
        if (error != "" && DateTime.Now < errorUntil) { Say("State", "Problem", "fail"); Say("Note", error, "Text"); return; }
        Say("State", "PC is on", "ok"); Say("Note", rows.Count == 0 ? "Your AMP account does not show any server." : rows.Count(r => r.ShowStop == Visibility.Visible) + " of " + rows.Count + " running", "Dim");
    }

    async void Copy(Button b)
    {
        bool done = false; try { Clipboard.SetText((string)b.Tag); done = true; } catch (Exception) { }   // another app can hold the clipboard
        b.Content = done ? "\uE73E" : "\uE711"; b.ToolTip = done ? "Copied" : "Try again"; AutomationProperties.SetName(b, (string)b.ToolTip);
        await Task.Delay(2000); b.Content = "\uE8C8"; b.ToolTip = "Copy the address players join with"; AutomationProperties.SetName(b, "Copy");
    }

    // 0 = cancel, 1 = $button, 2 = $other
    int Ask(string head, string more, string button, string other = "") { string none = null; return Ask(head, more, button, other, ref none); }
    // $sub: also asks for the first part of an address, if it is not null
    int Ask(string head, string more, string button, string other, ref string sub)
    {
        var d = Load("question"); d.Owner = win; d.Title = "DBSM"; ((TextBlock)d.FindName("Head")).Text = head; int pick = 0;
        var info = (TextBlock)d.FindName("Info"); info.Text = more; info.Visibility = Seen(more != "");
        var go = (Button)d.FindName("Go"); go.Content = button; go.Click += (s, e) => { pick = 1; d.Close(); };
        var wait = (Button)d.FindName("Wait"); wait.Content = other; wait.Visibility = Seen(other != ""); wait.Click += (s, e) => { pick = 2; d.Close(); };
        if (other != "") go.Style = (Style)d.FindResource(typeof(Button));   // only one button stands out
        ((Button)d.FindName("Cancel")).Focus();
        var box = (TextBox)d.FindName("Sub");
        if (sub != null)
        {
            ((UIElement)d.FindName("SubRow")).Visibility = Visibility.Visible; ((TextBlock)d.FindName("SubEnd")).Text = "." + panel.Domain;
            box.TextChanged += (s, e) => go.IsEnabled = Regex.IsMatch(box.Text, @"\A[a-z0-9]([a-z0-9-]{0,28}[a-z0-9])?\z"); go.IsEnabled = false; box.Text = sub; box.SelectAll(); box.Focus();
        }
        d.ShowDialog(); if (sub != null) sub = box.Text; return pick;
    }

    async void Power(string id, string action)   // by id: two servers can have the same name
    {
        var s = servers.FirstOrDefault(x => x.Id == id); if (s == null) return;
        var server = Known.Find(s.Name).Name; var name = action == "stop" ? "Stop" : "Restart"; var p = panel; Plan plan;
        if (planned.TryGetValue(s.Id, out plan))
        {
            int pick = Ask(server + ": " + When(plan).ToLower(), "The players were told.", name + " now", "Call it off");
            if (pick == 0 || !planned.Remove(s.Id)) return;   // its time can come while the question is open
            if (pick == 2) { Draw(); try { await Task.Run(() => p.Say(s.Id, "The " + plan.Action + " is called off.")); } catch (Exception) { } return; }
        }
        else if (action != "start")
        {
            bool warn = s.Online > 0 && Known.Find(s.Name).Minecraft;
            var more = s.Who != "" ? "Playing now: " + s.Who + ". They will be disconnected." : s.Online > 0 ? s.Online + (s.Online == 1 ? " player" : " players") + " will be disconnected." : "";
            if (warn) more += "\n\nThe app can tell the players in the game chat, 5 minutes and 1 minute before. Keep it open until then.";
            int pick = Ask(name + " " + server + "?", more, warn ? name + " now" : name, warn ? "Warn, then wait 5 min" : ""); if (pick == 0) return;
            if (pick == 2)
            {
                planned[s.Id] = new Plan { Id = s.Id, Name = server, Action = action, At = DateTime.Now.AddMinutes(5) }; Draw();
                try { await Task.Run(() => p.Say(s.Id, "The server " + (action == "stop" ? "stops" : "restarts") + " in 5 minutes.")); }
                catch (Exception e) { planned.Remove(s.Id); error = "The players could not be warned, so nothing was done. " + e.Message; errorUntil = DateTime.Now.AddSeconds(20); if (p == panel) Draw(); }
                return;
            }
        }
        Do(s.Id, server, action);
    }

    async void Do(string id, string server, string action)
    {
        var p = panel;
        error = ""; doing[id] = new Doing { Text = action == "start" ? "Starting..." : action == "stop" ? "Stopping..." : "Restarting...", Until = DateTime.Now.AddSeconds(12) }; Draw();
        try { await Task.Run(() => p.Power(id, action)); next = DateTime.Now.AddSeconds(3); }
        catch (Exception e) { doing.Remove(id); error = server + ": " + e.Message; errorUntil = DateTime.Now.AddSeconds(20); if (p == panel) Draw(); }
    }
}
