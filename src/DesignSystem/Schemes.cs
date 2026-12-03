using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Studio.DesignSystem
{
    /// <summary>
    /// A theme: six anchor colours (page, surface, deep, second glow, accent, text) that the whole design system is
    /// re-coloured from, how strong the glow, glass, corners and ambient light are, the font and size, calm motion,
    /// and optional per-token colours ("every colour token"). Built-in themes are presets; people save their own.
    /// Plain C# (no WPF) so it can be tested, saved and shared as a small .acstheme file.
    /// </summary>
    public sealed class StudioScheme
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        /// <summary>The built-in theme this one started from ("Reset to preset" goes back to it).</summary>
        public string BasedOn { get; set; } = "andersian";
        public bool Custom { get; set; }

        public string Background { get; set; } = "#141113";
        public string Surface { get; set; } = "#1B1618";
        public string Deep { get; set; } = "#8E2B3A";
        public string Glow { get; set; } = "#C24A5C";
        public string Accent { get; set; } = "#F0B46A";
        public string Text { get; set; } = "#F3E9E4";

        /// <summary>Glow strength, 0 (none) to 2. 1 is the design's own.</summary>
        public double GlowStrength { get; set; } = 1;
        /// <summary>How opaque the glass panels are: 0.4 (see-through) to 2 (nearly solid).</summary>
        public double Glass { get; set; } = 1;
        /// <summary>Corner roundness: 0.25 (nearly square) to 1.75.</summary>
        public double Corners { get; set; } = 1;
        /// <summary>The drifting light and motes behind everything: 0 (off) to 1.5.</summary>
        public double Ambient { get; set; } = 1;
        /// <summary>Any installed font; empty = the design's (Segoe UI Variable).</summary>
        public string Font { get; set; } = "";
        /// <summary>Interface size, 0.8 to 1.5.</summary>
        public double UiScale { get; set; } = 1;
        /// <summary>No moving light, shimmer or breathing, whatever Windows says.</summary>
        public bool Calm { get; set; }
        /// <summary>Token → its colours in order ("#RRGGBB" or "#AARRGGBB", comma-separated for gradients). Applied last.</summary>
        public Dictionary<string, string> Overrides { get; set; } = new();

        [JsonIgnore] public bool IsDefault => !Custom && Id == "andersian";
        /// <summary>True when nothing differs from the compiled design (so the app can use it as is).</summary>
        [JsonIgnore] public bool IsStock => Same(this, Default) && Overrides.Count == 0 && GlowStrength == 1 && Glass == 1 && Corners == 1 && string.IsNullOrEmpty(Font);

        public StudioScheme Clone()
        {
            var c = (StudioScheme)MemberwiseClone();
            c.Overrides = new Dictionary<string, string>(Overrides);
            return c;
        }

        static bool Same(StudioScheme a, StudioScheme b) =>
            Eq(a.Background, b.Background) && Eq(a.Surface, b.Surface) && Eq(a.Deep, b.Deep) && Eq(a.Glow, b.Glow) && Eq(a.Accent, b.Accent) && Eq(a.Text, b.Text);
        static bool Eq(string x, string y) => string.Equals(x?.Trim(), y?.Trim(), StringComparison.OrdinalIgnoreCase);

        // ------------------------------------------------------------------------------------------------ built-in themes
        public static readonly StudioScheme Default = new() { Id = "andersian", Name = "Andersian", Description = "Dark maroon and amber, the AndersCraft crest colours. The default." };

        static StudioScheme P(string id, string name, string what, string bg, string surf, string deep, string glow, string accent, string text) =>
            new() { Id = id, Name = name, Description = what, BasedOn = id, Background = bg, Surface = surf, Deep = deep, Glow = glow, Accent = accent, Text = text };

        public static readonly IReadOnlyList<StudioScheme> All = new[]
        {
            Default,
            P("frostforge", "Frostforge", "Deep blue-black with frost and ice blue.", "#101214", "#161A1E", "#2A5081", "#4274B7", "#7ACAE7", "#E2EDF0"),
            P("verdant", "Verdant", "Deep forest green with old gold.", "#0F1211", "#151A18", "#235940", "#38805E", "#EAB830", "#F0EADC"),
            P("arcane", "Arcane", "Plum-black with violet and a magenta glow.", "#141115", "#1B171D", "#702F9B", "#9854C6", "#F2A8E3", "#F4E8F1"),
            P("emberforge", "Emberforge", "Char-black with crimson and forge orange.", "#121111", "#191717", "#972118", "#D5372C", "#FFAC82", "#F5E8E2"),
            P("obsidian", "Obsidian", "Neutral graphite with cyan and silver.", "#111213", "#17191B", "#345360", "#4F788A", "#8BCAD3", "#E4ECEE"),
            P("moonglade", "Moonglade", "Night teal with moonlit silver and a violet glow.", "#0E1314", "#141B1C", "#1F5E5B", "#6A5ACD", "#A8E0D2", "#E6F0EE"),
            P("felfire", "Felfire", "Black with fel green and sickly gold.", "#0C100B", "#121810", "#2E6B12", "#5FB01C", "#C6E64A", "#ECF3E0"),
            P("sunwell", "Sunwell", "Light: warm ivory, gold and a deep crimson. For bright rooms.", "#F6F1E7", "#FFFBF3", "#9A2436", "#C8405A", "#8A5A10", "#2A2019"),
            P("contrast", "High contrast", "Black, white and yellow, the strongest contrast.", "#000000", "#0E0E0E", "#1F4FB5", "#3C8CFF", "#FFE600", "#FFFFFF"),
        };

        public static StudioScheme ById(string id) => All.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase)) ?? Default;

        /// <summary>Keys whose colours are data, not decoration: the same in every theme (dark themes) or only darkened for light ones.</summary>
        public static readonly string[] Kept = { "Ok", "OkBg", "Bad", "BadBg", "Go", "GoHi", "Go.Gradient", "Color.Danger", "Color.Success", "Status.Danger", "Status.Success", "Marker.Ring", "Game.Tooltip", "Game.TooltipEdge", "Game.Gold", "Game.White", "Game.Grey", "Parchment", "Parchment.Ink", "Parchment.Head", "Viewer.TopColor", "Viewer.BottomColor", "Diff.Add", "Diff.Del", "Diff.ChgOld", "Diff.ChgNew" };
        /// <summary>Text that sits on an accent fill: black or white, whichever reads better.</summary>
        static readonly string[] Ink = { "AmberInk", "Color.AccentInk" };
        /// <summary>Panels whose see-through-ness the Glass setting changes.</summary>
        static readonly string[] GlassKeys = { "Card.Glass", "Fill.Bleed", "Fill.BleedHover", "Fill.Row", "Fill.RowHover", "Layer5", "Layer10", "Layer.5", "Layer.8", "Layer.10" };

        static readonly Regex Hex = new(@"#([0-9A-Fa-f]{8}|[0-9A-Fa-f]{6})\b", RegexOptions.Compiled);
        static readonly Regex Entry = new(@"<([\w.:]+)\s[^>]*?x:Key=""([^""]+)""[^>]*?(/?)>", RegexOptions.Compiled);

        [JsonIgnore] public bool IsLight => L(Background) > 0.5;

        /// <summary>The span of each keyed entry (its start tag to its end tag).</summary>
        public static List<(string key, int a, int b)> Spans(string xaml)
        {
            var res = new List<(string, int, int)>();
            foreach (Match m in Entry.Matches(xaml))
            {
                int end = m.Index + m.Length;
                if (m.Groups[3].Value != "/") { var close = "</" + m.Groups[1].Value + ">"; int c = xaml.IndexOf(close, end, StringComparison.Ordinal); if (c > 0) end = c + close.Length; }
                res.Add((m.Groups[2].Value, m.Index, end));
            }
            return res;
        }

        /// <summary>Every keyed colour token in a dictionary's XAML and its colours, in order (for the editor's "every token" list).</summary>
        public static List<(string key, List<string> colours)> Tokens(string xaml)
        {
            var res = new List<(string, List<string>)>();
            foreach (var (k, a, b) in Spans(xaml))
            {
                var cs = Hex.Matches(xaml.Substring(a, b - a)).Select(m => m.Value.ToUpperInvariant()).ToList();
                if (cs.Count > 0 && !res.Any(r => r.Item1 == k)) res.Add((k, cs));
            }
            return res;
        }

        /// <summary>The design system's XAML in this theme. The default theme returns it unchanged.</summary>
        public string Recolor(string xaml)
        {
            if (IsStock) return xaml;
            var spans = Spans(xaml);
            string KeyAt(int i) { foreach (var s in spans) if (i >= s.a && i < s.b) return s.key; return null; }
            bool light = IsLight;
            var (dh, ds, dl) = Hsl(Deep); var (_, _, accL) = Hsl(Accent);
            string inkOnAccent = Contrast(Rgb(Accent), (0, 0, 0)) >= Contrast(Rgb(Accent), (255, 255, 255)) ? "000000" : "FFFFFF";
            string onDeep = Contrast(Rgb(Deep), (255, 255, 255)) >= Contrast(Rgb(Deep), (0x1A, 0x14, 0x14)) ? "FFF6F2" : "1A1414";
            var outp = Hex.Replace(xaml, m =>
            {
                var key = KeyAt(m.Index);
                var hex = m.Groups[1].Value;
                string a = hex.Length == 8 ? hex.Substring(0, 2) : null, rgb = hex.Length == 8 ? hex.Substring(2) : hex;
                if (key != null && Kept.Contains(key)) return "#" + (light ? (a ?? "") + LightData(rgb, key) : hex);
                if (key != null && Ink.Contains(key)) return "#" + (a ?? "") + inkOnAccent;
                if (rgb.Equals("FFF6F2", StringComparison.OrdinalIgnoreCase)) return "#" + (a ?? "") + onDeep;   // text on the deep colour
                var mapped = MapHex(rgb, light, out bool overlay);
                if (overlay && a != null) a = ((byte)Math.Round(Convert.ToByte(a, 16) * 0.75)).ToString("X2");
                if (a != null && key != null && GlassKeys.Contains(key)) a = ((byte)Math.Clamp(Math.Round(Convert.ToByte(a, 16) * Glass), 0, 255)).ToString("X2");
                return "#" + (a ?? "") + mapped;
            });
            // glow strength: every soft glow's opacity
            if (GlowStrength != 1)
                outp = Regex.Replace(outp, @"(<DropShadowEffect\b[^>]*?\bOpacity="")([\d.]+)("")", m => m.Groups[1].Value + Math.Clamp(double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) * GlowStrength, 0, 1).ToString("0.###", CultureInfo.InvariantCulture) + m.Groups[3].Value);
            // corners: the radius tokens and the corners drawn in templates
            if (Corners != 1)
            {
                string R(string n) => Math.Max(0, Math.Round(double.Parse(n, CultureInfo.InvariantCulture) * Corners)).ToString(CultureInfo.InvariantCulture);
                outp = Regex.Replace(outp, @"(<CornerRadius x:Key=""[^""]+"">)([\d.]+)(</CornerRadius>)", m => m.Groups[1].Value + (m.Groups[2].Value == "999" ? "999" : R(m.Groups[2].Value)) + m.Groups[3].Value);
                outp = Regex.Replace(outp, @"(CornerRadius="")(\d+(?:\.\d+)?)("")", m => m.Groups[1].Value + R(m.Groups[2].Value) + m.Groups[3].Value);
            }
            // the font
            if (!string.IsNullOrWhiteSpace(Font))
            {
                var f = Regex.Replace(Font, @"[<>&""]", "").Trim();
                outp = Regex.Replace(outp, @"(<FontFamily x:Key=""UiFont"">)[^<]*(</FontFamily>)", m => m.Groups[1].Value + f + ", Segoe UI" + m.Groups[2].Value);
            }
            // the person's own colours for single tokens, last
            foreach (var (k, v) in Overrides)
            {
                var want = v.Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(Norm).Where(x => x != null).ToList();
                if (want.Count == 0) continue;
                var s = Spans(outp).FirstOrDefault(x => x.key == k);
                if (s.key == null) continue;
                int n = 0;
                var piece = Hex.Replace(outp.Substring(s.a, s.b - s.a), m => n < want.Count ? want[n++] : m.Value);
                outp = outp.Substring(0, s.a) + piece + outp.Substring(s.b);
            }
            return outp;
        }

        /// <summary>A colour as "#RRGGBB" / "#AARRGGBB" upper case, or null when it isn't one.</summary>
        public static string Norm(string c)
        {
            c = (c ?? "").Trim();
            if (!c.StartsWith("#")) c = "#" + c;
            return Regex.IsMatch(c, @"^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$") ? c.ToUpperInvariant() : null;
        }

        // the design's own anchors (Andersian)
        static readonly (double h, double s, double l) A0Bg = Hsl(Default.Background), A0Surf = Hsl(Default.Surface), A0Deep = Hsl(Default.Deep), A0Glow = Hsl(Default.Glow), A0Acc = Hsl(Default.Accent), A0Text = Hsl(Default.Text);

        /// <summary>One colour (RRGGBB) moved from the design's anchors to this theme's. Overlay = a white glaze turned dark for a light theme.</summary>
        string MapHex(string rgb, bool light, out bool overlay)
        {
            overlay = false;
            var (r, g, b) = Rgb("#" + rgb);
            var (h, s, l) = Hsl((r, g, b));
            if (r == g && g == b)
            {
                // greys: white glazes and light text; in a light theme they become dark glazes and dark text
                if (light && l > 0.5) { overlay = true; return "000000"; }
                return rgb.ToUpperInvariant();
            }
            (double h, double s, double l) from, to;
            if (l >= 0.82 && s < 0.9) { from = A0Text; to = Hsl(Text); }                                // text and near-white tints
            else if (l < 0.16 || s < 0.22)
            {
                // the page and its surfaces: lightness runs from the page anchor to the surface anchor and beyond
                var bg = Hsl(Background); var sf = Hsl(Surface);
                double t = (l - A0Bg.l) / Math.Max(0.001, A0Surf.l - A0Bg.l);
                double nl = bg.l + t * (sf.l - bg.l);
                double nh = bg.h + (sf.h - bg.h) * Math.Clamp(t, 0, 1), nsat = Math.Clamp(bg.s + (sf.s - bg.s) * Math.Clamp(t, 0, 1), 0, 1);
                return Hex6(FromHsl(nh, nsat, Math.Clamp(nl, 0, 1)));
            }
            else if ((h >= 300 || h < 12) && l < 0.45) { from = A0Deep; to = Hsl(Deep); }
            else if (h >= 300 || h < 12) { from = A0Glow; to = Hsl(Glow); }
            else if (h < 70) { from = A0Acc; to = Hsl(Accent); }
            else return rgb.ToUpperInvariant();
            double nh2 = ((to.h + (h - from.h)) % 360 + 360) % 360;
            double ns2 = from.s < 0.01 ? to.s : Math.Clamp(s * to.s / from.s, 0, 1);
            double nl2 = Math.Clamp(l + (to.l - from.l), 0, 1);
            if (light && l >= 0.7) nl2 = Math.Min(nl2, to.l);   // bright tinted text (selection, titles) is drawn no lighter than its anchor on a light page
            if (light && l < 0.25) nl2 = 0.9 - l * 0.3;   // dark tinted backgrounds (callouts, chips) become light tints on a light page
            return Hex6(FromHsl(nh2, ns2, nl2));
        }

        /// <summary>Data colours on a light page: text colours darker, their tinted backgrounds lighter.</summary>
        static string LightData(string rgb, string key)
        {
            if (key.StartsWith("Game.") || key.StartsWith("Parchment") || key.StartsWith("Viewer.") || key == "Marker.Ring") return rgb;
            var (h, s, l) = Hsl(Rgb("#" + rgb));
            double nl = l < 0.35 ? 0.9 : 0.32;   // dark tints → light tints; light text → dark text
            return Hex6(FromHsl(h, Math.Min(1, s * 1.1), nl));
        }

        // ------------------------------------------------------------------------------------------------ guardrails
        public sealed class Problem { public string Text; public bool Serious; }

        /// <summary>Readability checks (WCAG): text, muted text and the accent on the page and surfaces; text on buttons.</summary>
        public List<Problem> Check()
        {
            var res = new List<Problem>();
            foreach (var c in new[] { Background, Surface, Deep, Glow, Accent, Text })
                if (Norm(c) == null) { res.Add(new Problem { Text = $"\"{c}\" isn't a colour (use #RRGGBB).", Serious = true }); return res; }
            var bg = Rgb(Background); var sf = Rgb(Surface); var tx = Rgb(Text);
            double ct = Math.Min(Contrast(tx, bg), Contrast(tx, sf));
            if (ct < 4.5) res.Add(new Problem { Text = $"Text on the page is hard to read ({ct:0.0}:1; at least 4.5:1, ideally 7:1).", Serious = true });
            else if (ct < 7) res.Add(new Problem { Text = $"Text on the page is readable but soft ({ct:0.0}:1; 7:1 is best)." });
            var muted = Blend(tx, bg, 0.6);
            double cm = Contrast(muted, bg);
            if (cm < 4.5) res.Add(new Problem { Text = $"Hints and secondary text are hard to read ({cm:0.0}:1; at least 4.5:1). Make the text colour stronger.", Serious = cm < 3 });
            double ca = Contrast(Rgb(Accent), bg);
            if (ca < 3) res.Add(new Problem { Text = $"The accent barely stands out from the page ({ca:0.0}:1; at least 3:1).", Serious = true });
            else if (ca < 4.5) res.Add(new Problem { Text = $"Small accent labels are hard to read ({ca:0.0}:1; 4.5:1 for small text)." });
            double cd = Math.Max(Contrast(Rgb(Deep), (255, 255, 255)), Contrast(Rgb(Deep), (0x1A, 0x14, 0x14)));
            if (cd < 4.5) res.Add(new Problem { Text = $"Button labels on the deep colour are hard to read ({cd:0.0}:1). Make the deep colour darker or lighter." });
            return res;
        }

        // ------------------------------------------------------------------------------------------------ files
        static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

        /// <summary>A theme as a small shareable file (.acstheme): the format marker, then the theme.</summary>
        public string Export() => JsonSerializer.Serialize(new ThemeFile { Theme = this }, Json);

        /// <summary>Reads a shared theme. It always comes back as a custom theme with colours checked; null when it isn't one.</summary>
        public static StudioScheme Import(string text, out string why)
        {
            why = null;
            try
            {
                var f = JsonSerializer.Deserialize<ThemeFile>(text, Json);
                if (f?.Format != ThemeFile.Marker || f.Theme == null) { why = "That isn't an AndersCraft Studio theme file."; return null; }
                var t = f.Theme.Sanitized();
                t.Custom = true;
                if (string.IsNullOrWhiteSpace(t.Name)) t.Name = "Imported theme";
                return t;
            }
            catch (JsonException) { why = "That file couldn't be read as a theme."; return null; }
        }

        /// <summary>Keeps every value in range and every colour well-formed (anything odd falls back to the preset's).</summary>
        public StudioScheme Sanitized()
        {
            var t = Clone();
            var p = ById(BasedOn);
            t.Background = Norm(t.Background)?.Substring(0, 7) ?? p.Background; t.Surface = Norm(t.Surface)?.Substring(0, 7) ?? p.Surface;
            t.Deep = Norm(t.Deep)?.Substring(0, 7) ?? p.Deep; t.Glow = Norm(t.Glow)?.Substring(0, 7) ?? p.Glow;
            t.Accent = Norm(t.Accent)?.Substring(0, 7) ?? p.Accent; t.Text = Norm(t.Text)?.Substring(0, 7) ?? p.Text;
            t.GlowStrength = Math.Clamp(t.GlowStrength, 0, 2); t.Glass = Math.Clamp(t.Glass, 0.4, 2); t.Corners = Math.Clamp(t.Corners, 0.25, 1.75);
            t.Ambient = Math.Clamp(t.Ambient, 0, 1.5); t.UiScale = Math.Clamp(t.UiScale, 0.8, 1.5);
            t.Name = (t.Name ?? "").Trim(); if (t.Name.Length > 40) t.Name = t.Name.Substring(0, 40);
            t.Font = Regex.Replace(t.Font ?? "", @"[^\w \-]", "").Trim();
            t.Overrides = (t.Overrides ?? new()).Where(kv => Regex.IsMatch(kv.Key ?? "", @"^[\w.]{1,60}$")).Select(kv => (kv.Key, string.Join(",", (kv.Value ?? "").Split(',').Select(Norm).Where(x => x != null).Take(8))))
                .Where(kv => kv.Item2.Length > 0).ToDictionary(kv => kv.Key, kv => kv.Item2);
            return t;
        }

        public sealed class ThemeFile
        {
            public const string Marker = "anderscraft-studio-theme/1";
            public string Format { get; set; } = Marker;
            public StudioScheme Theme { get; set; }
        }

        // ------------------------------------------------------------------------------------------------ colour maths
        /// <summary>The default palette's page, panel, deep and accent colours of this theme (its swatches).</summary>
        [JsonIgnore] public (byte r, byte g, byte b)[] Swatches => new[] { Rgb(Background), Rgb(Surface), Rgb(Deep), Rgb(Accent) };

        public static (byte r, byte g, byte b) Rgb(string hex)
        {
            hex = (Norm(hex) ?? "#000000").Substring(1); if (hex.Length == 8) hex = hex.Substring(2);
            return (Convert.ToByte(hex.Substring(0, 2), 16), Convert.ToByte(hex.Substring(2, 2), 16), Convert.ToByte(hex.Substring(4, 2), 16));
        }
        public static string Hex6((byte r, byte g, byte b) c) => $"{c.r:X2}{c.g:X2}{c.b:X2}";
        static double L(string hex) => Hsl(hex).l;
        static (double h, double s, double l) Hsl(string hex) => Hsl(Rgb(hex));
        public static (double h, double s, double l) Hsl((byte r, byte g, byte b) c)
        {
            double r = c.r / 255.0, g = c.g / 255.0, b = c.b / 255.0, max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            double l = (max + min) / 2, h = 0, s = 0;
            if (max == min) return (0, 0, l);
            double d = max - min;
            s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            if (max == r) h = (g - b) / d + (g < b ? 6 : 0); else if (max == g) h = (b - r) / d + 2; else h = (r - g) / d + 4;
            return (h * 60, s, l);
        }
        public static (byte r, byte g, byte b) FromHsl(double h, double s, double l)
        {
            double C(double p, double q, double t) { if (t < 0) t += 1; if (t > 1) t -= 1; return t < 1 / 6.0 ? p + (q - p) * 6 * t : t < 0.5 ? q : t < 2 / 3.0 ? p + (q - p) * (2 / 3.0 - t) * 6 : p; }
            byte B(double v) => (byte)Math.Clamp(Math.Round(v * 255), 0, 255);
            if (s <= 0) return (B(l), B(l), B(l));
            double q2 = l < 0.5 ? l * (1 + s) : l + s - l * s, p2 = 2 * l - q2, hh = (((h % 360) + 360) % 360) / 360;
            return (B(C(p2, q2, hh + 1 / 3.0)), B(C(p2, q2, hh)), B(C(p2, q2, hh - 1 / 3.0)));
        }
        static (byte, byte, byte) Blend((byte r, byte g, byte b) top, (byte r, byte g, byte b) under, double a) =>
            ((byte)Math.Round(top.r * a + under.r * (1 - a)), (byte)Math.Round(top.g * a + under.g * (1 - a)), (byte)Math.Round(top.b * a + under.b * (1 - a)));

        /// <summary>WCAG contrast ratio of two opaque colours.</summary>
        public static double Contrast((byte r, byte g, byte b) x, (byte r, byte g, byte b) y)
        {
            double Lu((byte r, byte g, byte b) c) { double f(byte v) { double s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); } return 0.2126 * f(c.r) + 0.7152 * f(c.g) + 0.0722 * f(c.b); }
            double a = Lu(x), b = Lu(y);
            return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
        }
    }

    /// <summary>
    /// The person's themes: which one is active and the ones they saved. Kept in themes.json next to Studio's settings.
    /// </summary>
    public sealed class ThemeStore
    {
        public string Active { get; set; } = "andersian";
        public List<StudioScheme> Saved { get; set; } = new();

        [JsonIgnore] public string Path { get; private set; }
        static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

        public static ThemeStore Load(string path)
        {
            ThemeStore s = null;
            try { if (File.Exists(path)) s = JsonSerializer.Deserialize<ThemeStore>(File.ReadAllText(path), Json); } catch { }
            s ??= new ThemeStore();
            s.Path = path;
            s.Saved = (s.Saved ?? new()).Where(t => t != null).Select(t => { var c = t.Sanitized(); c.Custom = true; if (string.IsNullOrEmpty(c.Id)) c.Id = NewId(); return c; }).ToList();
            return s;
        }

        public void Save()
        {
            if (Path == null) return;
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path));
            var tmp = Path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, Path, true);
        }

        /// <summary>Every theme to pick from: the built-in ones, then the person's own.</summary>
        [JsonIgnore] public IEnumerable<StudioScheme> All => StudioScheme.All.Concat(Saved);

        public StudioScheme Find(string id) => Saved.FirstOrDefault(t => t.Id == id) ?? StudioScheme.All.FirstOrDefault(t => t.Id == id);
        [JsonIgnore] public StudioScheme Current => Find(Active) ?? StudioScheme.Default;

        public static string NewId() => "custom-" + Guid.NewGuid().ToString("N").Substring(0, 10);

        /// <summary>A copy of any theme, saved as the person's own (named "… copy").</summary>
        public StudioScheme Duplicate(StudioScheme t, string name = null)
        {
            var c = t.Clone();
            c.Id = NewId(); c.Custom = true; c.BasedOn = t.Custom ? t.BasedOn : t.Id;
            c.Name = UniqueName(name ?? (t.Name + " copy"));
            Saved.Add(c);
            return c;
        }

        public string UniqueName(string name)
        {
            name = string.IsNullOrWhiteSpace(name) ? "My theme" : name.Trim();
            var n = name; int i = 2;
            while (All.Any(t => string.Equals(t.Name, n, StringComparison.OrdinalIgnoreCase))) n = $"{name} {i++}";
            return n;
        }

        /// <summary>A name no other theme has, ignoring the theme <paramref name="exceptId"/> (the one being renamed).</summary>
        public string UniqueNameFor(string name, string exceptId)
        {
            name = string.IsNullOrWhiteSpace(name) ? "My theme" : name.Trim();
            var n = name; int i = 2;
            while (All.Any(t => t.Id != exceptId && string.Equals(t.Name, n, StringComparison.OrdinalIgnoreCase))) n = $"{name} {i++}";
            return n;
        }

        /// <summary>Stores a theme (new or edited) as the person's own.</summary>
        public void Put(StudioScheme t)
        {
            t = t.Sanitized(); t.Custom = true;
            if (string.IsNullOrEmpty(t.Id) || StudioScheme.All.Any(b => b.Id == t.Id)) t.Id = NewId();
            var i = Saved.FindIndex(x => x.Id == t.Id);
            if (i >= 0) Saved[i] = t; else Saved.Add(t);
        }

        public bool Delete(string id)
        {
            int n = Saved.RemoveAll(t => t.Id == id);
            if (Active == id) Active = StudioScheme.Default.Id;
            return n > 0;
        }

        /// <summary>Puts a custom theme's colours and settings back to the built-in theme it came from (keeps its name).</summary>
        public StudioScheme ResetToPreset(StudioScheme t)
        {
            var p = StudioScheme.ById(t.BasedOn).Clone();
            p.Id = t.Id; p.Name = t.Name; p.Custom = true; p.BasedOn = t.BasedOn; p.Description = t.Description;
            return p;
        }
    }
}
