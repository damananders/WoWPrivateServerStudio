using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Studio.DesignSystem;

namespace AndersCraftStudio.Tests
{
    /// <summary>Themes: every built-in one resolves every token and stays readable; custom themes save, share and reset.</summary>
    static class SchemeTests
    {
        static string Root()
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "src", "AndersCraftStudio.sln"))) return d.FullName;
            throw new InvalidOperationException("Repository root not found.");
        }
        static string Ds => File.ReadAllText(Path.Combine(Root(), "src", "DesignSystem", "StudioDesignSystem.xaml"));
        static string Tokens => File.ReadAllText(Path.Combine(Root(), "src", "DesignSystem", "Tokens.xaml"));

        static Dictionary<string, string> Colours(string xaml)
        {
            var d = new Dictionary<string, string>();
            foreach (Match m in Regex.Matches(xaml, @"<Color x:Key=""([^""]+)"">(#[0-9A-Fa-f]{6,8})</Color>")) d[m.Groups[1].Value] = m.Groups[2].Value;
            foreach (Match m in Regex.Matches(xaml, @"<SolidColorBrush x:Key=""([^""]+)"" Color=""(#[0-9A-Fa-f]{6,8})""")) d[m.Groups[1].Value] = m.Groups[2].Value;
            return d;
        }

        [Test] static void Every_built_in_theme_resolves_every_token_and_stays_readable()
        {
            var ds0 = Ds; var t0 = Tokens;
            int keys0 = Regex.Matches(ds0, "x:Key=").Count + Regex.Matches(t0, "x:Key=").Count;
            A.True(StudioScheme.All.Count >= 8, "at least 8 built-in themes");
            A.Eq("andersian", StudioScheme.All[0].Id); A.True(StudioScheme.ById("nope").IsDefault, "unknown id → default");
            A.True(StudioScheme.Default.IsStock, "the default is the compiled design");
            A.Eq(t0, StudioScheme.Default.Recolor(t0), "the default changes nothing");
            A.True(StudioScheme.All.Any(s => s.IsLight), "a light theme");
            var c0 = Colours(ds0).Concat(Colours(t0)).GroupBy(kv => kv.Key).ToDictionary(g => g.Key, g => g.First().Value);
            foreach (var s in StudioScheme.All.Where(x => !x.IsDefault))
            {
                var ds = s.Recolor(ds0); var t = s.Recolor(t0);
                A.Eq(keys0, Regex.Matches(ds, "x:Key=").Count + Regex.Matches(t, "x:Key=").Count, s.Name + ": every token still there");
                foreach (Match m in Regex.Matches(ds + t, @"#[0-9A-Fa-f]+\b")) A.True(m.Length == 7 || m.Length == 9, s.Name + ": well-formed colour " + m.Value);
                var c = Colours(ds).Concat(Colours(t)).GroupBy(kv => kv.Key).ToDictionary(g => g.Key, g => g.First().Value);
                if (!s.IsLight) foreach (var k in StudioScheme.Kept.Where(c0.ContainsKey)) A.Eq(c0[k], c[k], s.Name + ": data colour " + k + " kept");
                foreach (var k in new[] { "Bg", "Maroon", "Amber", "Color.Accent", "Color.Canvas", "Crest.Rim", "Glow.MaroonColor", "Glow.AmberColor" })
                    A.True(c0[k] != c[k], s.Name + ": " + k + " follows the theme");
                A.False(s.Check().Any(p => p.Serious), s.Name + ": readable: " + string.Join(" | ", s.Check().Select(p => p.Text)));
            }
        }

        [Test] static void Theme_settings_reach_the_design()
        {
            var t = StudioScheme.ById("frostforge").Clone();
            t.GlowStrength = 0.5; t.Corners = 0.5; t.Font = "Consolas"; t.Glass = 1.5;
            t.Overrides["Text.Magic"] = "#112233,#445566,#778899";
            var ds = t.Recolor(Ds); var tk = t.Recolor(Tokens);
            A.Contains(ds, @"<CornerRadius x:Key=""Radius.Card"">8</CornerRadius>");
            A.Contains(ds, @"<FontFamily x:Key=""UiFont"">Consolas, Segoe UI</FontFamily>");
            var magic = StudioScheme.Tokens(tk).First(x => x.key == "Text.Magic").colours;
            A.True(magic.SequenceEqual(new[] { "#112233", "#445566", "#778899" }), "token override: " + string.Join(",", magic));
            var glow = Regex.Match(Ds, @"<DropShadowEffect x:Key=""Glow.Accent""[^>]*Opacity=""([\d.]+)""").Groups[1].Value;
            var glow2 = Regex.Match(ds, @"<DropShadowEffect x:Key=""Glow.Accent""[^>]*Opacity=""([\d.]+)""").Groups[1].Value;
            A.Eq(double.Parse(glow, CultureInfo.InvariantCulture) * 0.5, double.Parse(glow2, CultureInfo.InvariantCulture), "glow strength");
            // a light theme turns the white glazes dark and keeps text readable on accents
            var sun = StudioScheme.ById("sunwell");
            var cs = Colours(sun.Recolor(Ds));
            A.True(cs["Layer10"].EndsWith("000000"), "glaze turned dark: " + cs["Layer10"]);
        }

        [Test] static void A_custom_theme_round_trips_through_export_and_import()
        {
            var t = StudioScheme.ById("arcane").Clone();
            t.Custom = true; t.Name = "Night Market"; t.Accent = "#33CCAA"; t.Ambient = 0.4; t.UiScale = 1.2; t.Calm = true;
            t.Overrides["Bleed.Accent"] = "#7033CCAA,#38C24A5C,#00C24A5C";
            var text = t.Export();
            A.Contains(text, "anderscraft-studio-theme/1");
            var back = StudioScheme.Import(text, out var why);
            A.True(back != null, "imported: " + why);
            A.Eq("Night Market", back.Name); A.Eq("#33CCAA", back.Accent); A.Eq(0.4, back.Ambient); A.Eq(1.2, back.UiScale); A.True(back.Calm && back.Custom, "flags");
            A.Eq("#7033CCAA,#38C24A5C,#00C24A5C", back.Overrides["Bleed.Accent"]);
            A.True(StudioScheme.Import("{\"hello\":1}", out why) == null && why != null, "not a theme");
            A.True(StudioScheme.Import("not json", out why) == null, "not json");
            // odd values are clamped / dropped
            var odd = StudioScheme.Import(text.Replace("\"#33CCAA\"", "\"red\"").Replace("1.2", "9"), out _);
            A.Eq(StudioScheme.ById("arcane").Accent, odd.Accent, "bad colour falls back to the preset"); A.Eq(1.5, odd.UiScale, "size clamped");
        }

        [Test] static void The_store_saves_renames_deletes_and_resets_themes()
        {
            var path = Path.Combine(Path.GetTempPath(), "studio_test_themes_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var s = ThemeStore.Load(path);
                A.Eq("andersian", s.Current.Id);
                var mine = s.Duplicate(StudioScheme.ById("verdant"));
                A.True(mine.Custom && mine.Name == "Verdant copy" && mine.BasedOn == "verdant", "duplicate");
                mine.Deep = "#123456"; mine.Name = "Forest"; s.Put(mine); s.Active = mine.Id; s.Save();
                var again = ThemeStore.Load(path);
                A.Eq(mine.Id, again.Current.Id); A.Eq("#123456", again.Current.Deep); A.Eq("Forest", again.Current.Name);
                A.Eq("Forest 2", again.UniqueName("Forest"));
                A.Eq("Forest", again.UniqueNameFor("Forest", mine.Id), "renaming keeps its own name");
                var reset = again.ResetToPreset(again.Current);
                A.Eq(StudioScheme.ById("verdant").Deep, reset.Deep); A.Eq("Forest", reset.Name);
                A.True(again.Delete(mine.Id) && again.Active == "andersian", "delete falls back to the default");
                A.False(again.Delete("verdant"), "built-in themes can't be deleted");
            }
            finally { try { File.Delete(path); } catch { } }
        }

        [Test] static void The_contrast_guard_fires()
        {
            var t = StudioScheme.Default.Clone();
            A.False(t.Check().Any(), "the default is fine");
            t.Text = "#3A3030";
            A.True(t.Check().Any(p => p.Serious && p.Text.Contains("Text on the page")), "dark text on a dark page");
            t = StudioScheme.Default.Clone(); t.Accent = "#2A2020";
            A.True(t.Check().Any(p => p.Text.Contains("accent")), "accent that doesn't stand out");
            t = StudioScheme.Default.Clone(); t.Background = "nonsense";
            A.True(t.Check().Any(p => p.Serious && p.Text.Contains("isn't a colour")), "not a colour");
        }
    }
}
