using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AndersCraftStudio.Core
{
    /// <summary>
    /// The link to Asset Forge (a separate tool that rebuilds models from other games for this client). Studio only reads what
    /// Asset Forge leaves behind (its staged skins, overlay manifests and morph list) and runs forge.exe for its read-only checks.
    /// Nothing here writes to the game client, the server or a database: imports go into Studio's own patch work folder and
    /// staged changes, and reach the game only through Send to game and Apply, like every other edit.
    /// </summary>
    public static class ForgeTool
    {
        /// <summary>Asset Forge's own data folder (staged skins, overlays, backups).</summary>
        public static string DataRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Asset Forge");
        public static string StagedFolder => Path.Combine(DataRoot, "staged");
        public static string OverlaysFolder => Path.Combine(DataRoot, "overlays");

        /// <summary>
        /// Where forge.exe might be, best first: the path set in Settings, the ASSETFORGE_CLI variable, forge.exe on PATH,
        /// then an Asset Forge source folder up to two levels under the user folder (its newest build wins).
        /// </summary>
        public static IEnumerable<string> Candidates(string configured, string userFolder = null)
        {
            if (!string.IsNullOrWhiteSpace(configured)) yield return configured.Trim().Trim('"');
            var env = Environment.GetEnvironmentVariable("ASSETFORGE_CLI");
            if (!string.IsNullOrWhiteSpace(env)) yield return env.Trim().Trim('"');
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                string p = null; try { p = Path.Combine(dir.Trim().Trim('"'), "forge.exe"); } catch { }
                if (p != null) yield return p;
            }
            userFolder ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            foreach (var root in SourceFolders(userFolder))
            {
                var builds = new List<string>();
                foreach (var cfg in new[] { "Release", "Debug" })
                    builds.Add(Path.Combine(root, "src", "AssetForge.Cli", "bin", cfg, "net10.0", "forge.exe"));
                builds.Add(Path.Combine(root, "artifacts", "forge-run", "forge.exe"));
                foreach (var b in builds.Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc)) yield return b;
            }
        }

        /// <summary>Folders named AssetForge with an AssetForge.sln, at most two levels under <paramref name="userFolder"/>.</summary>
        static IEnumerable<string> SourceFolders(string userFolder)
        {
            var found = new List<string>();
            void Look(string d) { try { if (File.Exists(Path.Combine(d, "AssetForge.sln"))) found.Add(d); } catch { } }
            try
            {
                if (!Directory.Exists(userFolder)) return found;
                Look(Path.Combine(userFolder, "AssetForge"));
                foreach (var a in Directory.EnumerateDirectories(userFolder))
                {
                    var n = Path.GetFileName(a);
                    if (n.StartsWith(".") || n.Equals("AppData", StringComparison.OrdinalIgnoreCase)) continue;
                    Look(Path.Combine(a, "AssetForge"));
                }
            }
            catch { }
            return found.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>The first forge.exe that exists, or null (Studio then explains where to get Asset Forge).</summary>
        public static string Find(string configured, string userFolder = null) => Candidates(configured, userFolder).FirstOrDefault(p => { try { return File.Exists(p) && Path.GetFileName(p).Equals("forge.exe", StringComparison.OrdinalIgnoreCase); } catch { return false; } });

        /// <summary>The docs folder next to a forge.exe build (holds wow-morph-ids.md), or null.</summary>
        public static string DocsFolder(string forgeExe)
        {
            if (string.IsNullOrEmpty(forgeExe)) return null;
            for (var d = new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(forgeExe))); d != null; d = d.Parent)
            {
                var docs = Path.Combine(d.FullName, "docs");
                if (File.Exists(Path.Combine(docs, "wow-morph-ids.md"))) return docs;
            }
            return null;
        }

        public sealed class Result
        {
            public int Exit;
            public string Out = "", Err = "";
            public bool TimedOut;
            public bool Ok => Exit == 0 && !TimedOut;
            public IEnumerable<string> Lines => (Out + "\n" + Err).Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Trim().Length > 0);
        }

        /// <summary>Commands Studio runs itself: only ones that read. The rest are offered to the person, who runs them.</summary>
        public static readonly HashSet<string> ReadOnlyCommands = new(StringComparer.OrdinalIgnoreCase) { "wow-validate", "wow-who", "wow-find", "plugins", "sources", "help" };

        /// <summary>Commands that change something, run only from a button the person pressed (and, for restore, confirmed by typing).</summary>
        public static readonly HashSet<string> PersonOnlyOverlay = new(StringComparer.OrdinalIgnoreCase) { "verify", "restore" };

        /// <summary>
        /// Runs forge.exe with the arguments as given (no shell). <see cref="ReadOnlyCommands"/> and "overlay list" always;
        /// "overlay verify" / "overlay restore" only when <paramref name="personAsked"/> (a button the person pressed).
        /// Nothing else: applying skins stays in Asset Forge.
        /// </summary>
        public static Result Run(string exe, IList<string> args, int timeoutMs = 180000, bool personAsked = false)
        {
            if (args == null || args.Count == 0) throw new ArgumentException("No forge command.");
            bool overlay = args[0].Equals("overlay", StringComparison.OrdinalIgnoreCase);
            bool listOverlays = overlay && (args.Count == 1 || args[1].Equals("list", StringComparison.OrdinalIgnoreCase));
            bool personOnly = overlay && args.Count > 1 && PersonOnlyOverlay.Contains(args[1]);
            if (personOnly && !personAsked) throw new InvalidOperationException($"\"forge overlay {args[1]}\" changes files; it runs only when you press its button.");
            if (!ReadOnlyCommands.Contains(args[0]) && !listOverlays && !personOnly) throw new InvalidOperationException($"Studio only runs Asset Forge's checks itself; \"forge {args[0]}\" changes files, so it stays in Asset Forge.");
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) throw new FileNotFoundException("forge.exe wasn't found. Set it in Settings › Asset Forge, or install Asset Forge.");
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(exe) };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi) ?? throw new InvalidOperationException("forge.exe didn't start.");
            var outT = p.StandardOutput.ReadToEndAsync(); var errT = p.StandardError.ReadToEndAsync();
            var r = new Result();
            if (!p.WaitForExit(timeoutMs)) { r.TimedOut = true; try { p.Kill(true); } catch { } }
            else r.Exit = p.ExitCode;
            r.Out = outT.Wait(5000) ? outT.Result : ""; r.Err = errT.Wait(5000) ? errT.Result : "";
            return r;
        }

        /// <summary>A command line the person can paste into a terminal (arguments quoted when they hold spaces).</summary>
        public static string CommandLine(string exe, params string[] args) =>
            string.Join(" ", new[] { exe ?? "forge.exe" }.Concat(args).Select(a => a.Length == 0 || a.Any(char.IsWhiteSpace) || a.Contains('"') ? "\"" + a.Replace("\"", "\\\"") + "\"" : a));
    }

    /// <summary>One Asset Forge overlay: files it copied into a game folder, with backups, and whether someone saw it work in game.</summary>
    public sealed class ForgeOverlay
    {
        public string Id { get; set; }
        public string Label { get; set; }
        public string GameRoot { get; set; }
        public DateTime Applied { get; set; }
        public bool Restored { get; set; }
        public string InGame { get; set; }
        public string InGameNote { get; set; }
        public DateTime? InGameAt { get; set; }
        public List<FileEntry> Files { get; set; } = new();
        public string Path { get; set; }

        public sealed class FileEntry
        {
            public string Rel { get; set; }
            public bool Added { get; set; }
            public string Backup { get; set; }
            public string Before { get; set; }
            public string After { get; set; }
        }

        /// <summary>The patch archives it put in (patch-B.MPQ …).</summary>
        public IEnumerable<string> Patches => Files.Where(f => f.Rel != null && f.Rel.EndsWith(".mpq", StringComparison.OrdinalIgnoreCase)).Select(f => System.IO.Path.GetFileName(f.Rel));

        /// <summary>Plain status: in the game or put back, and the in-game verdict.</summary>
        public string Status => Restored ? "Taken out" : InGame == "ok" ? "In the game · works" : InGame == "bad" ? "In the game · broken" : "In the game · not checked in game yet";

        public string Kind => Restored ? "restored" : InGame == "ok" ? "ok" : InGame == "bad" ? "bad" : "applied";

        /// <summary>The name without Asset Forge's "on wow-…" suffix ("dart on wow-humanmale…" → "Dart").</summary>
        public string Name
        {
            get
            {
                var l = Label ?? Id ?? "";
                int at = l.IndexOf(" on ", StringComparison.OrdinalIgnoreCase);
                var n = at > 0 ? l[..at] : l;
                return n.Length == 0 ? n : char.ToUpperInvariant(n[0]) + n[1..];
            }
        }

        /// <summary>What it was put on ("wow-humanmalepirateswashbuckler" → the host model's short name).</summary>
        public string Target { get { var l = Label ?? ""; int at = l.IndexOf(" on ", StringComparison.OrdinalIgnoreCase); return at > 0 ? l[(at + 4)..] : ""; } }
    }

    public static class ForgeOverlays
    {
        /// <summary>Every overlay manifest in Asset Forge's overlays folder, newest first. A broken manifest is skipped.</summary>
        public static List<ForgeOverlay> List(string folder = null)
        {
            folder ??= ForgeTool.OverlaysFolder;
            var res = new List<ForgeOverlay>();
            if (!Directory.Exists(folder)) return res;
            foreach (var d in Directory.GetDirectories(folder))
            {
                var mf = Path.Combine(d, "manifest.json");
                if (!File.Exists(mf)) continue;
                try
                {
                    var m = JsonSerializer.Deserialize<ForgeOverlay>(File.ReadAllText(mf));
                    if (m == null) continue;
                    m.Id ??= Path.GetFileName(d); m.Path ??= mf; m.Files ??= new();
                    res.Add(m);
                }
                catch { }
            }
            return res.OrderByDescending(m => m.Applied).ToList();
        }

        /// <summary>Overlays put into this client's Data folder (any spelling of the path).</summary>
        public static List<ForgeOverlay> ForClient(IEnumerable<ForgeOverlay> all, string dataDir)
        {
            if (string.IsNullOrEmpty(dataDir)) return all.ToList();
            string N(string p) { try { return Path.GetFullPath(p).TrimEnd('\\', '/'); } catch { return p ?? ""; } }
            var want = N(dataDir);
            return all.Where(m => string.Equals(N(m.GameRoot), want, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        /// <summary>The overlay that is in the game now and holds this patch letter, if any.</summary>
        public static ForgeOverlay Holding(IEnumerable<ForgeOverlay> list, string patchFile) =>
            list.FirstOrDefault(m => !m.Restored && m.Patches.Any(p => p.Equals(patchFile, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>A WoW skin Asset Forge has staged (its folder under staged\NAME-on-wow-HOST).</summary>
    public sealed class ForgeSkin
    {
        public string Folder, Label, HostModel, Patch, PreviewPng, FittedGlb, ApplyRoot;
        public DateTime Staged;
        public List<long> DisplayIds = new();
        public List<string> Notes = new();
        public bool Validated;

        public string Name => string.IsNullOrEmpty(Label) ? System.IO.Path.GetFileName(Folder) : Label;
        public string HostName => string.IsNullOrEmpty(HostModel) ? "" : System.IO.Path.GetFileNameWithoutExtension(HostModel);
        public string PatchFile => string.IsNullOrEmpty(Patch) ? null : System.IO.Path.GetFileName(Patch);
    }

    public static class ForgeStaged
    {
        static readonly Regex HostLine = new(@"^(Creature\\[^:]+\.m2): new mesh.*?displays ([\d,\s]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>WoW skins in Asset Forge's staged folder (ones with a built patch), newest first.</summary>
        public static List<ForgeSkin> List(string folder = null)
        {
            folder ??= ForgeTool.StagedFolder;
            var res = new List<ForgeSkin>();
            if (!Directory.Exists(folder)) return res;
            foreach (var d in Directory.GetDirectories(folder))
            {
                if (!Path.GetFileName(d).Contains("-on-wow-", StringComparison.OrdinalIgnoreCase)) continue;
                try { var s = Read(d); if (s?.Patch != null) res.Add(s); } catch { }
            }
            return res.OrderByDescending(s => s.Staged).ToList();
        }

        /// <summary>Reads one staged folder: skin.txt (label, host model, the display ids that show it), the built patch and the previews.</summary>
        public static ForgeSkin Read(string dir)
        {
            var s = new ForgeSkin { Folder = dir, Staged = Directory.GetLastWriteTime(dir) };
            var game = Path.Combine(dir, "game");
            if (Directory.Exists(game)) s.Patch = Directory.GetFiles(game, "*.mpq").OrderBy(x => x, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
            var png = Path.Combine(dir, "preview-texture.png"); if (File.Exists(png)) s.PreviewPng = png;
            var glb = Path.Combine(dir, "fitted.glb"); if (File.Exists(glb)) s.FittedGlb = glb;
            var root = Path.Combine(dir, "apply-root.txt"); if (File.Exists(root)) s.ApplyRoot = File.ReadAllText(root).Trim();
            var txt = Path.Combine(dir, "skin.txt");
            if (File.Exists(txt)) Parse(s, File.ReadAllLines(txt));
            if (string.IsNullOrEmpty(s.Label)) { var n = Path.GetFileName(dir); int at = n.IndexOf("-on-", StringComparison.OrdinalIgnoreCase); s.Label = at > 0 ? n[..at] : n; }
            return s;
        }

        public static void Parse(ForgeSkin s, IEnumerable<string> lines)
        {
            foreach (var raw in lines)
            {
                var l = raw.Trim();
                if (l.StartsWith("label:", StringComparison.OrdinalIgnoreCase)) s.Label = l[6..].Trim();
                else if (l.StartsWith("staged:", StringComparison.OrdinalIgnoreCase) && DateTime.TryParse(l[7..].Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var t)) s.Staged = t;
                else if (HostLine.Match(l) is { Success: true } m)
                {
                    s.HostModel = m.Groups[1].Value;
                    foreach (var id in m.Groups[2].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        if (long.TryParse(id, out var v) && !s.DisplayIds.Contains(v)) s.DisplayIds.Add(v);
                }
                if (l.Length > 0) s.Notes.Add(l);
            }
        }
    }

    /// <summary>One row of Asset Forge's morph list (docs\wow-morph-ids.md): a skin, the display that shows it, its host and patch.</summary>
    public sealed class ForgeMorph
    {
        public long DisplayId;
        public string Skin, Host, Patch, OverlayId;
    }

    public static class ForgeCatalog
    {
        /// <summary>The table rows of wow-morph-ids.md: | .morph | Skin | Host model | Patch | Overlay id |.</summary>
        public static List<ForgeMorph> Parse(string markdown)
        {
            var res = new List<ForgeMorph>();
            foreach (var raw in (markdown ?? "").Split('\n'))
            {
                var l = raw.Trim();
                if (!l.StartsWith("|")) continue;
                var c = l.Trim('|').Split('|').Select(x => x.Trim()).ToArray();
                if (c.Length < 5 || !long.TryParse(c[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) continue;
                res.Add(new ForgeMorph { DisplayId = id, Skin = c[1], Host = c[2], Patch = c[3], OverlayId = c[4] });
            }
            return res;
        }

        public static List<ForgeMorph> Load(string docsFolder)
        {
            try { var p = docsFolder == null ? null : Path.Combine(docsFolder, "wow-morph-ids.md"); return p != null && File.Exists(p) ? Parse(File.ReadAllText(p)) : new List<ForgeMorph>(); }
            catch { return new List<ForgeMorph>(); }
        }
    }

    /// <summary>
    /// Turns an Asset Forge skin (built to replace a game model) into a model of its own: the .m2, its .skin files, the
    /// skin texture and any textures the skin brought along go to Creature\AF_Name\ under new names, and the model's
    /// own texture paths are pointed at the new copies. Nothing of the game's is replaced, so the new look gets its own
    /// display id and can't clash with Asset Forge's skins.
    /// </summary>
    public static class SkinImport
    {
        public sealed class Plan
        {
            public string Name, Folder, ModelPath, HostModel, SkinTexture;
            public readonly List<(string path, byte[] data)> Files = new();
            public readonly List<string> TextureVariations = new();
            public readonly List<string> Notes = new(), Problems = new();
            public bool Ok => Problems.Count == 0 && ModelPath != null;
        }

        public static string FolderFor(string name) => @"Creature\AF_" + AssetImport.SafeName(name) + @"\";
        public static string BaseFor(string name) => "AF_" + AssetImport.SafeName(name);

        /// <summary>Every named file in a staged patch (the archive's own listfile left out).</summary>
        public static Dictionary<string, byte[]> ReadPatch(string mpq)
        {
            var d = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            using var r = new MpqReader(mpq);
            foreach (var e in r.Files)
            {
                if (e.Name == null || e.Name.StartsWith("(")) continue;
                var b = r.Read(e);
                if (b != null) d[e.Name] = b;
            }
            return d;
        }

        /// <param name="files">The staged patch's files (path → bytes).</param>
        /// <param name="client">Reads a file from the game client (for .anim files the model needs that the skin didn't bring).</param>
        public static Plan Build(string name, IDictionary<string, byte[]> files, Func<string, byte[]> client = null)
        {
            var p = new Plan { Name = AssetImport.SafeName(name) };
            var models = files.Keys.Where(k => k.EndsWith(".m2", StringComparison.OrdinalIgnoreCase)).ToList();
            if (models.Count == 0) { p.Problems.Add("The staged patch holds no model (.m2)."); return p; }
            if (models.Count > 1) p.Notes.Add($"The patch holds {models.Count} models; only {models[0]} is brought in.");
            var host = models[0];
            p.HostModel = host;
            var hostDir = Path.GetDirectoryName(host) ?? "";
            var hostBase = Path.GetFileNameWithoutExtension(host);
            p.Folder = FolderFor(name);
            var nb = BaseFor(name);
            p.ModelPath = p.Folder + nb + ".m2";

            var m2 = files[host];
            if (m2.Length < 0x60 || Encoding.ASCII.GetString(m2, 0, 4) != "MD20") { p.Problems.Add("The model isn't a 3.3.5a .m2 (MD20)."); return p; }

            // textures the model names itself (type 0): the ones the skin brought along get a copy under the new folder
            var texMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var named = NamedTextures(m2);
            foreach (var t in named)
                if (files.TryGetValue(t, out var tb) && !texMap.ContainsKey(t))
                {
                    var np = p.Folder + nb + "_" + Path.GetFileName(t);
                    texMap[t] = np;
                    p.Files.Add((np, tb));
                }
            if (texMap.Count > 0) m2 = RewriteTexturePaths(m2, x => texMap.TryGetValue(x, out var n) ? n : null);

            // the creature skin (replaceable texture): Asset Forge bakes one picture into every skin of the host
            bool replaceable = HasReplaceableSkin(files[host]);
            var skinTex = files.Keys.Where(k => k.EndsWith(".blp", StringComparison.OrdinalIgnoreCase) && !named.Contains(k, StringComparer.OrdinalIgnoreCase))
                                    .OrderBy(k => k.Contains("_Ghost", StringComparison.OrdinalIgnoreCase) ? 1 : 0).ThenBy(k => k, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
            if (replaceable)
            {
                if (skinTex == null) p.Problems.Add("The model takes its look from a creature skin, but the patch brings no skin texture.");
                else { p.SkinTexture = p.Folder + nb + ".blp"; p.Files.Add((p.SkinTexture, files[skinTex])); p.TextureVariations.Add(nb); }
            }

            p.Files.Insert(0, (p.ModelPath, m2));
            // LOD .skin files: Name00.skin … Name03.skin
            int skins = 0;
            foreach (var k in files.Keys.Where(k => k.EndsWith(".skin", StringComparison.OrdinalIgnoreCase) && Path.GetFileNameWithoutExtension(k).StartsWith(hostBase, StringComparison.OrdinalIgnoreCase)).OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
            {
                var suffix = Path.GetFileNameWithoutExtension(k)[hostBase.Length..];
                p.Files.Add((p.Folder + nb + suffix + ".skin", files[k])); skins++;
            }
            if (skins == 0) p.Problems.Add("The patch brings no .skin file for the model, so the game couldn't draw it.");

            // animations kept outside the model (Name0000-00.anim): the skin's own, or the game's, under the new name
            foreach (var (id, variation) in ExternalAnimations(files[host]))
            {
                var file = $"{hostBase}{id:D4}-{variation:D2}.anim";
                var from = Path.Combine(hostDir, file);
                byte[] ab = files.TryGetValue(from, out var a0) ? a0 : null;
                if (ab == null && client != null) { try { ab = client(from); } catch { } }
                if (ab == null) { p.Notes.Add($"Animation {id}-{variation} lives in {from}, which wasn't found; the model will stand still in that one."); continue; }
                p.Files.Add((p.Folder + $"{nb}{id:D4}-{variation:D2}.anim", ab));
            }
            foreach (var k in files.Keys.Where(k => !k.Equals(host, StringComparison.OrdinalIgnoreCase) && !k.EndsWith(".skin", StringComparison.OrdinalIgnoreCase) && !k.EndsWith(".blp", StringComparison.OrdinalIgnoreCase) && !k.EndsWith(".anim", StringComparison.OrdinalIgnoreCase)))
                p.Notes.Add("Not brought in: " + k);
            return p;
        }

        static (int count, int ofs) Arr(byte[] b, int at) => (BitConverter.ToInt32(b, at), BitConverter.ToInt32(b, at + 4));

        /// <summary>The file names of the model's type-0 (named) textures.</summary>
        public static List<string> NamedTextures(byte[] m2)
        {
            var res = new List<string>();
            var (tc, to) = Arr(m2, 0x50);
            for (int i = 0; i < tc && i < 256 && to > 0 && to + i * 16 + 16 <= m2.Length; i++)
            {
                int q = to + i * 16;
                if (BitConverter.ToUInt32(m2, q) != 0) continue;
                int len = BitConverter.ToInt32(m2, q + 8), ofs = BitConverter.ToInt32(m2, q + 12);
                if (len > 0 && ofs > 0 && ofs + len <= m2.Length) res.Add(Encoding.ASCII.GetString(m2, ofs, len).TrimEnd('\0'));
            }
            return res;
        }

        /// <summary>True when one of the model's textures is a creature skin (type 11–13: the display row names it).</summary>
        public static bool HasReplaceableSkin(byte[] m2)
        {
            var (tc, to) = Arr(m2, 0x50);
            for (int i = 0; i < tc && i < 256 && to > 0 && to + i * 16 + 16 <= m2.Length; i++)
            {
                uint type = BitConverter.ToUInt32(m2, to + i * 16);
                if (type >= 11 && type <= 13) return true;
            }
            return false;
        }

        /// <summary>
        /// The model with its named textures pointed elsewhere: each new name is written at the end of the file and the
        /// texture's (length, offset) is moved to it; every other byte stays where it was.
        /// </summary>
        public static byte[] RewriteTexturePaths(byte[] m2, Func<string, string> map)
        {
            var outp = new List<byte>(m2);
            var (tc, to) = Arr(m2, 0x50);
            for (int i = 0; i < tc && i < 256 && to > 0 && to + i * 16 + 16 <= m2.Length; i++)
            {
                int q = to + i * 16;
                if (BitConverter.ToUInt32(m2, q) != 0) continue;
                int len = BitConverter.ToInt32(m2, q + 8), ofs = BitConverter.ToInt32(m2, q + 12);
                if (len <= 0 || ofs <= 0 || ofs + len > m2.Length) continue;
                var cur = Encoding.ASCII.GetString(m2, ofs, len).TrimEnd('\0');
                var nn = map(cur);
                if (string.IsNullOrEmpty(nn) || nn == cur) continue;
                while (outp.Count % 16 != 0) outp.Add(0);
                int at = outp.Count;
                var bytes = Encoding.ASCII.GetBytes(nn);
                outp.AddRange(bytes); outp.Add(0);
                var arr = outp.ToArray();   // write the pointer into the copy
                BitConverter.TryWriteBytes(arr.AsSpan(q + 8), bytes.Length + 1);
                BitConverter.TryWriteBytes(arr.AsSpan(q + 12), at);
                outp = new List<byte>(arr);
            }
            return outp.ToArray();
        }

        /// <summary>Sequences whose keyframes live in a separate .anim file (not stored in the model, not an alias).</summary>
        public static List<(ushort id, ushort variation)> ExternalAnimations(byte[] m2)
        {
            var res = new List<(ushort, ushort)>();
            var (sn, so) = Arr(m2, 0x1C);
            for (int i = 0; i < sn && so > 0 && so + i * 64 + 64 <= m2.Length; i++)
            {
                int o = so + i * 64;
                uint flags = BitConverter.ToUInt32(m2, o + 12);
                if ((flags & 0x20) != 0 || (flags & 0x40) != 0) continue;
                var k = (BitConverter.ToUInt16(m2, o), BitConverter.ToUInt16(m2, o + 2));
                if (!res.Contains(k)) res.Add(k);
            }
            return res;
        }
    }
}
