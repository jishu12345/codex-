using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Media;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using MediaPlayer = System.Windows.Media.MediaPlayer;

sealed class QuotaWindow
{
    public readonly double Remaining;
    public readonly int Minutes;
    public readonly DateTimeOffset? Reset;

    public QuotaWindow(double used, int minutes, DateTimeOffset? reset)
    {
        Remaining = Math.Max(0, Math.Min(100, 100 - used));
        Minutes = minutes;
        Reset = reset;
    }

    public string Name
    {
        get
        {
            if (Minutes % 1440 == 0) return (Minutes / 1440) + " 天";
            if (Minutes % 60 == 0) return (Minutes / 60) + " 小时";
            return Minutes + " 分钟";
        }
    }

    public bool ResetPassed { get { return Reset.HasValue && Reset.Value <= DateTimeOffset.Now; } }
    public string Percent { get { return PercentAt(DateTimeOffset.Now); } }

    public string PercentAt(DateTimeOffset now)
    {
        return Reset.HasValue && Reset.Value <= now ? "待同步" : Remaining.ToString("0.#") + "%";
    }

    public string Countdown()
    {
        if (!Reset.HasValue) return "重置时间未提供";
        TimeSpan left = Reset.Value - DateTimeOffset.Now;
        if (left <= TimeSpan.Zero) return "已到重置时间";
        if (left.TotalDays >= 1) return (int)left.TotalDays + " 天 " + left.Hours + " 小时后重置";
        return left.ToString(@"hh\:mm\:ss") + " 后重置";
    }
}

sealed class Snapshot
{
    public DateTimeOffset Time;
    public QuotaWindow Primary;
    public QuotaWindow Secondary;
    public bool FromApi;
    public QuotaWindow Shortest { get { return Primary ?? Secondary; } }
    public string SourceLabel { get { return FromApi ? "Codex 接口" : "本地会话记录"; } }

    public string Status(DateTimeOffset now)
    {
        string format = Time.LocalDateTime.Date == now.LocalDateTime.Date ? "HH:mm:ss" : "MM-dd HH:mm";
        string age = now - Time > TimeSpan.FromMinutes(5) ? " · 较旧" : "";
        return SourceLabel + " · " + Time.LocalDateTime.ToString(format) + age;
    }

    public string Summary(DateTimeOffset now)
    {
        var lines = new List<string> { "Codex 剩余额度" };
        foreach (QuotaWindow window in new[] { Primary, Secondary })
        {
            if (window == null) continue;
            string reset = window.Reset.HasValue ? " · " + window.Reset.Value.LocalDateTime.ToString("MM-dd HH:mm") + " 重置" : "";
            lines.Add(window.Name + "剩余 " + window.PercentAt(now) + reset);
        }
        lines.Add(Status(now));
        return string.Join(Environment.NewLine, lines);
    }
}

sealed class RecoveryTracker
{
    readonly Dictionary<int, DateTimeOffset> lowWindows = new Dictionary<int, DateTimeOffset>();
    DateTimeOffset lastSample = DateTimeOffset.MinValue;

    public void Clear()
    {
        lowWindows.Clear();
        lastSample = DateTimeOffset.MinValue;
    }

    public string Observe(Snapshot latest, Func<int, int> warningLine = null)
    {
        if (latest == null || !latest.FromApi || latest.Time <= lastSample) return null;
        lastSample = latest.Time;
        List<string> restored = null;
        foreach (QuotaWindow window in new[] { latest.Primary, latest.Secondary })
        {
            if (window == null || !window.Reset.HasValue || window.Reset.Value <= latest.Time) continue;
            int threshold = warningLine == null ? 10 : warningLine(window.Minutes);
            if (window.Remaining < threshold)
            {
                lowWindows[window.Minutes] = window.Reset.Value;
                continue;
            }
            DateTimeOffset previousReset;
            if (lowWindows.TryGetValue(window.Minutes, out previousReset) &&
                latest.Time >= previousReset && window.Reset.Value > previousReset)
            {
                if (restored == null) restored = new List<string>(2);
                restored.Add(window.Name + " " + window.PercentAt(latest.Time));
                lowWindows.Remove(window.Minutes);
            }
        }
        return restored == null ? null : string.Join("  ·  ", restored);
    }
}

sealed class TurnCost
{
    public long End { get; set; }
    public long Duration { get; set; }
    public double? ShortBefore { get; set; }
    public double? LongBefore { get; set; }
    public double? ShortAfter { get; set; }
    public double? LongAfter { get; set; }
    public string ShortNote { get; set; }
    public string LongNote { get; set; }

    internal string Day { get { return new DateTime(End, DateTimeKind.Utc).ToLocalTime().ToString("yyyyMMdd"); } }
    internal double? ShortCost { get { return ShortBefore - ShortAfter; } }
    internal double? LongCost { get { return LongBefore - LongAfter; } }
    internal double Peak { get { return Math.Max(ShortCost ?? 0, LongCost ?? 0); } }
    internal string Elapsed { get { return string.Format("{0}分{1:00}秒", Duration / 60000, Duration / 1000 % 60); } }

    static string Difference(QuotaWindow first, QuotaWindow last, DateTimeOffset start, DateTimeOffset end)
    {
        if (first == null || last == null || !first.Reset.HasValue || !last.Reset.HasValue) return "数据不足";
        if (first.Reset <= start) return "起点已过期";
        if (first.Reset <= end || first.Reset != last.Reset) return "跨重置";
        return last.Remaining > first.Remaining ? "额度回升" : null;
    }

    static QuotaWindow Window(Snapshot sample, int minutes)
    {
        if (sample == null) return null;
        if (sample.Primary != null && sample.Primary.Minutes == minutes) return sample.Primary;
        return sample.Secondary != null && sample.Secondary.Minutes == minutes ? sample.Secondary : null;
    }

    internal void Measure(Snapshot before, Snapshot after, string reason)
    {
        var end = new DateTimeOffset(End, TimeSpan.Zero);
        var start = end.AddMilliseconds(-Duration);
        var shortStart = Window(before, 300);
        var shortEnd = Window(after, 300);
        var longStart = Window(before, 10080);
        var longEnd = Window(after, 10080);
        ShortNote = reason ?? Difference(shortStart, shortEnd, start, end);
        LongNote = reason ?? Difference(longStart, longEnd, start, end);
        ShortBefore = shortStart == null ? (double?)null : shortStart.Remaining;
        LongBefore = longStart == null ? (double?)null : longStart.Remaining;
        ShortAfter = ShortNote == null ? shortEnd.Remaining : (double?)null;
        LongAfter = LongNote == null ? longEnd.Remaining : (double?)null;
    }

    internal string Line(bool weekly, bool detail)
    {
        string name = weekly ? "7 天" : "5 小时";
        string note = weekly ? LongNote : ShortNote;
        if (note != null) return name + "  " + note;
        if (detail) return string.Format("{0}  {1:0.##}% → {2:0.##}%", name,
            weekly ? LongBefore : ShortBefore, weekly ? LongAfter : ShortAfter);
        double? cost = weekly ? LongCost : ShortCost;
        return name + (cost == 0 ? "  未检测到变化" : string.Format("  −{0:0.##} 个百分点", cost));
    }

    internal string Caption()
    {
        if (Peak >= 10) return "阿巴阿巴……";
        if (Peak >= 5) return "龙角都要冒烟啦！";
        if (Peak >= 3) return "这次有点费脑子呢";
        if (Peak > 0) return "又帮你搞定啦！";
        return ShortNote != null || LongNote != null ? "点一下看详情" : "哼哼，举手之劳～";
    }
}

sealed class CostHistory
{
    public string Day { get; set; }
    public int Count { get; set; }
    public long Duration { get; set; }
    public double ShortTotal { get; set; }
    public double LongTotal { get; set; }
    public int ShortCount { get; set; }
    public int LongCount { get; set; }
    public List<TurnCost> Recent { get; set; }

    public CostHistory() { Recent = new List<TurnCost>(); }

    internal void Add(TurnCost cost)
    {
        Recent.Insert(0, cost);
        if (Recent.Count > 10) Recent.RemoveAt(10);
        if (String.CompareOrdinal(cost.Day, Day) < 0) return;
        if (Day != cost.Day)
        {
            Day = cost.Day;
            Count = ShortCount = LongCount = 0;
            Duration = 0;
            ShortTotal = LongTotal = 0;
        }
        Count++;
        Duration += cost.Duration;
        if (cost.ShortCost.HasValue) { ShortTotal += cost.ShortCost.Value; ShortCount++; }
        if (cost.LongCost.HasValue) { LongTotal += cost.LongCost.Value; LongCount++; }
    }
}

sealed class TurnCompletionWatcher : IDisposable
{
    const int TailBytes = 256 * 1024;
    const int MetadataBytes = 128 * 1024;
    readonly object gate = new object();
    readonly FileSystemWatcher files;
    readonly System.Threading.Timer debounce;
    readonly HashSet<string> pending = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, TurnLogCursor> cursors = new Dictionary<string, TurnLogCursor>(StringComparer.OrdinalIgnoreCase);
    readonly Queue<string> notifiedOrder = new Queue<string>();
    readonly HashSet<string> notified = new HashSet<string>(StringComparer.Ordinal);
    readonly JavaScriptSerializer json = new JavaScriptSerializer();
    readonly DateTimeOffset enabledAt = DateTimeOffset.UtcNow;
    readonly long threshold;
    readonly Action<TimeSpan> completed;
    readonly Action<string, DateTimeOffset, Snapshot> Started;
    readonly Action<string> Aborted;
    readonly Action<string, DateTimeOffset, long, Snapshot> Finished;
    readonly QuotaReader parser;
    bool draining;
    bool disposed;

    sealed class TurnLogCursor
    {
        public long Offset;
        public bool? DesktopRoot;
        public Snapshot LastSample;
    }

    public TurnCompletionWatcher(string directory, int minimumSeconds, Action<TimeSpan> completed,
        Action<string, DateTimeOffset, Snapshot> started = null, Action<string> aborted = null,
        Action<string, DateTimeOffset, long, Snapshot> finished = null)
    {
        Started = started;
        Aborted = aborted;
        Finished = finished;
        parser = new QuotaReader(directory);
        threshold = minimumSeconds * 1000L;
        this.completed = completed;
        debounce = new System.Threading.Timer(ReadPending);
        try
        {
            files = new FileSystemWatcher(directory, "rollout-*.jsonl")
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
            };
            files.Changed += delegate(object _, FileSystemEventArgs args) { Enqueue(args.FullPath); };
            files.Created += delegate(object _, FileSystemEventArgs args) { Enqueue(args.FullPath); };
            files.Renamed += delegate(object _, RenamedEventArgs args) { Enqueue(args.FullPath); };
            files.EnableRaisingEvents = true;
        }
        catch
        {
            debounce.Dispose();
            if (files != null) files.Dispose();
            throw;
        }
    }

    void Enqueue(string path)
    {
        lock (gate)
        {
            if (disposed) return;
            pending.Add(path);
            if (draining) return;
            draining = true;
            debounce.Change(250, Timeout.Infinite);
        }
    }

    void ReadPending(object state)
    {
        string[] changes;
        lock (gate)
        {
            if (disposed) return;
            changes = pending.ToArray();
            pending.Clear();
        }
        try
        {
            foreach (string path in changes)
            {
                try { ReadChanges(path); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        finally
        {
            lock (gate)
            {
                if (!disposed && pending.Count > 0) debounce.Change(250, Timeout.Infinite);
                else draining = false;
            }
        }
    }

    void ReadChanges(string path)
    {
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            TurnLogCursor cursor;
            if (!cursors.TryGetValue(path, out cursor) || cursor.Offset > stream.Length)
            {
                if (cursors.Count >= 64) cursors.Clear();
                cursor = new TurnLogCursor { DesktopRoot = IsDesktopRoot(stream) };
                cursors[path] = cursor;
            }
            if (cursor.DesktopRoot != true)
            {
                if (!cursor.DesktopRoot.HasValue) cursors.Remove(path);
                return;
            }

            long start = Math.Max(cursor.Offset, stream.Length - TailBytes);
            bool partial = false;
            if (start > cursor.Offset)
            {
                stream.Position = start - 1;
                partial = stream.ReadByte() != '\n';
            }
            stream.Position = start;
            var buffer = new byte[(int)Math.Min(TailBytes, Math.Max(0, stream.Length - start))];
            int count = 0;
            while (count < buffer.Length)
            {
                int added = stream.Read(buffer, count, buffer.Length - count);
                if (added == 0) break;
                count += added;
            }
            if (count == 0) return;
            int end = Array.LastIndexOf(buffer, (byte)'\n', count - 1) + 1;
            if (end == 0) return;
            cursor.Offset = start + end;
            var events = new List<Action>();
            var aborted = new HashSet<string>(StringComparer.Ordinal);
            int first = partial ? Array.IndexOf(buffer, (byte)'\n', 0, end) + 1 : 0;
            using (var reader = new StringReader(Encoding.UTF8.GetString(buffer, first, end - first)))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (!line.Contains("\"event_msg\"")) continue;
                    if (line.Contains("\"token_count\"") && line.Contains("\"rate_limits\""))
                    {
                        cursor.LastSample = parser.Parse(line) ?? cursor.LastSample;
                        continue;
                    }
                    if (!line.Contains("\"task_complete\"") && !line.Contains("\"turn_aborted\"") &&
                        !line.Contains("\"task_started\"")) continue;
                    var row = ReadObject(line);
                    var payload = Get(row, "payload") as IDictionary<string, object>;
                    if (!Equals(Get(row, "type"), "event_msg")) continue;
                    string id = Get(payload, "turn_id") as string;
                    string root = Get(payload, "root_turn_id") as string;
                    if (string.IsNullOrEmpty(id) || (!string.IsNullOrEmpty(root) && root != id)) continue;
                    DateTimeOffset when;
                    long duration;
                    if (!DateTimeOffset.TryParse(Get(row, "timestamp") as string, CultureInfo.InvariantCulture,
                            DateTimeStyles.AssumeUniversal, out when) || when < enabledAt) continue;
                    if (Equals(Get(payload, "type"), "turn_aborted"))
                    {
                        aborted.Add(id);
                        if (Aborted != null) events.Add(() => Aborted(id));
                        continue;
                    }
                    if (Equals(Get(payload, "type"), "task_started"))
                    {
                        Snapshot prior = cursor.LastSample;
                        if (Started != null && !notified.Contains(id)) events.Add(() => Started(id, when, prior));
                        continue;
                    }
                    if (!Equals(Get(payload, "type"), "task_complete") ||
                        !long.TryParse(Convert.ToString(Get(payload, "duration_ms"), CultureInfo.InvariantCulture), out duration) ||
                        duration < threshold || duration > when.UtcTicks / TimeSpan.TicksPerMillisecond) continue;
                    Snapshot last = cursor.LastSample;
                    events.Add(delegate
                    {
                        if (aborted.Contains(id) || !notified.Add(id)) return;
                        notifiedOrder.Enqueue(id);
                        if (notifiedOrder.Count > 128) notified.Remove(notifiedOrder.Dequeue());
                        if (Finished != null) Finished(id, when, duration, last);
                        if (completed != null) completed(TimeSpan.FromMilliseconds(duration));
                    });
                }
            }
            foreach (Action deliver in events) deliver();
        }
    }

    bool? IsDesktopRoot(Stream stream)
    {
        int count = (int)Math.Min(stream.Length, MetadataBytes);
        var header = new byte[count];
        int read = stream.Read(header, 0, count);
        int end = Array.IndexOf(header, (byte)'\n', 0, read);
        if (end < 0) return count < MetadataBytes ? (bool?)null : false;
        var row = ReadObject(Encoding.UTF8.GetString(header, 0, end).TrimStart('\uFEFF'));
        var payload = Get(row, "payload") as IDictionary<string, object>;
        return Equals(Get(row, "type"), "session_meta") && Equals(Get(payload, "originator"), "Codex Desktop") &&
            Get(payload, "source") is string;
    }

    IDictionary<string, object> ReadObject(string line)
    {
        try { return json.DeserializeObject(line) as IDictionary<string, object>; }
        catch (ArgumentException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    static object Get(IDictionary<string, object> fields, string key)
    {
        object value;
        return fields != null && fields.TryGetValue(key, out value) ? value : null;
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
        }
        files.Dispose();
        debounce.Dispose();
    }
}

