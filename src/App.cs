// Da Bude Smurt Servers: see the game servers and start, stop or restart them from another PC.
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
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

[assembly: AssemblyTitle("Da Bude Smurt Servers")]
[assembly: AssemblyProduct("Da Bude Smurt Servers")]
[assembly: AssemblyDescription("Shows, starts and stops the Da Bude Smurt game servers")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

class Server
{
    public string Id, Name, Who = "", Why = ""; public bool Suspended; public int Status, Online, Max; public double Memory, Cpu;
    public int Spikes = -1; public double Worst;   // -1: not known
}

class Song { public bool Online, Paused; public string Title; public int Queued; }
class Plan { public string Id, Name, Action; public DateTime At; public bool Last; }

// What the console knows about a server, put in by build.ps1.
class Known
{
    public string Title, Name, Address, Ports; public bool Minecraft;
    public static readonly string[] Lines = Program.Text("servers.txt");
    public static readonly double PcMemory = double.Parse(Lines[0], CultureInfo.InvariantCulture);
    static readonly List<Known> all = Lines.Skip(1).Select(l => l.Split('\t')).Where(p => p.Length == 5).Select(p => new Known { Title = p[0], Name = p[1], Address = p[2], Ports = p[3], Minecraft = p[4] == "True" }).ToList();
    public static Known Find(string name) { return all.FirstOrDefault(k => string.Equals(k.Title, name, StringComparison.OrdinalIgnoreCase) || string.Equals(k.Name, name, StringComparison.OrdinalIgnoreCase)) ?? new Known { Title = name, Name = name, Address = "", Ports = "" }; }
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
    public string Name { get; set; } public string Letters { get; set; } public string Status { get; set; } public Brush Color { get; set; } public ImageSource Icon { get; set; } public double IconOpacity { get; set; }
    public string Address { get; set; } public string Ports { get; set; } public string Players { get; set; } public double PlayersShare { get; set; } public string Who { get; set; } public string WhoIcon { get; set; } public Numbers Live { get; set; }
    public Visibility ShowLetters { get; set; } public Visibility ShowAddress { get; set; } public Visibility ShowStart { get; set; } public Visibility ShowStop { get; set; } public Visibility ShowPlayers { get; set; } public Visibility ShowWho { get; set; }
}

// Talks to AMP through Cloudflare. The access code holds the address and Cloudflare's id and secret; the token is the person's own, from AMP.
class Panel
{
    string url, id, secret, token;

    public static Panel Parse(string code, string token)
    {
        code = Regex.Replace(code, @"\s", ""); token = token.Trim();
        if (!code.StartsWith("DBS1.")) throw new Exception("This is not an access code. It starts with DBS1.");
        Dictionary<string, object> d = null;
        try { d = Json(Encoding.UTF8.GetString(Convert.FromBase64String(code.Substring(5)))) as Dictionary<string, object>; } catch (Exception) { }
        var p = new Panel { url = Text(d, "u"), id = Text(d, "i"), secret = Text(d, "s"), token = token };
        if (p.url == "" || p.id == "" || p.secret == "") throw new Exception("The access code is not complete. Copy all of it and try again.");
        if (!Regex.IsMatch(p.url, @"^(https://[a-z0-9.-]+|http://127\.0\.0\.1:\d+)$")) throw new Exception("The access code has an address that is not safe.");
        if (token == "" || !Regex.IsMatch(token, @"^[\x21-\x7E]+$")) throw new Exception("Paste your AMP token too. You make it in AMP, under your own account.");
        return p;
    }

    static object Json(string text) { return new JavaScriptSerializer { MaxJsonLength = 20000000 }.DeserializeObject(text); }
    static object Get(object o, string key) { object v; var d = o as Dictionary<string, object>; return d != null && d.TryGetValue(key, out v) ? v : null; }
    static string Text(object o, string key) { return Convert.ToString(Get(o, key), CultureInfo.InvariantCulture); }
    static double Number(object o, string key) { var v = Get(o, key); return v == null ? 0 : Convert.ToDouble(v, CultureInfo.InvariantCulture); }

    // No redirects: Cloudflare answers a bad code with one, and the keys must never travel to another address.
    // $music: the owner's Cloudflare Worker, next to the panel. Its answers are public, so it only gets the keys with a command, to check them at the panel.
    object Ask(string method, string path, object body = null, bool music = false)
    {
        var q = (HttpWebRequest)WebRequest.Create((music ? url.Replace("://panel.", "://music.") : url) + path); bool keys = !music || method == "POST";
        q.Method = method; q.AllowAutoRedirect = false; q.Timeout = q.ReadWriteTimeout = 20000; q.Accept = "application/json"; q.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate; q.UserAgent = "DaBudeSmurtServers";
        if (keys) { q.Headers["Authorization"] = "Bearer " + token; q.Headers[music ? "X-Access-Id" : "CF-Access-Client-Id"] = id; q.Headers[music ? "X-Access-Secret" : "CF-Access-Client-Secret"] = secret; }
        HttpWebResponse a;
        try
        {
            if (body != null) { var b = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(body)); q.ContentType = "application/json"; using (var w = q.GetRequestStream()) w.Write(b, 0, b.Length); }
            else if (method == "POST") q.ContentLength = 0;
            a = (HttpWebResponse)q.GetResponse();
        }
        catch (WebException e) { a = e.Response as HttpWebResponse; if (a == null) throw new Exception("The servers cannot be reached. Check your internet connection."); }
        using (a)
        {
            int code = (int)a.StatusCode;
            if (code >= 500) throw new Exception("The PC with the servers does not answer. It may be off.");
            if ((code >= 300 && code < 400) || (a.ContentType ?? "").StartsWith("text/html")) throw new Exception("The access code does not work any more. Ask for a new one.");
            if (code == 401) throw new Exception("AMP does not accept your token. It may have expired: make a new one in AMP.");
            if (code == 403) throw new Exception("Your AMP account is not allowed to do this.");
            if (code >= 400) throw new Exception("AMP refused this (HTTP " + code + ").");
            using (var r = new StreamReader(a.GetResponseStream(), Encoding.UTF8)) { var t = r.ReadToEnd(); return t == "" ? null : Json(t); }
        }
    }

    public Song Music() { var j = Ask("GET", "/", null, true); return new Song { Online = Get(j, "online") as bool? == true, Title = Text(j, "title"), Paused = Get(j, "paused") as bool? == true, Queued = (int)Number(j, "queued") }; }
    public int NewestApp() { return (int)Number(Ask("GET", "/app", null, true), "version"); }
    // With the title, so a song that starts just now is not skipped by mistake.
    public void Command(string what, string title) { Ask("POST", "/command", new Dictionary<string, object> { { "do", what }, { "title", title } }, true); }
    public void Say(string server, string text) { Ask("POST", "/api/shards/" + server + "/console", new Dictionary<string, object> { { "command", "say " + text } }); }

    class Seen { public DateTime At; public int Status = -1, Spikes = -1; public double Worst; public string Why = ""; }
    readonly Dictionary<string, Seen> seen = new Dictionary<string, Seen>();   // the console is long, so it is read once a minute, and once when a server stopped

    static object[] List(object o) { return o as object[] ?? new object[0]; }

    public List<Server> Servers()
    {
        var list = new List<Server>();
        foreach (var s in List(Ask("GET", "/api/shards?includeDeleted=false")))
        {
            var x = new Server { Id = Guid.Parse(Text(s, "id")).ToString(), Name = Text(s, "displayName"), Suspended = Get(s, "suspended") as bool? == true }; list.Add(x);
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
            if (Known.Find(x.Name).Minecraft) try { Console(x, path); } catch (Exception) { }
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

    static readonly string KeyFile = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA"), "DaBudeSmurtServers", "key.dat");
    static readonly bool Dark = Equals(Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1), 0);

    readonly Window win = Load("window");
    readonly Dictionary<string, Doing> doing = new Dictionary<string, Doing>();
    readonly Dictionary<string, Numbers> live = new Dictionary<string, Numbers>(); readonly Dictionary<string, ImageSource> icons = new Dictionary<string, ImageSource>();
    readonly Dictionary<string, Plan> planned = new Dictionary<string, Plan>();   // a stop or restart the players were told about
    static readonly int Version = int.Parse(Text("version.txt")[0]); Song song; string sent = ""; bool readingSong; DateTime nextSong, nextVersion, sentUntil;
    Panel panel; List<Server> servers = new List<Server>(); DateTime next, errorUntil; string error = "", shown = ""; bool reading;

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
        catch (Exception e) { MessageBox.Show(e.Message, "Da Bude Smurt Servers", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    void Run()
    {
        El<Image>("LogoImg").Source = win.Icon = BitmapFrame.Create(Resource("logo.png"), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        El<Button>("KeySave").Click += (s, e) => Connect();
        El<Button>("KeyBtn").Click += (s, e) => ShowKeys("");
        El<Button>("CheckBtn").Click += (s, e) => { error = ""; Read(); };
        El<ImageBrush>("MusicIcon").ImageSource = Icon("Music bot");
        El<Button>("MusicPause").Click += (s, e) => Order(song.Paused ? "resume" : "pause");
        El<Button>("MusicSkip").Click += (s, e) => Order("skip");
        win.Closing += (s, e) => { if (planned.Count > 0 && Ask("Close the app?", string.Join("\n", planned.Values.Select(x => x.Name + ": " + When(x) + ".")) + "\n\nThis will not happen if the app is closed, but the players were told.", "Close") != 1) e.Cancel = true; };
        El<Button>("KeyBack").Click += (s, e) => ShowHome();
        El<Button>("KeyForget").Click += (s, e) => { File.Delete(KeyFile); panel = null; planned.Clear(); Clear(); ShowKeys(""); };
        El<ItemsControl>("List").AddHandler(Button.ClickEvent, new RoutedEventHandler((s, e) => { var b = (Button)e.OriginalSource; if (b.Uid == "copy") Copy(b); else Power((string)b.Tag, b.Uid); }));
        ShowKeys("");
        if (File.Exists(KeyFile)) try
        {
            var t = Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(KeyFile), null, DataProtectionScope.CurrentUser)).Split('\n');
            panel = Panel.Parse(t[0], t[1]); ShowHome();
        }
        catch (Exception) { ShowKeys("The saved keys cannot be read. Paste them again."); }
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (s, e) => { RunPlans(); if (panel != null && DateTime.Now >= nextSong && win.WindowState != WindowState.Minimized) ReadSong(); if (panel != null && DateTime.Now >= next && win.WindowState != WindowState.Minimized) Read(); };
        timer.Start();
        new Application().Run(win);
    }

    void ShowHome() { Show("KeyPage", false); Show("Home", true); Show("KeyBtn", true); }
    void ShowKeys(string why)
    {
        El<PasswordBox>("CodeBox").Clear(); El<PasswordBox>("TokenBox").Clear(); Say("KeyNote", why, "fail"); El<Button>("KeySave").IsEnabled = true;
        Show("KeyPage", true); Show("Home", false); Show("KeyBtn", false); Show("KeyBack", panel != null); Show("KeyForget", panel != null); El<PasswordBox>("CodeBox").Focus();
    }
    void Clear() { servers = new List<Server>(); shown = ""; El<ItemsControl>("List").ItemsSource = null; }

    async void Connect()
    {
        var save = El<Button>("KeySave"); string code = El<PasswordBox>("CodeBox").Password, token = El<PasswordBox>("TokenBox").Password;
        try
        {
            var p = Panel.Parse(code, token); save.IsEnabled = false; Say("KeyNote", "Checking...", "Dim");
            var list = await Task.Run(() => p.Servers());
            Directory.CreateDirectory(Path.GetDirectoryName(KeyFile));
            File.WriteAllBytes(KeyFile, ProtectedData.Protect(Encoding.UTF8.GetBytes(Regex.Replace(code, @"\s", "") + "\n" + token.Trim()), null, DataProtectionScope.CurrentUser));
            Clear(); panel = p; servers = list; doing.Clear(); planned.Clear(); nextSong = DateTime.MinValue; error = ""; next = DateTime.Now.AddSeconds(10); El<PasswordBox>("CodeBox").Clear(); El<PasswordBox>("TokenBox").Clear(); ShowHome(); Draw();
        }
        catch (Exception e) { Say("KeyNote", e.Message, "fail"); }
        save.IsEnabled = true;
    }

    async void Read()
    {
        if (reading) return;
        reading = true; next = DateTime.Now.AddSeconds(10); var p = panel;
        try { var list = await Task.Run(() => p.Servers()); if (p == panel) { servers = list; Draw(); } }
        catch (Exception e) { if (p == panel) { Clear(); Say("State", "Problem", "fail"); Say("Note", e.Message, "Text"); } }   // never old buttons without a connection
        reading = false;
    }

    // The bot is apart from the servers: its card also works while their PC is off, and is just not there when nothing is known.
    async void ReadSong()
    {
        if (readingSong) return;
        readingSong = true; nextSong = DateTime.Now.AddSeconds(DateTime.Now < sentUntil ? 3 : 10); var p = panel;
        try { song = await Task.Run(() => p.Music()); } catch (Exception) { song = null; }
        if (DateTime.Now >= nextVersion) try { var v = await Task.Run(() => p.NewestApp()); nextVersion = DateTime.Now.AddHours(1); Show("NewVersion", v > Version); } catch (Exception) { nextVersion = DateTime.Now.AddMinutes(10); }
        DrawSong(); readingSong = false;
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
        return d != null ? d.Text : "Busy...";
    }
    static string Letters(string name) { var l = Regex.Replace(name, @"[^\p{Lu}]", ""); if (l == "") l = name.Trim().ToUpper(); return l.Substring(0, Math.Min(2, l.Length)); }

    void Draw()
    {
        var en = CultureInfo.InvariantCulture;
        var rows = servers.Select(s =>
        {
            var k = Known.Find(s.Name); string color, text = Look(s, out color); bool up = text == "Running", down = text == "Stopped" || text == "Failed";
            Plan plan; if (up && planned.TryGetValue(s.Id, out plan)) { text = When(plan); color = "todo"; }
            Numbers n; if (!live.TryGetValue(s.Id, out n)) live[s.Id] = n = new Numbers();
            n.Memory = (s.Memory / 1024).ToString("0.0", en) + " GB"; n.Share = 100 * s.Memory / Known.PcMemory; n.Processor = Math.Min(100, Math.Round(s.Cpu)); n.ShowUse = Seen(up && s.Memory > 0);
            n.Lag = s.Spikes <= 0 ? "None" : s.Spikes + (s.Spikes == 1 ? " spike" : " spikes"); n.Longest = s.Spikes <= 0 ? "" : "longest " + (s.Worst / 1000).ToString("0.0", en) + " s";
            n.LagColor = (Brush)win.FindResource(s.Spikes > 0 ? "ctodo" : "cText"); n.ShowLag = Seen(up && s.Spikes >= 0); n.Changed();
            ImageSource icon; if (!icons.TryGetValue(k.Name, out icon)) icons[k.Name] = icon = Icon(k.Name);
            bool why = down && s.Why != "";
            return new Row
            {
                Name = k.Name, Letters = Letters(k.Name), Status = text, Color = (Brush)win.FindResource("c" + color), Icon = icon, IconOpacity = up ? 1 : 0.5, ShowLetters = Seen(icon == null), Live = n,
                Address = k.Address, ShowAddress = Seen(k.Address != ""), Ports = k.Ports, ShowStart = Seen(down), ShowStop = Seen(up),
                Players = s.Max > 0 ? s.Online + " of " + s.Max : s.Online.ToString(), PlayersShare = s.Max > 0 ? 100.0 * s.Online / s.Max : 0, ShowPlayers = Seen(up && (s.Max > 0 || s.Online > 0)),   // many games cannot count players and say 0
                Who = why ? "Why it stopped: " + s.Why : "Online: " + s.Who, WhoIcon = why ? "\uE7BA" : "\uE716", ShowWho = Seen(why || (up && s.Who != ""))
            };
        }).ToList();
        var now = string.Join("\n", rows.Select(r => string.Join("|", r.Name, r.Status, r.Players, r.Who, r.ShowWho)));
        if (now != shown) { shown = now; El<ItemsControl>("List").ItemsSource = rows; }   // only when something changed, so the focus stays
        if (error != "" && DateTime.Now < errorUntil) { Say("State", "Problem", "fail"); Say("Note", error, "Text"); return; }
        Say("State", "Connected", "ok"); Say("Note", rows.Count == 0 ? "Your AMP account does not show any server." : rows.Count(r => r.ShowStop == Visibility.Visible) + " of " + rows.Count + " running", "Dim");
    }

    async void Copy(Button b)
    {
        bool done = false; try { Clipboard.SetText((string)b.Tag); done = true; } catch (Exception) { }   // another app can hold the clipboard
        b.Content = done ? "\uE73E" : "\uE711"; b.ToolTip = done ? "Copied" : "Try again"; AutomationProperties.SetName(b, (string)b.ToolTip);
        await Task.Delay(2000); b.Content = "\uE8C8"; b.ToolTip = "Copy the address players join with"; AutomationProperties.SetName(b, "Copy");
    }

    // 0 = cancel, 1 = $button, 2 = $other
    int Ask(string head, string more, string button, string other = "")
    {
        var d = Load("question"); d.Owner = win; d.Title = "Da Bude Smurt Servers"; ((TextBlock)d.FindName("Head")).Text = head; int pick = 0;
        var info = (TextBlock)d.FindName("Info"); info.Text = more; info.Visibility = Seen(more != "");
        var go = (Button)d.FindName("Go"); go.Content = button; go.Click += (s, e) => { pick = 1; d.Close(); };
        var wait = (Button)d.FindName("Wait"); wait.Content = other; wait.Visibility = Seen(other != ""); wait.Click += (s, e) => { pick = 2; d.Close(); };
        if (other != "") go.Style = (Style)d.FindResource(typeof(Button));   // only one button stands out
        ((Button)d.FindName("Cancel")).Focus(); d.ShowDialog(); return pick;
    }

    async void Power(string server, string action)
    {
        var s = servers.FirstOrDefault(x => Known.Find(x.Name).Name == server); if (s == null) return;
        var name = action == "stop" ? "Stop" : "Restart"; var p = panel; Plan plan;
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