sealed class QuotaReader
{
    readonly string root;
    readonly JavaScriptSerializer json = new JavaScriptSerializer();
    readonly Dictionary<string, Tuple<long, DateTime, Snapshot>> cache =
        new Dictionary<string, Tuple<long, DateTime, Snapshot>>(StringComparer.OrdinalIgnoreCase);

    public QuotaReader(string home) { root = Path.Combine(home, "sessions"); }
    public string SessionDirectory { get { return root; } }

    public async Task<Snapshot> ReadLive()
    {
        string executable = FindCodex();
        if (executable == null) return null;
        var options = new ProcessStartInfo(executable, "app-server --listen stdio://")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8
        };
        try
        {
            using (Process process = Process.Start(options))
            {
                if (process == null) return null;
                process.ErrorDataReceived += delegate { };
                process.BeginErrorReadLine();
                try
                {
                    process.StandardInput.WriteLine("{\"id\":1,\"method\":\"initialize\",\"params\":{\"clientInfo\":{\"name\":\"codex_quota_widget\",\"version\":\"1.1.0\"}}}");
                    process.StandardInput.WriteLine("{\"method\":\"initialized\"}");
                    process.StandardInput.WriteLine("{\"id\":2,\"method\":\"account/rateLimits/read\"}");
                    Task timeout = Task.Delay(8000);
                    var decoder = new JavaScriptSerializer();
                    while (!timeout.IsCompleted)
                    {
                        Task<string> read = process.StandardOutput.ReadLineAsync();
                        if (await Task.WhenAny(read, timeout).ConfigureAwait(false) != read) return null;
                        string line = await read.ConfigureAwait(false);
                        if (line == null) return null;
                        IDictionary<string, object> message;
                        try { message = decoder.DeserializeObject(line) as IDictionary<string, object>; }
                        catch (ArgumentException) { continue; }
                        if (!Equals(Field(message, "id"), 2)) continue;
                        var result = Field(message, "result") as IDictionary<string, object>;
                        var buckets = Field(result, "rateLimitsByLimitId") as IDictionary<string, object>;
                        var limits = (Field(buckets, "codex") ?? Field(result, "rateLimits")) as IDictionary<string, object>;
                        return ParseLimits(limits, DateTimeOffset.UtcNow, true);
                    }
                    return null;
                }
                finally
                {
                    process.StandardInput.Close();
                    if (!process.WaitForExit(400))
                    {
                        try { process.Kill(); }
                        catch (InvalidOperationException) { }
                    }
                }
            }
        }
        catch (IOException) { return null; }
        catch (InvalidOperationException) { return null; }
        catch (System.ComponentModel.Win32Exception) { return null; }
    }

    static string FindCodex()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var desktopBin = new DirectoryInfo(Path.Combine(local, "OpenAI", "Codex", "bin"));
        try
        {
            if (desktopBin.Exists)
            {
                string binary = desktopBin.EnumerateDirectories().OrderByDescending(d => d.LastWriteTimeUtc)
                    .Select(d => Path.Combine(d.FullName, "codex.exe")).FirstOrDefault(File.Exists);
                if (binary != null) return binary;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        string path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (string folder in path.Split(Path.PathSeparator))
        {
            string directory = folder.Trim().Trim('"');
            if (directory.Length == 0) continue;
            string binary;
            try { binary = Path.Combine(directory, "codex.exe"); }
            catch (ArgumentException) { continue; }
            if (File.Exists(binary)) return binary;
        }
        return null;
    }

    public Snapshot Read()
    {
        var files = new List<FileInfo>();
        DateTime today = DateTime.Today;
        for (int i = 0; i < 9; i++)
        {
            string directory = Path.Combine(root, today.AddDays(-i).ToString(@"yyyy\\MM\\dd"));
            try { files.AddRange(new DirectoryInfo(directory).EnumerateFiles("rollout-*.jsonl")); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        Snapshot newest = null;
        var recent = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (FileInfo file in files.OrderByDescending(item => item.LastWriteTimeUtc).Take(30))
        {
            recent.Add(file.FullName);
            try
            {
                long length = file.Length;
                DateTime modified = file.LastWriteTimeUtc;
                Tuple<long, DateTime, Snapshot> saved;
                if (!cache.TryGetValue(file.FullName, out saved) || saved.Item1 != length || saved.Item2 != modified)
                {
                    Snapshot snapshot = ReadTail(file.FullName);
                    // Keep the last usable sample when a running log writes a long tool response.
                    if (snapshot == null && saved != null && length >= saved.Item1) snapshot = saved.Item3;
                    saved = Tuple.Create(length, modified, snapshot);
                    cache[file.FullName] = saved;
                }
                if (saved.Item3 != null && (newest == null || saved.Item3.Time > newest.Time)) newest = saved.Item3;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        foreach (string path in cache.Keys.Where(path => !recent.Contains(path)).ToArray()) cache.Remove(path);
        return newest;
    }

    Snapshot ReadTail(string path)
    {
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            // Log entries are newline-delimited. Read up to 2 MiB from newest to oldest.
            long offset = Math.Max(0, stream.Length - 2 * 1024 * 1024);
            stream.Seek(offset, SeekOrigin.Begin);
            using (var reader = new StreamReader(stream, System.Text.Encoding.UTF8))
            {
                if (offset > 0) reader.ReadLine();
                string[] lines = reader.ReadToEnd().Split('\n');
                for (int i = lines.Length - 1; i >= 0; i--)
                {
                    string line = lines[i];
                    if (!line.Contains("\"token_count\"") || !line.Contains("\"rate_limits\"")) continue;
                    Snapshot sample = Parse(line);
                    if (sample != null) return sample;
                }
            }
        }
        return null;
    }

    static object Field(IDictionary<string, object> data, string key)
    {
        object value;
        return data != null && data.TryGetValue(key, out value) ? value : null;
    }

    internal Snapshot Parse(string line)
    {
        try
        {
            var entry = json.DeserializeObject(line) as IDictionary<string, object>;
            if ((Field(entry, "type") as string) != "event_msg") return null;
            var payload = Field(entry, "payload") as IDictionary<string, object>;
            if ((Field(payload, "type") as string) != "token_count") return null;
            var limits = Field(payload, "rate_limits") as IDictionary<string, object>;
            if (limits == null) return null;
            string id = Field(limits, "limit_id") as string;
            if (!string.IsNullOrEmpty(id) && id != "codex") return null;

            DateTimeOffset time;
            if (!DateTimeOffset.TryParse(Field(entry, "timestamp") as string, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out time)) return null;
            return ParseLimits(limits, time, false);
        }
        catch (ArgumentException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    static Snapshot ParseLimits(IDictionary<string, object> limits, DateTimeOffset time, bool live)
    {
        QuotaWindow primary = ReadWindow(Field(limits, "primary"), live);
        QuotaWindow secondary = ReadWindow(Field(limits, "secondary"), live);
        if (primary == null && secondary == null) return null;
        return new Snapshot { Time = time, Primary = primary, Secondary = secondary, FromApi = live };
    }

    static QuotaWindow ReadWindow(object value, bool live)
    {
        var fields = value as IDictionary<string, object>;
        object percent = Field(fields, live ? "usedPercent" : "used_percent");
        double used;
        int minutes;
        if (!double.TryParse(Convert.ToString(percent, CultureInfo.InvariantCulture), NumberStyles.Float,
                CultureInfo.InvariantCulture, out used) || double.IsNaN(used) || double.IsInfinity(used) ||
            !int.TryParse(Convert.ToString(Field(fields, live ? "windowDurationMins" : "window_minutes")), out minutes) || minutes <= 0)
            return null;

        long seconds;
        DateTimeOffset? reset = null;
        if (long.TryParse(Convert.ToString(Field(fields, live ? "resetsAt" : "resets_at")), out seconds) && seconds > 0 && seconds <= 253402300799L)
            reset = new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(seconds);
        return new QuotaWindow(used, minutes, reset);
    }
}

sealed class WhaleAudio : IDisposable
{
    readonly MediaPlayer original;
    readonly byte[] fallbackWave;
    SoundPlayer fallback;
    double fallbackVolume = -1;
    bool ready;
    public bool OriginalReady { get { return ready; } }

    internal static string AudioDirectory(string prefix)
    {
        string local = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "whale-audio");
        if (File.Exists(Path.Combine(local, prefix + "1.mp3")) &&
            File.Exists(Path.Combine(local, prefix + "2.mp3"))) return local;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CodexQuotaWidget", "whale-audio");
    }

    public WhaleAudio(string mp3, string wav, string directory = null)
    {
        string path = Path.Combine(directory ?? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "whale-audio"), mp3);
        if (File.Exists(path))
        {
            original = new MediaPlayer();
            original.MediaOpened += delegate { ready = true; };
            original.MediaFailed += delegate { ready = false; };
            original.Open(new Uri(path));
        }
        using (Stream resource = Assembly.GetExecutingAssembly().GetManifestResourceStream(wav))
        {
            if (resource == null) return;
            using (var bytes = new MemoryStream())
            {
                resource.CopyTo(bytes);
                fallbackWave = bytes.ToArray();
            }
        }
    }

    public void Play(double volume, bool useOriginal)
    {
        if (volume <= 0) return;
        if (useOriginal && ready)
        {
            original.Volume = volume;
            original.Position = TimeSpan.Zero;
            original.Play();
        }
        else if (fallbackWave != null)
        {
            if (fallbackVolume != volume)
            {
                DisposeFallback();
                fallback = new SoundPlayer(new MemoryStream(ScaleWave(fallbackWave, volume), false));
                fallback.Load();
                fallbackVolume = volume;
            }
            fallback.Play();
        }
    }

    internal static byte[] ScaleWave(byte[] wave, double volume)
    {
        // The bundled clips are PCM16 WAVs with a 44-byte header.
        const int samples = 44;
        if (volume >= 1 || wave.Length < samples || BitConverter.ToInt32(wave, 16) != 16 ||
            BitConverter.ToUInt16(wave, 20) != 1 || BitConverter.ToUInt16(wave, 34) != 16 ||
            Encoding.ASCII.GetString(wave, 36, 4) != "data") return wave;
        int length = BitConverter.ToInt32(wave, 40);
        if (length < 0 || length > wave.Length - samples || length % 2 != 0) return wave;
        byte[] scaled = (byte[])wave.Clone();
        for (int i = samples; i < samples + length; i += 2)
        {
            int sample = (int)Math.Round(BitConverter.ToInt16(wave, i) * volume);
            scaled[i] = unchecked((byte)sample);
            scaled[i + 1] = unchecked((byte)(sample >> 8));
        }
        return scaled;
    }

    void DisposeFallback()
    {
        if (fallback == null) return;
        Stream stream = fallback.Stream;
        fallback.Dispose();
        stream.Dispose();
        fallback = null;
        fallbackVolume = -1;
    }

    public void Dispose()
    {
        if (original != null) original.Close();
        DisposeFallback();
    }
}

sealed class WidgetPreferences
{
    public int X { get; set; }
    public int Y { get; set; }
    public float Scale { get; set; }
    public bool Flipped { get; set; }
    public bool FreePlacement { get; set; }
    public bool DesktopPinned { get; set; }
    public bool Muted { get; set; }
    public int Sound { get; set; }
    public double? Volume { get; set; }
    public int HideAfter { get; set; }
    public bool ClickThroughPages { get; set; }
    public bool LowWarning { get; set; }
    public bool RelaxMode { get; set; }
    public bool QuotaShortcut { get; set; }
    public bool RecoveryWarning { get; set; }
    public int? LongReplySeconds { get; set; }
    public int? CostThreshold { get; set; }
    public bool? BanterBubble { get; set; }
    public int? ShortWarningPercent { get; set; }
    public int? LongWarningPercent { get; set; }
}

sealed class PressSpring
{
    double origin;
    double speed;
    double target;
    long started = -1000;

    public bool Moving(long now) { return now - started < 565; }

    public double Value(long now)
    {
        double current, velocity;
        Sample(now, out current, out velocity);
        return current;
    }

    public void Set(bool held, long now)
    {
        double goal = held ? 1 : 0;
        if (target == goal) return;
        Sample(now, out origin, out speed);
        target = goal;
        started = now;
    }

    void Sample(long now, out double current, out double velocity)
    {
        double t = Math.Max(0, now - started) / 1000.0;
        if (t >= 0.565)
        {
            current = target;
            velocity = 0;
            return;
        }
        double damping = target == 1 ? 22 : 13;
        double frequency = target == 1 ? 30 : 27;
        double a = origin - target;
        double b = (speed + damping * a) / frequency;
        double sin = Math.Sin(t * frequency);
        double cos = Math.Cos(t * frequency);
        double displacement = a * cos + b * sin;
        double fade = Math.Exp(-damping * t);
        current = target + fade * displacement;
        velocity = fade * (frequency * (-a * sin + b * cos) - damping * displacement);
    }
}

sealed class Widget : Form
{
    const int WidthPx = 262;
    const int BadgeHeight = 180;
    const int BubbleStayMs = 5000;
    const int ReleaseDelayMs = 72;
    const int MinSquashMs = 46;
    const int TurnMs = 245;
    const int QuotaHotKeyId = 1;
    const int HideHotKeyId = 2;
    const int BuiltInSound = 2;
    const uint CtrlAltNoRepeat = 0x0002 | 0x0001 | 0x4000;
    const float MinScale = 0.65f;
    const float MaxScale = 1.8f;
    static readonly RectangleF BubbleFrame = new RectangleF(5, 6, 190, 129);
    static readonly Color Ink = Color.FromArgb(54, 40, 83);
    static readonly Color Purple = Color.FromArgb(101, 75, 155);
    static readonly Color Muted = Color.FromArgb(104, 91, 126);
    static readonly Color Paper = Color.FromArgb(253, 250, 255);
    static readonly string[][] Quips =
    {
        new[] { "（・ω・）|额度还挺足。|先说好，别一次把活全塞给我。", "（￣▽￣）|我只是打个盹。|代码还是会看的。", "（・∀・）|你负责点点点，|我负责弹弹弹。" },
        new[] { "（・_・;）|额度开始见底啦。|重要的先做。", "（¬_¬）|这点额度，|得挑个值得的活。", "（´･ω･｀）|先存个档吧。|等下别靠记忆补。" },
        new[] { "（×_×）|阿巴……|等重置再喊我。", "（＿ ＿）|电量归零。|我先趴一会儿。", "（；_；）|额度用完啦。|点我解压倒是还行。" }
    };
    static readonly string[][] StickerGroups =
    {
        new[] { "sticker-stop.png" },
        new[] { "sticker-low.png", "sticker-dazed.png" },
        new[] { "sticker-empty.png", "sticker-closed.png", "sticker-dazed.png" }
    };

    readonly QuotaReader source;
    readonly bool desktop;
    readonly Bitmap character;
    Bitmap exhaustedCharacter;
    bool triedExhausted;
    bool lastExhausted;
    TurnCompletionWatcher turnWatcher;
    int longReplySeconds = 120;
    string taskBubble;
    int costThreshold;
    TurnCost shownCost;
    CostHistory history = new CostHistory();
    readonly Dictionary<string, Snapshot> activeTurns = new Dictionary<string, Snapshot>();
    readonly HashSet<string> overlaps = new HashSet<string>();
    TurnCost pendingCost;
    Snapshot pendingStart;
    readonly string historyPath;
    bool floatingTask;
    bool topmostLayer;
    readonly Stopwatch motion = Stopwatch.StartNew();
    readonly PressSpring spring = new PressSpring();
    readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer { Interval = 300 };
    readonly ContextMenuStrip actions = new ContextMenuStrip();
    readonly RecoveryTracker recovery = new RecoveryTracker();
    readonly Random quipRandom = new Random();
    readonly Dictionary<string, Bitmap> stickers = new Dictionary<string, Bitmap>();
    readonly WhaleAudio[] pressSounds;
    readonly WhaleAudio[] releaseSounds;
    Snapshot snapshot;
    Snapshot latestOfficial;
    bool reading;
    bool readingLive;
    bool drawn;
    bool pressed;
    bool dragging;
    bool bubbleOpen;
    bool detailPage;
    bool banterBubble = true;
    string quip;
    string lastQuip;
    string quipSticker;
    string lastQuipSticker;
    long tapSeries;
    long tapStickerUntil;
    int tapCount;
    bool lastTapSticker;
    int bubbleLift;
    bool muted;
    bool flipped;
    bool freePlacement;
    bool desktopPinned;
    bool clickThroughPages;
    bool lowWarning;
    bool relaxMode;
    bool quotaShortcut;
    bool hotKeyRegistered;
    bool hotKeyAttempted;
    bool hideKeyRegistered;
    bool hideKeyAttempted;
    bool manuallyHidden;
    bool recoveryWarning;
    string pendingRecovery;
    string recoveryBubble;
    NotifyIcon hiddenIcon;
    ContextMenuStrip hiddenActions;
    ToolStripMenuItem shortcutItem;
    ToolStripMenuItem hideItem;
    int shortWarningPercent = 10;
    int longWarningPercent = 10;
    HashSet<int> previousWarning;
    int bubbleStay = BubbleStayMs;
    int soundSet;
    int gestureSound = BuiltInSound;
    double volume = 0.7;
    bool playRelease;
    long lastPressSound = -1000;
    long pressedAt;
    long startReleaseAt = long.MaxValue;
    long bubbleAt = -1000;
    long closeAt = long.MaxValue;
    long releaseSoundAt = long.MaxValue;
    DateTime nextRead = DateTime.MinValue;
    DateTime lastLiveRead = DateTime.MinValue;
    DateTime nextPaint = DateTime.MinValue;
    IntPtr host;
    int hostPid;
    long hostDeadline = 90000;
    long nextHostSearch;
    Rectangle placed;
    Point pointerOrigin;
    Point lastDragPoint;
    long lastDragAt;
    PointF dragVelocity;
    Point offsetOrigin;
    Point offset;
    Point slideFrom;
    long slideAt = -1000;
    int slideMs;
    float slideMomentum;
    float turnFrom;
    long turnAt = -1000;
    long lastDrawAt = -1000;
    bool lastFrameMoving;
    Point homePosition;
    Rectangle usableArea;
    float zoom = 1;
    float userScale = 1;
    float dpiScale = 1;
    float zoomLimit;
    long saveAt = long.MaxValue;
    readonly string preferencePath;

    public Widget(QuotaReader source, bool desktop, string preferences = null)
    {
        this.source = source;
        this.desktop = desktop;
        preferencePath = preferences ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CodexQuotaWidget", "preferences.json");
        historyPath = Path.Combine(Path.GetDirectoryName(preferencePath), "turn-costs.json");
        ReadPreferences();
        if (!desktop) LoadHistory();
        character = LoadSprite("character.png");
        Text = "Codex 额度挂件";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        Cursor = Cursors.Hand;
        string duck = WhaleAudio.AudioDirectory("Ya");
        string alternate = WhaleAudio.AudioDirectory("D");
        pressSounds = new[] { new WhaleAudio("Ya1.mp3", "press.wav", duck), new WhaleAudio("D1.mp3", "press.wav", alternate) };
        releaseSounds = new[] { new WhaleAudio("Ya2.mp3", "release.wav", duck), new WhaleAudio("D2.mp3", "release.wav", alternate) };
        actions.Items.Add("查看额度", null, delegate { ShowQuotaNow(); });
        actions.Items.Add("刷新额度", null, delegate { ShowQuotaNow(); RefreshQuota(); RefreshLiveQuota(); });
        var copy = new ToolStripMenuItem("复制额度摘要");
        copy.Click += delegate { CopyQuotaSummary(copy); };
        actions.Items.Add(copy);
        var stats = new ToolStripMenuItem("消耗统计");
        stats.DropDownItems.Add("今日统计");
        stats.DropDownOpening += delegate { PopulateStats(stats); };
        actions.Items.Add(stats);
        actions.Opening += delegate { copy.Enabled = snapshot != null; };
        var relax = new ToolStripMenuItem("解压模式") { CheckOnClick = true, Checked = relaxMode };
        relax.CheckedChanged += delegate
        {
            relaxMode = relax.Checked;
            if (relaxMode && bubbleOpen) CloseBubble(motion.ElapsedMilliseconds);
            ScheduleSave();
            UpdateWidget();
        };
        actions.Items.Add(relax);
        var placement = new ToolStripMenuItem("位置与大小");
        shortcutItem = new ToolStripMenuItem("快捷查看  Ctrl+Alt+Q")
        { CheckOnClick = true, Checked = quotaShortcut, Enabled = !desktop };
        shortcutItem.CheckedChanged += delegate
        {
            quotaShortcut = shortcutItem.Checked;
            if (!quotaShortcut) UpdateQuotaHotKey(false);
            ScheduleSave();
            UpdateWidget();
        };
        var pin = new ToolStripMenuItem("桌面常驻") { CheckOnClick = true, Checked = desktopPinned, Enabled = !desktop };
        pin.CheckedChanged += delegate
        {
            desktopPinned = pin.Checked;
            FreezeSlide();
            ScheduleSave();
            UpdateWidget();
        };
        actions.Items.Add(pin);
        hideItem = new ToolStripMenuItem("隐藏挂件  Ctrl+Alt+W");
        hideItem.Click += delegate { ToggleManualHide(); };
        actions.Items.Add(hideItem);
        var audio = new ToolStripMenuItem("声音");
        var muteOption = new ToolStripMenuItem("静音") { CheckOnClick = true, Checked = muted };
        var sounds = new ToolStripMenuItem("按压音效");
        muteOption.CheckedChanged += delegate
        {
            muted = muteOption.Checked;
            audio.Text = muted ? "声音（静音中）" : "声音";
            UpdateSoundChoices(sounds);
            ScheduleSave();
            if (!muted) Play(pressSounds, ActiveSoundSet());
        };
        audio.Text = muted ? "声音（静音中）" : "声音";
        audio.DropDownItems.Add(muteOption);
        string[] names = { "小黄鸭原声 · MeteorNOX", "音效 1 原声 · MeteorNOX", "内置提示音" };
        for (int i = 0; i < names.Length; i++)
        {
            int selected = i;
            var choice = new ToolStripMenuItem(names[selected]);
            choice.Click += delegate
            {
                soundSet = selected;
                UpdateSoundChoices(sounds);
                ScheduleSave();
                Play(pressSounds, ActiveSoundSet());
            };
            sounds.DropDownItems.Add(choice);
        }
        UpdateSoundChoices(sounds);
        sounds.DropDownOpening += delegate { UpdateSoundChoices(sounds); };
        actions.Opening += delegate { UpdateSoundChoices(sounds); };
        audio.DropDownItems.Add(sounds);
        var levels = new ToolStripMenuItem("音量");
        foreach (int level in new[] { 30, 50, 70, 100 })
        {
            var choice = new ToolStripMenuItem(level + "%") { Checked = (int)Math.Round(volume * 100) == level, Tag = level };
            choice.Click += delegate
            {
                volume = (int)choice.Tag / 100.0;
                foreach (ToolStripMenuItem item in levels.DropDownItems) item.Checked = item == choice;
                ScheduleSave();
                Play(pressSounds, ActiveSoundSet());
            };
            levels.DropDownItems.Add(choice);
        }
        audio.DropDownItems.Add(levels);
        actions.Items.Add(audio);
        var snap = new ToolStripMenuItem("松手时贴边") { CheckOnClick = true, Checked = !freePlacement };
        snap.CheckedChanged += delegate { freePlacement = !snap.Checked; ScheduleSave(); };
        placement.DropDownItems.Add(snap);
        var bubbles = new ToolStripMenuItem("气泡");
        var advance = new ToolStripMenuItem("点龙娘也翻页") { CheckOnClick = true, Checked = clickThroughPages };
        advance.CheckedChanged += delegate { clickThroughPages = advance.Checked; ScheduleSave(); };
        bubbles.DropDownItems.Add(advance);
        var banter = new ToolStripMenuItem("吐槽气泡") { CheckOnClick = true, Checked = banterBubble };
        banter.CheckedChanged += delegate
        {
            banterBubble = banter.Checked;
            drawn = false;
            if (!banterBubble && quip != null) { quip = null; quipSticker = null; drawn = false; }
            ScheduleSave();
        };
        bubbles.DropDownItems.Add(banter);
        var notifications = new ToolStripMenuItem("提醒");
        var alerts = new ToolStripMenuItem("低额度预警");
        var alert = new ToolStripMenuItem("开启预警") { CheckOnClick = true, Checked = lowWarning };
        alert.CheckedChanged += delegate { lowWarning = alert.Checked; ScheduleSave(); };
        alerts.DropDownItems.Add(alert);
        alerts.DropDownItems.Add(WarningMenu("5 小时窗口", true));
        alerts.DropDownItems.Add(WarningMenu("7 天窗口", false));
        notifications.DropDownItems.Add(alerts);
        var restored = new ToolStripMenuItem("额度恢复时气泡提醒") { CheckOnClick = true, Checked = recoveryWarning };
        restored.CheckedChanged += delegate
        {
            recoveryWarning = restored.Checked;
            recovery.Clear();
            pendingRecovery = null;
            if (recoveryWarning) recovery.Observe(latestOfficial, WarningLine);
            else if (bubbleOpen && recoveryBubble != null) CloseBubble(motion.ElapsedMilliseconds);
            ScheduleSave();
        };
        notifications.DropDownItems.Add(restored);
        var costs = new ToolStripMenuItem("单次消耗气泡");
        foreach (int limit in new[] { 0, 1, 3, 5, 10, -1 })
        {
            var choice = new ToolStripMenuItem(limit < 0 ? "关闭" : limit == 0 ? "每次完成" : "任一周期 ≥ " + limit + " 个百分点")
                { Checked = limit == costThreshold };
            choice.Click += delegate
            {
                costThreshold = limit;
                foreach (ToolStripMenuItem item in costs.DropDownItems) item.Checked = item == choice;
                ScheduleSave();
            };
            costs.DropDownItems.Add(choice);
        }
        notifications.DropDownItems.Add(costs);
        var replies = new ToolStripMenuItem("长回复结束气泡");
        foreach (int seconds in new[] { 0, 60, 120, 300 })
        {
            var choice = new ToolStripMenuItem(seconds == 0 ? "关闭" : (seconds / 60) + " 分钟以上")
            { Checked = longReplySeconds == seconds, Tag = seconds };
            choice.Click += delegate
            {
                longReplySeconds = (int)choice.Tag;
                foreach (ToolStripMenuItem item in replies.DropDownItems) item.Checked = item == choice;
                ScheduleSave();
            };
            replies.DropDownItems.Add(choice);
        }
        notifications.DropDownItems.Add(replies);
        actions.Items.Add(notifications);
        var timing = new ToolStripMenuItem("气泡停留");
        foreach (int ms in new[] { 5000, 10000, 0 })
        {
            var duration = new ToolStripMenuItem(ms == 0 ? "手动关闭" : (ms / 1000) + " 秒")
            { Checked = bubbleStay == ms, Tag = ms };
            duration.Click += delegate
            {
                bubbleStay = (int)duration.Tag;
                foreach (ToolStripMenuItem item in timing.DropDownItems) item.Checked = item == duration;
                if (bubbleOpen) SetBubbleTimeout(motion.ElapsedMilliseconds);
                ScheduleSave();
            };
            timing.DropDownItems.Add(duration);
        }
        bubbles.DropDownItems.Add(timing);
        bubbles.DropDownItems.Add(shortcutItem);
        actions.Items.Add(bubbles);
        placement.DropDownItems.Add("恢复原始大小", null, delegate
        {
            userScale = 1;
            ScheduleSave();
            drawn = false;
            UpdateWidget();
        });
        placement.DropDownItems.Add("回到右下角", null, delegate
        {
            long now = motion.ElapsedMilliseconds;
            SlideTo(Point.Empty, now);
            TurnTo(false, now);
            ScheduleSave();
            drawn = false;
            UpdateWidget();
        });
        actions.Items.Add(placement);
        actions.Items.Add(new ToolStripSeparator());
        actions.Items.Add("退出", null, delegate { Close(); });
        FormClosing += delegate
        {
            if (pendingCost != null) FinishPending(null);
            UpdateQuotaHotKey(false);
            UpdateHideHotKey(false);
            if (saveAt != long.MaxValue) SavePreferences();
        };
        tick.Tick += delegate { UpdateWidget(); };
        MouseDown += PressWidget;
        MouseMove += DragWidget;
        MouseUp += ClickWidget;
        MouseCaptureChanged += delegate
        {
            if (pressed && !Capture)
            {
                pressed = false;
                dragging = false;
                startReleaseAt = long.MaxValue;
                spring.Set(false, motion.ElapsedMilliseconds);
                Cursor = Cursors.Hand;
                drawn = false;
            }
        };
        Disposed += delegate
        {
            tick.Dispose();
            actions.Dispose();
            if (turnWatcher != null) turnWatcher.Dispose();
            if (exhaustedCharacter != null) exhaustedCharacter.Dispose();
            foreach (Bitmap sticker in stickers.Values) if (sticker != null) sticker.Dispose();
            ReleaseHiddenIcon();
            foreach (WhaleAudio sound in pressSounds.Concat(releaseSounds)) sound.Dispose();
            if (character != null) character.Dispose();
        };
    }

    void ReadPreferences()
    {
        if (desktop) return;
        try
        {
            if (!File.Exists(preferencePath)) return;
            var settings = new JavaScriptSerializer().Deserialize<WidgetPreferences>(File.ReadAllText(preferencePath));
            if (settings == null) return;
            offset = new Point(settings.X, settings.Y);
            if (settings.Scale >= MinScale && settings.Scale <= MaxScale) userScale = settings.Scale;
            flipped = settings.Flipped;
            freePlacement = settings.FreePlacement;
            desktopPinned = settings.DesktopPinned;
            clickThroughPages = settings.ClickThroughPages;
            lowWarning = settings.LowWarning;
            relaxMode = settings.RelaxMode;
            quotaShortcut = settings.QuotaShortcut;
            recoveryWarning = settings.RecoveryWarning;
            int limit = settings.CostThreshold.GetValueOrDefault();
            if (new[] { -1, 0, 1, 3, 5, 10 }.Contains(limit)) costThreshold = limit;
            banterBubble = settings.BanterBubble.GetValueOrDefault(true);
            shortWarningPercent = ValidWarning(settings.ShortWarningPercent);
            longWarningPercent = ValidWarning(settings.LongWarningPercent);
            if (settings.LongReplySeconds.HasValue && new[] { 0, 60, 120, 300 }.Contains(settings.LongReplySeconds.Value))
                longReplySeconds = settings.LongReplySeconds.Value;
            muted = settings.Muted;
            soundSet = settings.Sound >= 0 && settings.Sound <= BuiltInSound ? settings.Sound : 0;
            if (settings.Volume > 0 && settings.Volume <= 1) volume = settings.Volume.Value;
            if (settings.HideAfter == 0 || settings.HideAfter == 5000 || settings.HideAfter == 10000)
                bubbleStay = settings.HideAfter;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
    }

    void ScheduleSave()
    {
        if (!desktop) saveAt = motion.ElapsedMilliseconds + 350;
    }

    void SavePreferences()
    {
        saveAt = long.MaxValue;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(preferencePath));
            var settings = new WidgetPreferences
            {
                X = offset.X, Y = offset.Y, Scale = userScale, Flipped = flipped,
                FreePlacement = freePlacement, Muted = muted, Sound = soundSet, Volume = volume, HideAfter = bubbleStay,
                DesktopPinned = desktopPinned,
                CostThreshold = costThreshold,
                ClickThroughPages = clickThroughPages, LowWarning = lowWarning, RelaxMode = relaxMode,
                QuotaShortcut = quotaShortcut, RecoveryWarning = recoveryWarning, LongReplySeconds = longReplySeconds,
                BanterBubble = banterBubble, ShortWarningPercent = shortWarningPercent, LongWarningPercent = longWarningPercent
            };
            File.WriteAllText(preferencePath, new JavaScriptSerializer().Serialize(settings));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams parameters = base.CreateParams;
            parameters.ExStyle |= 0x00000080 | 0x00080000 | 0x08000000;
            return parameters;
        }
    }

    protected override void WndProc(ref Message message)
    {
        const int HotKeyMessage = 0x0312;
        if (message.Msg == HotKeyMessage && message.WParam.ToInt64() == HideHotKeyId && hideKeyRegistered)
        {
            if (desktopPinned || (host != IntPtr.Zero && Native.GetForegroundWindow() == host)) ToggleManualHide();
            return;
        }
        if (message.Msg == HotKeyMessage && message.WParam.ToInt64() == QuotaHotKeyId && hotKeyRegistered)
        {
            if (!pressed && Visible && host != IntPtr.Zero && Native.GetForegroundWindow() == host)
            {
                if (bubbleOpen) { CloseBubble(motion.ElapsedMilliseconds); UpdateWidget(); }
                else ShowQuotaNow();
            }
            return;
        }
        const int WheelMessage = 0x020A;
        if (message.Msg == WheelMessage && Visible && !pressed && !actions.Visible)
        {
            long coords = message.LParam.ToInt64();
            var cursor = new Point(unchecked((short)coords), unchecked((short)(coords >> 16)));
            int delta = unchecked((short)(message.WParam.ToInt64() >> 16));
            if (ZoomCharacter(cursor, delta))
            {
                message.Result = IntPtr.Zero;
                return;
            }
        }
        base.WndProc(ref message);
    }

    public void Start()
    {
        IntPtr handle = Handle;
        if (!desktop)
        {
            host = Native.FindCodexMainWindow();
            hostPid = Native.ProcessId(host);
        }
        UpdateTurnWatcher();
        tick.Start();
        UpdateWidget();
    }

    void UpdateTurnWatcher()
    {
        if (turnWatcher != null)
        {
            turnWatcher.Dispose();
            turnWatcher = null;
        }
        activeTurns.Clear();
        overlaps.Clear();
        if (desktop || manuallyHidden || !Directory.Exists(source.SessionDirectory)) return;
        TurnCompletionWatcher current = null;
        try
        {
            Action<Action> post = action =>
            {
                try { BeginInvoke((Action)(() =>
                {
                    if (turnWatcher == current && !manuallyHidden && !IsDisposed) action();
                })); }
                catch (InvalidOperationException) { }
            };
            current = new TurnCompletionWatcher(source.SessionDirectory, 0, null,
                (id, time, sample) => post(() => BeginTurn(id, time, sample)),
                id => post(() => { activeTurns.Remove(id); overlaps.Remove(id); }),
                (id, time, duration, sample) => post(() => EndTurn(id, time, duration, sample)));
            turnWatcher = current;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }

    void LoadHistory()
    {
        try
        {
            if (!File.Exists(historyPath)) return;
            var data = new JavaScriptSerializer().Deserialize<CostHistory>(File.ReadAllText(historyPath));
            if (data != null && data.Recent != null && data.Recent.All(c => c != null &&
                c.End > 0 && c.End <= DateTime.MaxValue.Ticks)) history = data;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
    }

    void SaveCost(TurnCost cost)
    {
        history.Add(cost);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(historyPath));
            string temp = historyPath + ".tmp";
            File.WriteAllText(temp, new JavaScriptSerializer().Serialize(history));
            if (File.Exists(historyPath)) File.Replace(temp, historyPath, null);
            else File.Move(temp, historyPath);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    void PopulateStats(ToolStripMenuItem stats)
    {
        foreach (var old in stats.DropDownItems.Cast<ToolStripItem>().ToArray()) old.Dispose();
        CostHistory today = history.Day == DateTime.Now.ToString("yyyyMMdd") ? history : new CostHistory();
        stats.DropDownItems.Add(string.Format("今日 {0} 次 · 累计 {1} 分 {2} 秒", today.Count,
            today.Duration / 60000, today.Duration / 1000 % 60));
        stats.DropDownItems.Add(today.ShortCount == 0 ? "5 小时  暂无可估数据" :
            string.Format("5 小时  {0:0.##} 个百分点（{1} 次可估）", today.ShortTotal, today.ShortCount));
        stats.DropDownItems.Add(today.LongCount == 0 ? "7 天  暂无可估数据" :
            string.Format("7 天  {0:0.##} 个百分点（{1} 次可估）", today.LongTotal, today.LongCount));
        stats.DropDownItems.Add(new ToolStripSeparator());
        if (pendingCost != null) stats.DropDownItems.Add("最近一次 · 等待同步");
        if (history.Recent.Count == 0) stats.DropDownItems.Add("暂无已统计的回复");
        foreach (var cost in history.Recent)
        {
            string time = new DateTime(cost.End, DateTimeKind.Utc).ToLocalTime().ToString("MM-dd HH:mm:ss");
            var item = new ToolStripMenuItem(time + "  ·  " + cost.Elapsed);
            item.DropDownItems.Add(cost.Line(false, true));
            item.DropDownItems.Add(cost.Line(true, true));
            item.Click += delegate { ShowCost(cost, true); };
            stats.DropDownItems.Add(item);
        }
    }

    void BeginTurn(string id, DateTimeOffset start, Snapshot prior)
    {
        if (activeTurns.ContainsKey(id)) return;
        if (pendingCost != null)
        {
            bool usable = prior != null && prior.Time.UtcTicks >= pendingCost.End && prior.Time <= start &&
                prior.Time.UtcTicks - pendingCost.End <= TimeSpan.FromSeconds(90).Ticks;
            FinishPending(usable ? prior : null);
        }
        if (activeTurns.Count > 0)
        {
            overlaps.UnionWith(activeTurns.Keys);
            overlaps.Add(id);
        }
        activeTurns[id] = new[] { prior, snapshot, latestOfficial }
            .Where(s => s != null && s.Time <= start && start - s.Time <= TimeSpan.FromSeconds(90))
            .OrderByDescending(s => s.Time).FirstOrDefault();
    }

    void EndTurn(string id, DateTimeOffset end, long duration, Snapshot after)
    {
        Snapshot before;
        activeTurns.TryGetValue(id, out before);
        activeTurns.Remove(id);
        bool parallel = overlaps.Remove(id) || activeTurns.Count > 0;
        if (pendingCost != null) FinishPending(null);
        var cost = new TurnCost { End = end.UtcTicks, Duration = duration };
        string reason = parallel ? "并行任务" : before == null ? "缺少起点" : null;
        if (reason == null && (after == null || after.Time <= before.Time ||
            after.Time < end.AddMilliseconds(-duration) || end - after.Time > TimeSpan.FromSeconds(10)))
        {
            pendingCost = cost;
            pendingStart = before;
            cost.Measure(before, null, "等待同步");
        }
        else
        {
            cost.Measure(before, after, reason);
            SaveCost(cost);
        }
        if (costThreshold >= 0 && cost.Peak >= costThreshold) ShowCost(cost, false);
        else if (longReplySeconds > 0 && duration >= longReplySeconds * 1000L)
            ShowTaskComplete(TimeSpan.FromMilliseconds(duration));
    }

    void FinishPending(Snapshot sample)
    {
        TurnCost cost = pendingCost;
        pendingCost = null;
        cost.Measure(pendingStart, sample, sample == null ? "数据不足" : null);
        pendingStart = null;
        SaveCost(cost);
        if (IsDisposed || Disposing || manuallyHidden || sample == null) return;
        if (costThreshold > 0 && cost.Peak >= costThreshold) ShowCost(cost, false);
        else if (shownCost == cost && bubbleOpen) drawn = false;
    }

    void ShowCost(TurnCost cost, bool detail)
    {
        long now = motion.ElapsedMilliseconds;
        OpenBubble(now);
        shownCost = cost;
        detailPage = detail;
        taskBubble = cost.Elapsed;
        closeAt = now + 5000;
        drawn = false;
        UpdateWidget();
    }

    void ShowTaskComplete(TimeSpan duration)
    {
        long now = motion.ElapsedMilliseconds;
        OpenBubble(now);
        taskBubble = string.Format("用时 {0} 分 {1:00} 秒", (int)duration.TotalMinutes, duration.Seconds);
        closeAt = now + 6500;
        drawn = false;
        UpdateWidget();
    }

    void UpdateWidget()
    {
        long now = motion.ElapsedMilliseconds;
        if (pendingCost != null && DateTime.UtcNow.Ticks - pendingCost.End > TimeSpan.FromSeconds(90).Ticks)
        {
            FinishPending(null);
            drawn = false;
        }
        if (now >= saveAt) SavePreferences();
        if (now >= startReleaseAt)
        {
            spring.Set(false, startReleaseAt);
            startReleaseAt = long.MaxValue;
        }
        if (now >= releaseSoundAt)
        {
            releaseSoundAt = long.MaxValue;
            Play(releaseSounds, gestureSound);
        }
        if (now >= closeAt) CloseBubble(now);
        bool animated = spring.Moving(now) || now - turnAt < TurnMs || now - bubbleAt < 650;
        bool sliding = now - slideAt < slideMs;
        tick.Interval = animated || sliding || pressed || releaseSoundAt != long.MaxValue ? 10 : 250;

        IntPtr foreground = Native.GetForegroundWindow();
        IntPtr foregroundAnchor = desktop || actions.Visible || foreground == Handle
            ? host : Native.ResolveCodexAnchor(foreground, host, hostPid);
        if (foregroundAnchor != IntPtr.Zero && foregroundAnchor != host)
        {
            host = foregroundAnchor;
            hostPid = Native.ProcessId(host);
        }
        if (host != IntPtr.Zero && Native.ProcessId(host) != hostPid) { host = IntPtr.Zero; hostPid = 0; }
        if (!desktop)
        {
            if (host == IntPtr.Zero && now >= nextHostSearch)
            {
                host = Native.FindCodexMainWindow();
                hostPid = Native.ProcessId(host);
                nextHostSearch = now + 1000;
            }
            if (host != IntPtr.Zero) hostDeadline = now + 3000;
            else if (now >= hostDeadline)
            {
                Close();
                return;
            }
            else if (!bubbleOpen && !desktopPinned) tick.Interval = 1000;
        }
        bool activeHost = !desktop && host != IntPtr.Zero && foreground == host;
        bool onDesktop = desktop || desktopPinned;
        UpdateQuotaHotKey(quotaShortcut && !manuallyHidden && activeHost);
        UpdateHideHotKey(activeHost || desktopPinned);
        if (manuallyHidden)
        {
            if (Visible) Hide();
            drawn = false;
            return;
        }

        Rectangle area;
        uint dpi;
        floatingTask = !onDesktop && foregroundAnchor == IntPtr.Zero && taskBubble != null && bubbleOpen;
        bool topmost = onDesktop || floatingTask;
        if (topmost)
        {
            IntPtr reference = onDesktop
                ? (placed.IsEmpty && host != IntPtr.Zero && !desktop ? host : Handle)
                : foreground;
            area = Screen.FromHandle(reference).WorkingArea;
            dpi = Native.GetDpiForWindow(reference);
        }
        else
        {
            if (host == IntPtr.Zero || !Native.TryGetBounds(host, out area))
            {
                if (Visible) Hide();
                drawn = false;
                return;
            }
            area = Rectangle.Intersect(area, Screen.FromHandle(host).WorkingArea);
            dpi = Native.GetDpiForWindow(host);
        }

        dpiScale = Math.Max(1, dpi / 96f);
        zoomLimit = Math.Min((area.Width - 20f) / WidthPx, (area.Height - 24f) / BadgeHeight);
        zoom = Math.Min(dpiScale * userScale, zoomLimit);
        if (zoom < 0.55f)
        {
            if (Visible) Hide();
            drawn = false;
            return;
        }
        usableArea = area;
        if (pendingRecovery != null && (taskBubble == null || !bubbleOpen))
        {
            OpenBubble(now);
            recoveryBubble = pendingRecovery;
            pendingRecovery = null;
            if (!muted) SystemSounds.Asterisk.Play();
            drawn = false;
        }
        if (desktop || (foregroundAnchor != IntPtr.Zero && !actions.Visible && foreground != Handle))
        {
            if (DateTime.UtcNow >= nextRead) RefreshQuota();
            RefreshLiveQuota();
        }
        int w = (int)(WidthPx * zoom);
        int h = (int)(BadgeHeight * zoom);
        homePosition = new Point(area.Right - w, area.Bottom - h);
        Point visualOffset = floatingTask ? Point.Empty : OffsetAt(now);
        var box = new Rectangle(
            Math.Max(area.Left, Math.Min(area.Right - w, homePosition.X + visualOffset.X)),
            Math.Max(area.Top, Math.Min(area.Bottom - h, homePosition.Y + visualOffset.Y)), w, h);
        bool exhausted = IsExhausted(snapshot, DateTimeOffset.Now);
        bool tapSticker = banterBubble && !floatingTask && now < tapStickerUntil;
        int lift = Math.Min(box.Top - area.Top, DesiredLift(snapshot, zoom, tapSticker));
        if (!bubbleOpen && now - bubbleAt < 400) lift = Math.Min(box.Top - area.Top, bubbleLift);
        bool redraw = lift != bubbleLift || !drawn || box.Size != placed.Size || animated != lastFrameMoving || lastExhausted != exhausted ||
            tapSticker != lastTapSticker ||
            topmostLayer != topmost ||
            (animated && now - lastDrawAt >= 14) || (bubbleOpen && DateTime.UtcNow >= nextPaint);
        if (redraw)
        {
            if (!Visible) Show();
            using (Bitmap rendered = Render(snapshot, zoom, spring.Value(now), now - bubbleAt,
                bubbleOpen, detailPage, floatingTask ? 0 : TurnAt(now), recoveryBubble, taskBubble, quip,
                quipSticker, tapSticker, lift))
                Native.DrawLayer(Handle, new Point(box.Left, box.Top - lift), rendered);
            bubbleLift = lift;
            drawn = true;
            lastFrameMoving = animated;
            lastExhausted = exhausted;
            lastTapSticker = tapSticker;
            lastDrawAt = now;
            placed = box;
            nextPaint = DateTime.UtcNow.AddSeconds(1);
        }
        else if (box.Location != placed.Location)
        {
            Native.MoveLayer(Handle, new Point(box.Left, box.Top - bubbleLift));
            placed = box;
        }
        if (topmostLayer != topmost)
        {
            Native.SetTopmost(Handle, topmost);
            topmostLayer = topmost;
        }
        if (!topmost && host != IntPtr.Zero) Native.PlaceAboveHost(Handle, host);
    }

    void UpdateQuotaHotKey(bool enabled)
    {
        if (!enabled)
        {
            if (hotKeyRegistered) Native.UnregisterHotKey(Handle, QuotaHotKeyId);
            hotKeyRegistered = false;
            hotKeyAttempted = false;
            return;
        }
        if (hotKeyAttempted) return;
        hotKeyAttempted = true;
        hotKeyRegistered = Native.RegisterHotKey(Handle, QuotaHotKeyId, CtrlAltNoRepeat, 0x51);
        shortcutItem.Text = hotKeyRegistered ? "快捷查看  Ctrl+Alt+Q" : "快捷查看  Ctrl+Alt+Q（暂不可用）";
    }

    void UpdateHideHotKey(bool enabled)
    {
        if (!enabled)
        {
            if (hideKeyRegistered) Native.UnregisterHotKey(Handle, HideHotKeyId);
            hideKeyRegistered = false;
            hideKeyAttempted = false;
            return;
        }
        if (hideKeyAttempted) return;
        hideKeyAttempted = true;
        hideKeyRegistered = Native.RegisterHotKey(Handle, HideHotKeyId, CtrlAltNoRepeat, 0x57);
        hideItem.Text = hideKeyRegistered ? "隐藏挂件  Ctrl+Alt+W" : "隐藏挂件（从托盘恢复）";
    }

    void ToggleManualHide()
    {
        manuallyHidden = !manuallyHidden;
        if (manuallyHidden)
        {
            long now = motion.ElapsedMilliseconds;
            if (pendingCost != null) FinishPending(null);
            pressed = false;
            dragging = false;
            if (Capture) Capture = false;
            startReleaseAt = long.MaxValue;
            releaseSoundAt = long.MaxValue;
            tapStickerUntil = 0;
            spring.Set(false, now);
            if (bubbleOpen) CloseBubble(now);
            Cursor = Cursors.Hand;
            Hide();
            ShowHiddenIcon();
        }
        else ReleaseHiddenIcon();
        UpdateTurnWatcher();
        drawn = false;
        UpdateWidget();
    }

    void ShowHiddenIcon()
    {
        if (hiddenIcon != null) return;
        hiddenActions = new ContextMenuStrip();
        hiddenActions.Items.Add("恢复龙娘挂件", null, delegate { ToggleManualHide(); });
        hiddenActions.Items.Add("退出", null, delegate { Close(); });
        hiddenIcon = new NotifyIcon
        {
            Text = "Codex 额度挂件 · 已隐藏",
            Icon = SystemIcons.Application,
            ContextMenuStrip = hiddenActions,
            Visible = true
        };
        hiddenIcon.MouseClick += delegate(object _, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && manuallyHidden) ToggleManualHide();
        };
    }

    void ReleaseHiddenIcon()
    {
        if (hiddenIcon == null) return;
        hiddenIcon.Visible = false;
        hiddenIcon.Dispose();
        hiddenIcon = null;
        hiddenActions.Dispose();
        hiddenActions = null;
    }

    void ShowQuotaNow()
    {
        OpenBubble(motion.ElapsedMilliseconds);
        drawn = false;
        UpdateWidget();
    }

    void CopyQuotaSummary(ToolStripMenuItem item)
    {
        if (snapshot == null) return;
        try
        {
            Clipboard.SetDataObject(snapshot.Summary(DateTimeOffset.Now), true, 3, 20);
            item.Text = "复制额度摘要（已复制）";
        }
        catch (ExternalException)
        {
            item.Text = "复制额度摘要（可重试）";
        }
    }

    Point OffsetAt(long now)
    {
        if (now - slideAt >= slideMs) return offset;
        float t = Math.Max(0, (now - slideAt) / (float)slideMs);
        float f = t * t * (3 - 2 * t) + slideMomentum * t * (1 - t) * (1 - t);
        return new Point((int)Math.Round(slideFrom.X + (offset.X - slideFrom.X) * f),
            (int)Math.Round(slideFrom.Y + (offset.Y - slideFrom.Y) * f));
    }

    void SlideTo(Point target, long now, PointF velocity = default(PointF))
    {
        slideFrom = new Point(placed.Left - homePosition.X, placed.Top - homePosition.Y);
        float dx = target.X - slideFrom.X;
        float dy = target.Y - slideFrom.Y;
        double distance = Math.Sqrt(dx * dx + dy * dy);
        slideMs = distance < 1 ? 0 : Math.Min(360, 150 + (int)(distance * 1.9));
        slideMomentum = slideMs == 0 ? 0 :
            Math.Max(0, Math.Min(2.4f, (velocity.X * dx + velocity.Y * dy) * slideMs / (dx * dx + dy * dy)));
        slideAt = now;
        offset = target;
    }

    void FreezeSlide()
    {
        if (slideMs == 0) return;
        offset = new Point(placed.Left - homePosition.X, placed.Top - homePosition.Y);
        slideMs = 0;
    }

    float TurnAt(long now)
    {
        float goal = flipped ? 1 : 0;
        if (now - turnAt >= TurnMs) return goal;
        float t = Math.Max(0, (now - turnAt) / (float)TurnMs);
        float smooth = t * t * (3 - 2 * t);
        return turnFrom + (goal - turnFrom) * smooth;
    }

    void TurnTo(bool left, long now)
    {
        if (flipped == left) return;
        turnFrom = TurnAt(now);
        turnAt = now;
        flipped = left;
    }

    bool ZoomCharacter(Point cursor, int delta)
    {
        long now = motion.ElapsedMilliseconds;
        var avatarPoint = new PointF((cursor.X - placed.Left) / zoom, (cursor.Y - placed.Top) / zoom);
        if (delta == 0 || IsOverBubble(new PointF(avatarPoint.X, avatarPoint.Y + bubbleLift / zoom), now) ||
            !CharacterHit(avatarPoint, now)) return false;

        float visibleScale = zoom / dpiScale;
        float capacity = Math.Min(MaxScale, zoomLimit / dpiScale);
        float min = Math.Min(MinScale, capacity);
        float requested = visibleScale * (float)Math.Pow(1.10, delta / 120.0);
        float next = Math.Max(min, Math.Min(capacity, requested));
        float nextZoom = next * dpiScale;
        if (Math.Abs(nextZoom - zoom) < 0.0001f) return true;

        FreezeSlide();
        int nextWidth = (int)(WidthPx * nextZoom);
        int nextHeight = (int)(BadgeHeight * nextZoom);
        var nextHome = new Point(homePosition.X + placed.Width - nextWidth, homePosition.Y + placed.Height - nextHeight);
        offset = new Point(
            (int)Math.Round(cursor.X - avatarPoint.X * nextZoom) - nextHome.X,
            (int)Math.Round(cursor.Y - avatarPoint.Y * nextZoom) - nextHome.Y);
        if (!freePlacement)
        {
            if (placed.Right == usableArea.Right) offset.X = 0;
            if (placed.Bottom == usableArea.Bottom) offset.Y = 0;
        }
        userScale = next;
        ScheduleSave();
        drawn = false;
        UpdateWidget();
        return true;
    }

    async void RefreshQuota()
    {
        if (reading) return;
        reading = true;
        nextRead = DateTime.UtcNow.AddSeconds(15);
        try
        {
            Snapshot latest = await Task.Run(() => source.Read());
            ShowSnapshot(latest);
        }
        finally { reading = false; }
    }

    internal static bool ApiQueryDue(DateTime now, DateTime last, bool running)
    {
        return !running && now - last >= TimeSpan.FromSeconds(60);
    }

    async void RefreshLiveQuota()
    {
        DateTime now = DateTime.UtcNow;
        if (!ApiQueryDue(now, lastLiveRead, readingLive)) return;
        readingLive = true;
        lastLiveRead = now;
        try
        {
            Snapshot latest = await Task.Run(() => source.ReadLive());
            ShowSnapshot(latest);
            if (latest != null && latest.FromApi && !IsDisposed) latestOfficial = latest;
            if (recoveryWarning && !IsDisposed)
            {
                string restored = recovery.Observe(latest, WarningLine);
                if (restored != null)
                    pendingRecovery = pendingRecovery == null ? restored : pendingRecovery + "  ·  " + restored;
            }
            CheckQuotaWarning(latest);
        }
        finally { readingLive = false; }
    }

    void CheckQuotaWarning(Snapshot latest)
    {
        if (latest == null || IsDisposed) return;
        var warning = LowWindows(latest);
        bool crossed = previousWarning != null && warning.Any(minutes => !previousWarning.Contains(minutes));
        previousWarning = warning;
        if (!Visible || !lowWarning || !crossed) return;
        OpenBubble(motion.ElapsedMilliseconds);
        if (!muted) SystemSounds.Exclamation.Play();
        drawn = false;
    }

    HashSet<int> LowWindows(Snapshot usage)
    {
        return new HashSet<int>(new[] { usage.Primary, usage.Secondary }
            .Where(window => window != null && !window.ResetPassed && window.Remaining < WarningLine(window.Minutes))
            .Select(window => window.Minutes));
    }

    int WarningLine(int minutes) { return minutes < 1440 ? shortWarningPercent : longWarningPercent; }

    static int ValidWarning(int? value)
    {
        return value == 5 || value == 20 || value == 30 ? value.Value : 10;
    }

    ToolStripMenuItem WarningMenu(string title, bool shortWindow)
    {
        var menu = new ToolStripMenuItem(title);
        foreach (int percent in new[] { 5, 10, 20, 30 })
        {
            var choice = new ToolStripMenuItem("低于 " + percent + "%")
            { Checked = percent == (shortWindow ? shortWarningPercent : longWarningPercent), Tag = percent };
            choice.Click += delegate
            {
                if (shortWindow) shortWarningPercent = (int)choice.Tag;
                else longWarningPercent = (int)choice.Tag;
                foreach (ToolStripMenuItem item in menu.DropDownItems) item.Checked = item == choice;
                previousWarning = latestOfficial == null ? null : LowWindows(latestOfficial);
                recovery.Clear();
                pendingRecovery = null;
                if (recoveryWarning) recovery.Observe(latestOfficial, WarningLine);
                ScheduleSave();
            };
            menu.DropDownItems.Add(choice);
        }
        return menu;
    }

    void ShowSnapshot(Snapshot latest)
    {
        if (!IsDisposed && pendingCost != null && latest != null && latest.Time.UtcTicks >= pendingCost.End)
            FinishPending(latest.Time.UtcTicks - pendingCost.End <= TimeSpan.FromSeconds(90).Ticks ? latest : null);
        if (!IsDisposed && latest != null && (snapshot == null || latest.Time >= snapshot.Time))
        {
            snapshot = latest;
            drawn = false;
        }
    }

    void ClickWidget(object sender, MouseEventArgs click)
    {
        if (click.Button == MouseButtons.Left && pressed)
        {
            long now = motion.ElapsedMilliseconds;
            bool moved = dragging;
            pressed = false;
            dragging = false;
            Cursor = Cursors.Hand;
            Capture = false;
            if (playRelease) releaseSoundAt = Math.Max(now, pressedAt + ReleaseDelayMs);
            startReleaseAt = Math.Max(now, pressedAt + MinSquashMs);
            if (moved) SettlePosition(now);
            else
            {
                CountTap(now);
                if (!relaxMode)
                {
                    if (!bubbleOpen) OpenBubble(now);
                    else if (clickThroughPages) AdvanceBubble(now);
                    else SetBubbleTimeout(now);
                }
            }
            drawn = false;
            UpdateWidget();
        }
        if (click.Button == MouseButtons.Right)
        {
            Point pointer = Cursor.Position;
            Point position = MenuPosition(placed, Screen.FromPoint(pointer).WorkingArea,
                actions.GetPreferredSize(Size.Empty), pointer);
            actions.Show(position);
        }
    }

    internal static Point MenuPosition(Rectangle widget, Rectangle screen, Size menu, Point pointer)
    {
        const int gap = 8;
        int left = widget.Left - screen.Left;
        int right = screen.Right - widget.Right;
        int y = Math.Max(screen.Top, Math.Min(pointer.Y - 12, screen.Bottom - menu.Height));
        if (left >= right && left >= menu.Width + gap) return new Point(widget.Left - menu.Width - gap, y);
        if (right >= menu.Width + gap) return new Point(widget.Right + gap, y);
        int x = Math.Max(screen.Left, Math.Min(pointer.X, screen.Right - menu.Width));
        if (widget.Top - screen.Top >= menu.Height + gap) return new Point(x, widget.Top - menu.Height - gap);
        if (screen.Bottom - widget.Bottom >= menu.Height + gap) return new Point(x, widget.Bottom + gap);
        return new Point(left >= right ? screen.Left : Math.Max(screen.Left, screen.Right - menu.Width), y);
    }

    void CountTap(long now)
    {
        if (now - tapSeries > 1800)
        {
            tapSeries = now;
            tapCount = 0;
        }
        if (++tapCount == 6) tapStickerUntil = now + 1700;
    }

    void PressWidget(object sender, MouseEventArgs click)
    {
        if (click.Button != MouseButtons.Left) return;
        long now = motion.ElapsedMilliseconds;
        if (taskBubble != null && bubbleOpen)
        {
            if (shownCost != null && !detailPage)
            {
                ShowCost(shownCost, true);
                return;
            }
            CloseBubble(now);
            UpdateWidget();
            return;
        }
        if (IsOverBubble(new PointF(click.X / zoom, click.Y / zoom), now))
        {
            AdvanceBubble(now);
            UpdateWidget();
            return;
        }
        FreezeSlide();
        pointerOrigin = PointToScreen(click.Location);
        lastDragPoint = pointerOrigin;
        lastDragAt = now;
        dragVelocity = PointF.Empty;
        offsetOrigin = new Point(placed.Left - homePosition.X, placed.Top - homePosition.Y);
        pressedAt = now;
        startReleaseAt = long.MaxValue;
        spring.Set(true, now);
        releaseSoundAt = long.MaxValue;
        Capture = true;
        pressed = true;
        Cursor = Cursors.SizeAll;
        playRelease = now - lastPressSound >= 90;
        if (playRelease)
        {
            lastPressSound = now;
            gestureSound = ActiveSoundSet();
            Play(pressSounds, gestureSound);
        }
        drawn = false;
        UpdateWidget();
    }

    bool IsOverBubble(PointF position, long now)
    {
        float localX = position.X - BubbleShift(TurnAt(now));
        float x = (localX - BubbleFrame.Left - BubbleFrame.Width / 2) / (BubbleFrame.Width / 2);
        float y = (position.Y - BubbleFrame.Top - BubbleFrame.Height / 2) / (BubbleFrame.Height / 2);
        return bubbleOpen && now - bubbleAt >= 300 && x * x + y * y <= 1;
    }

    void SettlePosition(long now)
    {
        Point drop = placed.Location;
        if (!freePlacement)
        {
            int threshold = (int)(32 * zoom);
            if (placed.Left - usableArea.Left <= threshold)
            {
                drop.X = usableArea.Left + 6;
                TurnTo(true, now);
            }
            else if (usableArea.Right - placed.Right <= threshold)
            {
                drop.X = homePosition.X;
                TurnTo(false, now);
            }
            if (usableArea.Bottom - placed.Bottom <= threshold) drop.Y = homePosition.Y;
        }
        float retention = Math.Max(0, 1 - (now - lastDragAt) / 90f);
        var velocity = new PointF(dragVelocity.X * retention, dragVelocity.Y * retention);
        SlideTo(new Point(drop.X - homePosition.X, drop.Y - homePosition.Y), now, velocity);
        ScheduleSave();
    }

    void SetBubbleTimeout(long now)
    {
        closeAt = bubbleStay == 0 ? long.MaxValue : now + bubbleStay;
    }

    void OpenBubble(long now)
    {
        if (!bubbleOpen) bubbleAt = now;
        bubbleOpen = true;
        detailPage = false;
        recoveryBubble = null;
        taskBubble = null;
        shownCost = null;
        quip = null;
        quipSticker = null;
        SetBubbleTimeout(now);
    }

    void AdvanceBubble(long now)
    {
        if (recoveryBubble != null) { OpenBubble(now); drawn = false; }
        else if (quip != null || (detailPage && !banterBubble)) CloseBubble(now);
        else if (detailPage)
        {
            detailPage = false;
            quip = ChooseQuip();
            quipSticker = ChooseSticker(QuipBucket(snapshot));
            SetBubbleTimeout(now);
            drawn = false;
        }
        else
        {
            detailPage = true;
            SetBubbleTimeout(now);
            drawn = false;
        }
    }

    string ChooseQuip()
    {
        string[] lines = Quips[QuipBucket(snapshot)];
        int choice = quipRandom.Next(lines.Length);
        if (lines[choice] == lastQuip) choice = (choice + 1) % lines.Length;
        lastQuip = lines[choice];
        return lastQuip;
    }

    internal static int QuipBucket(Snapshot usage)
    {
        if (IsExhausted(usage, DateTimeOffset.Now)) return 2;
        if (usage != null &&
            ((usage.Primary != null && !usage.Primary.ResetPassed && usage.Primary.Remaining <= 40) ||
             (usage.Secondary != null && !usage.Secondary.ResetPassed && usage.Secondary.Remaining <= 40)))
            return 1;
        return 0;
    }

    string ChooseSticker(int bucket)
    {
        string[] options = StickerGroups[bucket];
        if (options.Length == 0) return null;
        int choice = quipRandom.Next(options.Length);
        if (options[choice] == lastQuipSticker) choice = (choice + 1) % options.Length;
        lastQuipSticker = options[choice];
        return lastQuipSticker;
    }

    void DragWidget(object sender, MouseEventArgs mouse)
    {
        if (!pressed) return;
        Point pointer = PointToScreen(mouse.Location);
        int dx = pointer.X - pointerOrigin.X;
        int dy = pointer.Y - pointerOrigin.Y;
        if (!dragging && dx * dx + dy * dy < 16 * zoom * zoom) return;
        long now = motion.ElapsedMilliseconds;
        float milliseconds = Math.Max(8, now - lastDragAt);
        dragVelocity = new PointF(dragVelocity.X * .3f + .7f * (pointer.X - lastDragPoint.X) / milliseconds,
            dragVelocity.Y * .3f + .7f * (pointer.Y - lastDragPoint.Y) / milliseconds);
        lastDragPoint = pointer;
        lastDragAt = now;
        dragging = true;
        offset = new Point(offsetOrigin.X + dx, offsetOrigin.Y + dy);
        UpdateWidget();
    }

    void CloseBubble(long now)
    {
        bubbleOpen = false;
        bubbleAt = now;
        closeAt = long.MaxValue;
        drawn = false;
    }

    static Bitmap LoadSprite(string name)
    {
        using (Stream asset = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
        {
            if (asset == null) return null;
            using (Image loaded = Image.FromStream(asset))
            {
                int width = Math.Min(400, loaded.Width);
                int height = Math.Max(1, (int)Math.Round((double)width * loaded.Height / loaded.Width));
                var sprite = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
                using (Graphics g = Graphics.FromImage(sprite))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(loaded, new Rectangle(0, 0, width, height));
                }
                return sprite;
            }
        }
    }

    bool OriginalSetReady(int index)
    {
        return index >= 0 && index < pressSounds.Length &&
            pressSounds[index].OriginalReady && releaseSounds[index].OriginalReady;
    }

    int ActiveSoundSet()
    {
        return OriginalSetReady(soundSet) ? soundSet : BuiltInSound;
    }

    void UpdateSoundChoices(ToolStripMenuItem menu)
    {
        menu.Text = muted ? "按压音效（静音中）" : "按压音效";
        int active = ActiveSoundSet();
        for (int i = 0; i < menu.DropDownItems.Count; i++)
        {
            var choice = (ToolStripMenuItem)menu.DropDownItems[i];
            choice.Available = i == BuiltInSound || OriginalSetReady(i);
            choice.Checked = i == active;
        }
    }

    void Play(WhaleAudio[] players, int preset)
    {
        if (muted) return;
        bool original = preset != BuiltInSound;
        try { players[original ? preset : 0].Play(volume, original); }
        catch (InvalidOperationException) { }
    }

    internal static bool IsExhausted(Snapshot usage, DateTimeOffset now)
    {
        return usage != null && (IsWindowExhausted(usage.Primary, now) || IsWindowExhausted(usage.Secondary, now));
    }

    static bool IsWindowExhausted(QuotaWindow window, DateTimeOffset now)
    {
        return window != null && window.Remaining <= 0 && (!window.Reset.HasValue || window.Reset.Value > now);
    }

    Bitmap Sprite(bool exhausted)
    {
        if (!exhausted) return character;
        if (!triedExhausted)
        {
            triedExhausted = true;
            exhaustedCharacter = LoadSprite("exhausted.png");
        }
        return exhaustedCharacter ?? character;
    }

    Bitmap Sticker(string name)
    {
        if (name == null) return null;
        Bitmap image;
        if (!stickers.TryGetValue(name, out image))
        {
            image = LoadSprite(name);
            stickers.Add(name, image);
        }
        return image;
    }

    Bitmap CurrentAvatar(Snapshot usage, bool tapped)
    {
        if (tapped) return Sticker("sticker-stop.png") ?? character;
        int bucket = QuipBucket(usage);
        if (bucket == 2) return Sprite(true);
        if (!bubbleOpen || detailPage || !banterBubble || recoveryBubble != null || quip != null)
            return character;
        if (bucket == 1) return Sticker("sticker-low.png") ?? character;
        if (shownCost != null && shownCost.Peak >= 3)
            return Sticker(shownCost.Peak >= 10 ? "sticker-dazed.png" :
                shownCost.Peak >= 5 ? "sticker-stop.png" : "sticker-low.png") ?? character;
        return character;
    }

    int DesiredLift(Snapshot usage, float scale, bool tapped)
    {
        if (!bubbleOpen || recoveryBubble != null) return 0;
        int bucket = QuipBucket(usage);
        bool sticker = bucket == 2 || (banterBubble && (bucket == 1 || tapped ||
            (shownCost != null && shownCost.Peak >= 3)));
        return sticker ? (int)(106 * scale) : 0;
    }

    public Bitmap Render(Snapshot usage, float zoom, double squeeze, long bubbleAge, bool open,
        bool detail = false, float turn = 0, string restored = null, string finished = null, string banter = null,
        string banterSticker = null, bool tapped = false, int lift = -1)
    {
        if (lift < 0) lift = DesiredLift(usage, zoom, tapped);
        var bitmap = new Bitmap((int)(WidthPx * zoom), (int)(BadgeHeight * zoom) + lift,
            PixelFormat.Format32bppPArgb);
        using (Graphics g = Graphics.FromImage(bitmap))
        {
            g.ScaleTransform(zoom, zoom);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            GraphicsState beforeAvatar = g.Save();
            g.TranslateTransform(0, lift / zoom);
            DrawCharacter(g, CurrentAvatar(usage, tapped), squeeze, turn);
            g.Restore(beforeAvatar);
            Bitmap expression = restored != null ? Sticker("sticker-recover.png") : Sticker(banterSticker);
            DrawBubble(g, usage, bubbleAge, open, detail, turn, restored, finished, banter, expression);
        }
        return bitmap;
    }

    void DrawCharacter(Graphics g, Bitmap sprite, double squeeze, float turn)
    {
        if (sprite == null) return;
        RectangleF bounds = CharacterBounds(sprite, squeeze, turn);
        float side = (float)Math.Cos(Math.PI * turn);
        GraphicsState save = g.Save();
        g.TranslateTransform(bounds.Left + bounds.Width / 2, bounds.Bottom);
        g.RotateTransform((float)(-5 * squeeze * side));
        if (side < 0 && sprite == character) g.ScaleTransform(-1, 1);
        g.DrawImage(sprite, new RectangleF(-bounds.Width / 2, -bounds.Height, bounds.Width, bounds.Height));
        g.Restore(save);
    }

    bool CharacterHit(PointF position, long now)
    {
        Bitmap sprite = CurrentAvatar(snapshot, banterBubble && !floatingTask && now < tapStickerUntil);
        if (sprite == null) return false;
        float turn = floatingTask ? 0 : TurnAt(now);
        RectangleF bounds = CharacterBounds(sprite, spring.Value(now), turn);
        if (!bounds.Contains(position)) return false;
        int x = (int)((position.X - bounds.X) * sprite.Width / bounds.Width);
        if (turn > .5f && sprite == character) x = sprite.Width - 1 - x;
        int y = (int)((position.Y - bounds.Y) * sprite.Height / bounds.Height);
        return x >= 0 && x < sprite.Width && y < sprite.Height && sprite.GetPixel(x, y).A >= 32;
    }

    static RectangleF CharacterBounds(Bitmap sprite, double squeeze, float turn)
    {
        float squash = (float)Math.Max(-0.65, Math.Min(1.15, squeeze));
        float lift = Math.Max(0, -squash) * 29;
        float oblique = (float)Math.Abs(Math.Cos(Math.PI * turn));
        float width = 133 * (1 + 0.105f * squash) * (.18f + .82f * oblique);
        float height = 133f * sprite.Height / sprite.Width * (1 - 0.195f * squash);
        // Leave room for the tilted top of the sprite while it is pressed.
        float inset = Math.Max(0, squash) * 10;
        float center = WidthPx - 66.5f - inset;
        float visualCenter = center + (WidthPx - 2 * center) * turn;
        float bottom = BadgeHeight - lift - Math.Max(0, squash) * 7;
        return new RectangleF(visualCenter - width / 2, bottom - height, width, height);
    }

    void DrawBubble(Graphics g, Snapshot usage, long age, bool open, bool detail, float turn, string restored,
        string finished, string banter, Bitmap expression)
    {
        float small = BubblePhase(age, open, 0, 110);
        float middle = BubblePhase(age, open, 65, 55);
        float large = BubblePhase(age, open, 150, 0);
        float text = BubblePhase(age, open, 245, 0);
        ThoughtDot(g, Mirror(new RectangleF(139, 148, 8, 6), turn), small, 2);
        ThoughtDot(g, Mirror(new RectangleF(120, 135, 13, 10), turn), middle, 2.5f);
        if (large > 0) DrawBubbleShell(g, large, turn);
        if (text <= 0) return;

        GraphicsState save = g.Save();
        g.TranslateTransform(BubbleShift(turn), 0);
        DrawBubbleContent(g, usage, age, open, detail, text, restored, finished, banter, expression);
        g.Restore(save);
    }

    void DrawBubbleContent(Graphics g, Snapshot usage, long age, bool open, bool detail, float text,
        string restored, string finished, string banter, Bitmap expression)
    {
        if (finished != null)
        {
            if (shownCost != null)
            {
                Label(g, detail ? "剩余额度变化" : "本次预计消耗", new RectangleF(29, 17, 142, 20), 13, Fade(Purple, text), true);
                Label(g, shownCost.Elapsed, new RectangleF(25, 37, 150, 16), 10, Fade(Muted, text), false);
                Label(g, shownCost.Line(false, detail), new RectangleF(13, 54, 174, 18), 11, Fade(Ink, text), true);
                Label(g, shownCost.Line(true, detail), new RectangleF(13, 74, 174, 18), 11, Fade(Ink, text), true);
                string caption = detail ? "点一下收起" : banterBubble ? shownCost.Caption() : "点一下看详情";
                Label(g, caption, new RectangleF(28, 97, 144, 17), 10, Fade(Purple, text), false);
                return;
            }
            Label(g, "Codex 回复完成", new RectangleF(17, 31, 166, 25), 16, Fade(Purple, text), true);
            Label(g, finished, new RectangleF(17, 62, 166, 20), 11, Fade(Ink, text), true);
            Label(g, "点一下收起", new RectangleF(17, 91, 166, 15), 9, Fade(Muted, text), false);
            return;
        }
        if (restored != null)
        {
            if (expression != null)
            {
                DrawExpression(g, expression, 10, 82, text);
                Label(g, "额度已恢复", new RectangleF(17, 87, 166, 16), 11, Fade(Purple, text), true);
                Label(g, restored, new RectangleF(17, 104, 166, 15), 9, Fade(Ink, text), true);
                return;
            }
            Label(g, "额度已恢复", new RectangleF(17, 31, 166, 25), 17, Fade(Purple, text), true);
            Label(g, restored, new RectangleF(17, 62, 166, 20), 11, Fade(Ink, text), true);
            Label(g, "点一下查看额度", new RectangleF(17, 91, 166, 15), 9, Fade(Muted, text), false);
            return;
        }
        if (banter != null)
        {
            string[] parts = banter.Split('|');
            if (expression != null)
            {
                DrawExpression(g, expression, 11, 92, text);
                Label(g, parts[1], new RectangleF(17, 104, 166, 15), 10, Fade(Ink, text), true);
                return;
            }
            Label(g, parts[0], new RectangleF(17, 24, 166, 29), 19, Fade(Purple, text), true);
            Label(g, parts[1], new RectangleF(17, 58, 166, 19), 12, Fade(Ink, text), true);
            Label(g, parts[2], new RectangleF(17, 80, 166, 20), 10, Fade(Muted, text), false);
            return;
        }
        Label(g, detail ? "额度重置时间" : "Codex 剩余额度", new RectangleF(17, 17, 166, 16), 12, Fade(Ink, text), true);
        QuotaWindow first = usage == null ? null : usage.Shortest;
        QuotaWindow second = usage != null && usage.Primary != null ? usage.Secondary : null;
        if (detail)
        {
            Label(g, ResetLabel(first), new RectangleF(17, 42, 166, 17), 11, Fade(Purple, text), true);
            Label(g, ResetLabel(second), new RectangleF(17, 63, 166, 17), 11, Fade(Ink, text), true);
            if (usage != null)
                Label(g, usage.Status(DateTimeOffset.Now), new RectangleF(17, 91, 166, 15),
                    9, Fade(Muted, text), false);
            return;
        }
        if (first == null)
        {
            Label(g, "正在读取额度", new RectangleF(17, 52, 166, 24), 13, Fade(Purple, text), true);
            return;
        }
        float fill = open ? Math.Max(0, Math.Min(1, (age - 245) / 450f)) : 1;
        fill = 1 - (1 - fill) * (1 - fill) * (1 - fill);
        DrawGauge(g, first, second == null ? 100 : 59, Color.FromArgb(104, 69, 179),
            Color.FromArgb(167, 126, 236), text, fill);
        if (second != null)
            DrawGauge(g, second, 141, Color.FromArgb(41, 106, 150), Color.FromArgb(79, 163, 202), text, fill);
    }

    static void DrawExpression(Graphics g, Bitmap expression, int y, int size, float opacity)
    {
        using (var tint = new ImageAttributes())
        {
            var matrix = new ColorMatrix { Matrix33 = opacity };
            tint.SetColorMatrix(matrix);
            g.DrawImage(expression, new Rectangle(100 - size / 2, y, size, size), 0, 0,
                expression.Width, expression.Height, GraphicsUnit.Pixel, tint);
        }
    }

    static string ResetLabel(QuotaWindow window)
    {
        if (window == null) return "";
        return window.Name + "  ·  " + (window.Reset.HasValue
            ? window.Reset.Value.LocalDateTime.ToString("MM-dd HH:mm") : "未返回");
    }

    static float BubbleShift(float turn)
    {
        return (WidthPx - BubbleFrame.Left - BubbleFrame.Right) * turn;
    }

    static RectangleF Mirror(RectangleF bounds, float turn)
    {
        bounds.X += (WidthPx - bounds.Right - bounds.Left) * turn;
        return bounds;
    }

    static void DrawBubbleShell(Graphics g, float amount, float turn)
    {
        var frame = Mirror(BubbleFrame, turn);
        float inset = 1 - amount;
        frame.Inflate(-frame.Width * inset * .11f, -frame.Height * inset * .11f);
        using (var gloss = new LinearGradientBrush(frame, Fade(Color.White, amount),
            Fade(Color.FromArgb(241, 235, 255), amount), LinearGradientMode.Vertical))
        using (var rim = new Pen(Fade(Color.FromArgb(89, 67, 141), amount), 2.4f))
        {
            g.FillEllipse(gloss, frame);
            g.DrawEllipse(rim, frame);
        }
    }

    static void DrawGauge(Graphics g, QuotaWindow window, float center, Color start, Color end, float alpha, float fill)
    {
        var ring = new RectangleF(center - 23, 39, 46, 46);
        bool known = !window.ResetPassed;
        if (known && window.Remaining <= 10)
        {
            start = Color.FromArgb(181, 56, 79);
            end = Color.FromArgb(233, 101, 109);
        }
        else if (known && window.Remaining <= 30)
        {
            start = Color.FromArgb(155, 88, 27);
            end = Color.FromArgb(229, 150, 76);
        }
        using (var track = new Pen(Fade(Color.FromArgb(218, 209, 237), alpha), 4.5f))
            g.DrawEllipse(track, ring);
        if (known && window.Remaining > 0)
        {
            using (var gradient = new LinearGradientBrush(ring, Fade(start, alpha), Fade(end, alpha), 45f))
            using (var arc = new Pen(gradient, 4.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawArc(arc, ring, -90f, (float)(window.Remaining * 3.6 * fill));
        }
        string value = known ? Math.Round(window.Remaining * fill).ToString("0") + "%" : "待同步";
        Label(g, value, new RectangleF(center - 25, 51, 50, 21), known ? 15 : 9, Fade(start, alpha), true);
        Label(g, window.Name, new RectangleF(center - 33, 89, 66, 15), 10, Fade(Ink, alpha), true);
        string reset = "时间待同步";
        if (window.Reset.HasValue)
        {
            TimeSpan left = window.Reset.Value - DateTimeOffset.Now;
            if (left <= TimeSpan.Zero) reset = "已到重置";
            else if (left.TotalDays >= 1) reset = (int)left.TotalDays + "天" + left.Hours + "小时";
            else if (left.TotalHours >= 1) reset = (int)left.TotalHours + "时" + left.Minutes.ToString("00") + "分";
            else reset = Math.Max(1, (int)Math.Ceiling(left.TotalMinutes)) + "分钟";
        }
        Label(g, reset, new RectangleF(center - 34, 103, 68, 13), 8, Fade(Muted, alpha), false);
    }

    static float BubblePhase(long age, bool open, int enterDelay, int exitDelay)
    {
        float fraction = Math.Max(0, Math.Min(1, (age - (open ? enterDelay : exitDelay)) / 150f));
        return open ? 1 - (1 - fraction) * (1 - fraction) * (1 - fraction) : 1 - fraction * fraction;
    }

    static Color Fade(Color color, float alpha) { return Color.FromArgb((int)(255 * alpha), color); }

    static void ThoughtDot(Graphics g, RectangleF bounds, float amount, float stroke)
    {
        if (amount <= 0) return;
        float scale = 0.7f + 0.3f * amount;
        float insetX = bounds.Width * (1 - scale) / 2;
        float insetY = bounds.Height * (1 - scale) / 2;
        bounds.Inflate(-insetX, -insetY);
        Ellipse(g, bounds, Fade(Paper, amount), Fade(Ink, amount), stroke);
    }

    static void Label(Graphics g, string content, RectangleF box, int size, Color color, bool bold)
    {
        using (var font = new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
        using (var brush = new SolidBrush(color))
        using (var layout = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter })
            g.DrawString(content, font, brush, box, layout);
    }

    static void Ellipse(Graphics g, RectangleF box, Color fill, Color outline, float stroke)
    {
        using (var brush = new SolidBrush(fill)) g.FillEllipse(brush, box);
        using (var pen = new Pen(outline, stroke)) g.DrawEllipse(pen, box);
    }

}

static class Native
{
    delegate bool WindowCallback(IntPtr window, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowCallback callback, IntPtr data);
    [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    [DllImport("user32.dll")] internal static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] internal static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder name, int length);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out Rect rect, int size);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] static extern int DwmGetWindowFlag(IntPtr hwnd, int attribute, out int value, int size);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr handle);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr handle);
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr target,
        ref Point position, ref Size size, IntPtr source, ref Point origin, int colorKey, ref Blend blend, int flags);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int w, int h, uint flags);

    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Blend { public byte Op, Flags, Alpha, Format; }

    internal static bool IsMainWindow(IntPtr hwnd)
    {
        const uint Root = 2;
        const uint Owner = 4;
        const int ExtendedStyle = -20;
        const int ToolOrNoActivate = 0x00000080 | 0x08000000;
        if (hwnd == IntPtr.Zero || !IsWindowVisible(hwnd) || GetAncestor(hwnd, Root) != hwnd ||
            GetWindow(hwnd, Owner) != IntPtr.Zero || (GetWindowLong(hwnd, ExtendedStyle) & ToolOrNoActivate) != 0)
            return false;

        var name = new StringBuilder(80);
        if (GetClassName(hwnd, name, name.Capacity) == 0) return false;
        return name.ToString() != "#32770";
    }

    internal static bool IsCodexMainWindow(IntPtr hwnd)
    {
        if (!IsMainWindow(hwnd)) return false;
        int pid = ProcessId(hwnd);
        try
        {
            using (Process process = Process.GetProcessById(pid))
            {
                if (process.ProcessName.Equals("Codex", StringComparison.OrdinalIgnoreCase)) return true;
                if (!process.ProcessName.Equals("ChatGPT", StringComparison.OrdinalIgnoreCase)) return false;
                string path = process.MainModule.FileName;
                return path.IndexOf("OpenAI.Codex", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    path.IndexOf(@"\OpenAI\Codex\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    process.MainWindowTitle.IndexOf("Codex", StringComparison.OrdinalIgnoreCase) >= 0;
            }
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    internal static int ProcessId(IntPtr hwnd)
    {
        int pid;
        GetWindowThreadProcessId(hwnd, out pid);
        return pid;
    }

    internal static IntPtr FindCodexMainWindow()
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows(delegate(IntPtr hwnd, IntPtr _)
        {
            if (!IsCodexMainWindow(hwnd)) return true;
            found = hwnd;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    internal static IntPtr ResolveCodexAnchor(IntPtr foreground, IntPtr known, int knownPid)
    {
        return ResolveAnchor(foreground, candidate => candidate == known
            ? ProcessId(candidate) == knownPid : IsCodexMainWindow(candidate));
    }

    internal static IntPtr ResolveAnchor(IntPtr foreground, Func<IntPtr, bool> isHost)
    {
        if (foreground == IntPtr.Zero) return IntPtr.Zero;
        // A native file picker is an owned window even while it disables its owner.
        // Follow the ownership chain for placement, but never anchor to the picker.
        const uint RootOwner = 3;
        IntPtr root = GetAncestor(foreground, RootOwner);
        if (root != IntPtr.Zero && isHost(root)) return root;
        return IntPtr.Zero;
    }

    internal static bool TryGetBounds(IntPtr hwnd, out Rectangle bounds)
    {
        bounds = Rectangle.Empty;
        if (!IsWindowVisible(hwnd) || IsIconic(hwnd)) return false;
        int cloaked;
        if (DwmGetWindowFlag(hwnd, 14, out cloaked, sizeof(int)) == 0 && cloaked != 0) return false;
        Rect rect;
        if (DwmGetWindowAttribute(hwnd, 9, out rect, Marshal.SizeOf(typeof(Rect))) != 0 && !GetWindowRect(hwnd, out rect))
            return false;
        bounds = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
        return bounds.Width > 0 && bounds.Height > 0;
    }

    internal static void DrawLayer(IntPtr hwnd, Point position, Bitmap bitmap)
    {
        IntPtr screen = GetDC(IntPtr.Zero);
        IntPtr surface = CreateCompatibleDC(screen);
        IntPtr image = bitmap.GetHbitmap(Color.FromArgb(0));
        IntPtr previous = SelectObject(surface, image);
        try
        {
            Size size = bitmap.Size;
            Point origin = Point.Empty;
            var blend = new Blend { Alpha = 255, Format = 1 };
            UpdateLayeredWindow(hwnd, screen, ref position, ref size, surface, ref origin, 0, ref blend, 2);
        }
        finally
        {
            SelectObject(surface, previous);
            DeleteObject(image);
            DeleteDC(surface);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    internal static void MoveLayer(IntPtr hwnd, Point position)
    {
        const uint KeepSizeAndOrder = 0x0001 | 0x0004 | 0x0010;
        SetWindowPos(hwnd, IntPtr.Zero, position.X, position.Y, 0, 0, KeepSizeAndOrder);
    }

    internal static void SetTopmost(IntPtr hwnd, bool topmost)
    {
        const uint KeepPositionAndSize = 0x0001 | 0x0002 | 0x0010 | 0x0200;
        SetWindowPos(hwnd, new IntPtr(topmost ? -1 : -2), 0, 0, 0, 0, KeepPositionAndSize);
    }

    internal static void PlaceAboveHost(IntPtr hwnd, IntPtr host)
    {
        const uint PreviousInZOrder = 3;
        const uint KeepPositionAndSize = 0x0001 | 0x0002 | 0x0010 | 0x0200;
        IntPtr above = GetWindow(host, PreviousInZOrder);
        if (above != hwnd) SetWindowPos(hwnd, above, 0, 0, 0, 0, KeepPositionAndSize);
    }
}

static class Program
{
    const string InstanceName = @"Local\CodexQuotaDragon";

    static void StartFromPlugin()
    {
        try
        {
            using (Mutex current = Mutex.OpenExisting(InstanceName)) return;
        }
        catch (WaitHandleCannotBeOpenedException) { }
        catch (UnauthorizedAccessException) { return; }
        string executable = Assembly.GetExecutingAssembly().Location;
        using (Process child = Process.Start(new ProcessStartInfo(executable)
        {
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(executable)
        })) { }
    }

    [STAThread]
    static void Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--plugin-start")
        {
            StartFromPlugin();
            return;
        }
        string home = Environment.GetEnvironmentVariable("CODEX_HOME");
        if (string.IsNullOrWhiteSpace(home))
        {
            string profile = Environment.GetEnvironmentVariable("USERPROFILE");
            if (string.IsNullOrWhiteSpace(profile)) profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            home = Path.Combine(profile, ".codex");
        }
        var source = new QuotaReader(home);
        Native.SetProcessDpiAwarenessContext(new IntPtr(-4));
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        if (args.Length == 2 && (args[0] == "--render" || args[0] == "--render-rest" || args[0] == "--render-empty"))
        {
            Snapshot imageQuota = args[0] == "--render-empty"
                ? new Snapshot { Primary = new QuotaWindow(100, 300, DateTimeOffset.Now.AddHours(4)) } : source.Read();
            using (var widget = new Widget(source, false))
            using (Bitmap bitmap = widget.Render(imageQuota, 2, 0, 1000, args[0] == "--render"))
                bitmap.Save(args[1], ImageFormat.Png);
            return;
        }

        bool desktop = args.Contains("--desktop");
        bool first;
        using (var instance = new Mutex(true, InstanceName, out first))
        {
            if (!first) return;
            using (var widget = new Widget(source, desktop))
            using (var application = new ApplicationContext())
            {
                widget.FormClosed += delegate { application.ExitThread(); };
                widget.Start();
                Application.Run(application);
            }
        }
    }
}
