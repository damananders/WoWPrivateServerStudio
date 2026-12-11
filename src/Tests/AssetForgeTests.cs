using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AndersCraftStudio.Core;

namespace AndersCraftStudio.Tests
{
    /// <summary>The Asset Forge link: finding forge.exe, reading its overlays, staged skins and morph list, the checks Studio may
    /// run itself, and turning a skin into a model of its own (new paths, texture pointers moved, .anim files carried).</summary>
    static class AssetForgeTests
    {
        static string Temp() { var d = Path.Combine(Path.GetTempPath(), "studio_af_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(d); return d; }

        /// <summary>A tiny MD20 header: one named texture, one creature-skin texture, and three sequences (in the model, in an .anim file, an alias).</summary>
        static byte[] FakeM2(string namedTexture)
        {
            var b = new byte[0x200];
            Encoding.ASCII.GetBytes("MD20").CopyTo(b, 0); BitConverter.TryWriteBytes(b.AsSpan(4), 264u);
            // sequences at 0x100: (id, variation, flags)
            BitConverter.TryWriteBytes(b.AsSpan(0x1C), 3); BitConverter.TryWriteBytes(b.AsSpan(0x20), 0x100);
            (ushort id, ushort v, uint f)[] seqs = { (0, 0, 0x20), (4, 0, 0), (5, 0, 0x40) };
            for (int i = 0; i < seqs.Length; i++) { int o = 0x100 + i * 64; BitConverter.TryWriteBytes(b.AsSpan(o), seqs[i].id); BitConverter.TryWriteBytes(b.AsSpan(o + 2), seqs[i].v); BitConverter.TryWriteBytes(b.AsSpan(o + 12), seqs[i].f); }
            // textures at 0x1C0: type 0 (named), type 11 (creature skin); the name lives at 0x1E0
            BitConverter.TryWriteBytes(b.AsSpan(0x50), 2); BitConverter.TryWriteBytes(b.AsSpan(0x54), 0x1C0);
            var name = Encoding.ASCII.GetBytes(namedTexture);
            BitConverter.TryWriteBytes(b.AsSpan(0x1C0), 0u); BitConverter.TryWriteBytes(b.AsSpan(0x1C8), name.Length + 1); BitConverter.TryWriteBytes(b.AsSpan(0x1CC), 0x1E0);
            Array.Resize(ref b, Math.Max(b.Length, 0x1E0 + name.Length + 1)); name.CopyTo(b, 0x1E0);
            BitConverter.TryWriteBytes(b.AsSpan(0x1D0), 11u);
            return b;
        }

        [Test] static void A_skin_becomes_a_model_of_its_own()
        {
            var m2 = FakeM2(@"Creature\Host\Cloak.blp");
            var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
            {
                [@"Creature\Host\Host.m2"] = m2,
                [@"Creature\Host\Host00.skin"] = new byte[] { 1 },
                [@"Creature\Host\Host01.skin"] = new byte[] { 2 },
                [@"Creature\Host\Cloak.blp"] = new byte[] { 3 },
                [@"Creature\Host\HostSkin_Ghost.blp"] = new byte[] { 4 },
                [@"Creature\Host\HostSkin.blp"] = new byte[] { 5 },
            };
            var asked = new List<string>();
            var p = SkinImport.Build("Test Guy", files, path => { asked.Add(path); return path.EndsWith("Host0004-00.anim", StringComparison.OrdinalIgnoreCase) ? new byte[] { 6 } : null; });
            A.True(p.Ok, "plan ok: " + string.Join(" ", p.Problems));
            A.Eq(@"Creature\AF_TestGuy\AF_TestGuy.m2", p.ModelPath);
            var byPath = p.Files.ToDictionary(f => f.path, f => f.data, StringComparer.OrdinalIgnoreCase);
            foreach (var want in new[] { @"Creature\AF_TestGuy\AF_TestGuy00.skin", @"Creature\AF_TestGuy\AF_TestGuy01.skin", @"Creature\AF_TestGuy\AF_TestGuy_Cloak.blp", @"Creature\AF_TestGuy\AF_TestGuy.blp", @"Creature\AF_TestGuy\AF_TestGuy0004-00.anim" })
                A.True(byPath.ContainsKey(want), "file " + want);
            A.Eq(5, (int)byPath[@"Creature\AF_TestGuy\AF_TestGuy.blp"][0]);   // the skin texture, not the ghost one
            A.True(p.TextureVariations.SequenceEqual(new[] { "AF_TestGuy" }), "the display names the new skin texture");
            A.False(p.Files.Any(f => f.path.StartsWith(@"Creature\Host\", StringComparison.OrdinalIgnoreCase)), "nothing of the game's is replaced");
            A.False(asked.Any(a => a.Contains("0005")), "an alias needs no .anim file");
            // the model now names its own copy, and the rest of the file is unchanged
            var nm = byPath[p.ModelPath];
            A.True(SkinImport.NamedTextures(nm).SequenceEqual(new[] { @"Creature\AF_TestGuy\AF_TestGuy_Cloak.blp" }), "texture pointer moved: " + string.Join(",", SkinImport.NamedTextures(nm)));
            A.True(nm.AsSpan(0, 0x1C0).SequenceEqual(m2.AsSpan(0, 0x1C0)), "header and sequences untouched");
            A.True(SkinImport.HasReplaceableSkin(nm), "creature skin slot kept");
        }

        [Test] static void A_skin_without_a_model_or_skin_file_is_refused()
        {
            A.False(SkinImport.Build("x", new Dictionary<string, byte[]> { [@"Creature\A\A.blp"] = new byte[1] }).Ok, "no model");
            var noSkin = SkinImport.Build("x", new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase) { [@"Creature\A\A.m2"] = FakeM2(@"Creature\A\T.blp"), [@"Creature\A\S.blp"] = new byte[1] });
            A.True(noSkin.Problems.Any(x => x.Contains(".skin")), "no .skin file");
        }

        [Test] static void Overlays_staged_skins_and_the_morph_list_are_read()
        {
            var root = Temp();
            try
            {
                // overlays
                var ov = Path.Combine(root, "overlays");
                void Man(string id, string label, string game, bool restored, string inGame, params string[] rels)
                {
                    var d = Path.Combine(ov, id); Directory.CreateDirectory(d);
                    var files = string.Join(",", rels.Select(r => $"{{\"Rel\":\"{r.Replace("\\", "\\\\")}\",\"Added\":true}}"));
                    File.WriteAllText(Path.Combine(d, "manifest.json"), $"{{\"Id\":\"{id}\",\"Label\":\"{label}\",\"GameRoot\":\"{game.Replace("\\", "\\\\")}\",\"Applied\":\"2026-12-10T12:00:00\",\"Restored\":{(restored ? "true" : "false")},\"InGame\":{(inGame == null ? "null" : "\"" + inGame + "\"")},\"Files\":[{files}]}}");
                }
                Man("a", "dart on wow-humanmalepirateswashbuckler", @"C:\Game\Data", false, null, "patch-B.MPQ");
                Man("b", "maya on wow-humanfemalewarriorlight", @"C:\Game\Data\", true, "ok", "patch-P.MPQ");
                Man("c", "vito on gator", @"C:\Other", false, "ok", @"pc\x.sds");
                Directory.CreateDirectory(Path.Combine(ov, "broken")); File.WriteAllText(Path.Combine(ov, "broken", "manifest.json"), "{ not json");
                var all = ForgeOverlays.List(ov);
                A.Eq(3, all.Count);
                var mine = ForgeOverlays.ForClient(all, @"C:\Game\Data");
                A.Eq(2, mine.Count);
                A.Eq("a", ForgeOverlays.Holding(mine, "patch-b.mpq")?.Id);
                A.True(ForgeOverlays.Holding(mine, "patch-P.MPQ") == null, "a restored overlay holds nothing");
                var a = mine.First(m => m.Id == "a");
                A.Eq("Dart", a.Name); A.Eq("applied", a.Kind); A.Contains(a.Status, "not checked in game");

                // a staged WoW skin
                var st = Path.Combine(root, "staged", "dart-on-wow-humanmalepirateswashbuckler");
                Directory.CreateDirectory(Path.Combine(st, "game"));
                File.WriteAllBytes(Path.Combine(st, "game", "patch-B.MPQ"), new byte[16]);
                File.WriteAllLines(Path.Combine(st, "skin.txt"), new[] { "label: Dart", "target: wow", "staged: 2026-12-10T19:10:38",
                    @"Creature\HumanMalePirateSwashbuckler\HumanMalePirateSwashbuckler.m2: new mesh 743 vertices, 633 triangles in 1 piece(s) (max 53 bones each), 2 LOD .skin(s); texture 1024x1024 into 5 skin(s); displays 129,794,796" });
                Directory.CreateDirectory(Path.Combine(root, "staged", "masterchief-on-gator"));
                var skins = ForgeStaged.List(Path.Combine(root, "staged"));
                A.Eq(1, skins.Count);
                var s = skins[0];
                A.Eq("Dart", s.Name); A.Eq(@"Creature\HumanMalePirateSwashbuckler\HumanMalePirateSwashbuckler.m2", s.HostModel);
                A.True(s.DisplayIds.SequenceEqual(new long[] { 129, 794, 796 }), "display ids"); A.Eq("patch-B.MPQ", s.PatchFile);

                // the morph list
                var md = "# WoW skins\n\n| .morph | Skin | Host model | Patch | Overlay id |\n|---|---|---|---|---|\n| 129 | Dart (LoD) | HumanMalePirateSwashbuckler | patch-B | 20261210-120645-dart |\n| 4680 | Bartz | HighElf\\HighElfMale_Warrior | patch-N | x |\n";
                var morphs = ForgeCatalog.Parse(md);
                A.Eq(2, morphs.Count); A.Eq(129L, morphs[0].DisplayId); A.Eq("Dart (LoD)", morphs[0].Skin); A.Eq("patch-N", morphs[1].Patch);
            }
            finally { try { Directory.Delete(root, true); } catch { } }
        }

        [Test] static void Studio_runs_only_Asset_Forges_checks_itself()
        {
            var nowhere = Path.Combine(Path.GetTempPath(), "no_forge_here.exe");
            // commands that change files are refused before anything starts
            A.Throws(() => ForgeTool.Run(nowhere, new[] { "skin", "--to", "wow:X", "--apply" }), "skin");
            A.Throws(() => ForgeTool.Run(nowhere, new[] { "overlay", "apply", "dir" }, personAsked: true), "overlay apply stays in Asset Forge");
            A.Throws(() => ForgeTool.Run(nowhere, new[] { "wow-dbc-unrow", "a", "b", "c=1" }), "unrow");
            try { ForgeTool.Run(nowhere, new[] { "overlay", "restore", "id" }); throw new Exception("restore ran without a button press"); }
            catch (InvalidOperationException ex) { A.Contains(ex.Message, "press"); }
            // checks are allowed: with no forge.exe they fail on the missing file, not on the rule
            try { ForgeTool.Run(nowhere, new[] { "wow-validate", "x.m2" }); throw new Exception("ran without forge.exe"); }
            catch (FileNotFoundException) { }
            try { ForgeTool.Run(nowhere, new[] { "overlay", "restore", "id" }, personAsked: true); throw new Exception("ran without forge.exe"); }
            catch (FileNotFoundException) { }
            A.Eq("forge.exe overlay verify ID ok \"looks right\"", ForgeTool.CommandLine("forge.exe", "overlay", "verify", "ID", "ok", "looks right"));
        }

        [Test] static void Forge_exe_is_found_and_its_docs_beside_it()
        {
            var root = Temp();
            try
            {
                A.True(ForgeTool.Find(Path.Combine(root, "missing", "forge.exe"), root) == null || Environment.GetEnvironmentVariable("ASSETFORGE_CLI") != null, "nothing there, nothing found");
                // a source checkout under the user folder: its newest build is picked
                var af = Path.Combine(root, "Work", "AssetForge");
                Directory.CreateDirectory(Path.Combine(af, "docs")); File.WriteAllText(Path.Combine(af, "AssetForge.sln"), "");
                File.WriteAllText(Path.Combine(af, "docs", "wow-morph-ids.md"), "| 1 | a | b | c | d |");
                var rel = Path.Combine(af, "src", "AssetForge.Cli", "bin", "Release", "net10.0"); Directory.CreateDirectory(rel);
                var dbg = Path.Combine(af, "src", "AssetForge.Cli", "bin", "Debug", "net10.0"); Directory.CreateDirectory(dbg);
                File.WriteAllText(Path.Combine(rel, "forge.exe"), ""); File.SetLastWriteTimeUtc(Path.Combine(rel, "forge.exe"), DateTime.UtcNow.AddDays(-1));
                File.WriteAllText(Path.Combine(dbg, "forge.exe"), "");
                if (Environment.GetEnvironmentVariable("ASSETFORGE_CLI") == null)
                    A.Eq(Path.Combine(dbg, "forge.exe"), ForgeTool.Candidates(null, root).First(File.Exists));
                // a path set in Settings wins
                A.Eq(Path.Combine(rel, "forge.exe"), ForgeTool.Find(Path.Combine(rel, "forge.exe"), root));
                A.Eq(Path.Combine(af, "docs"), ForgeTool.DocsFolder(Path.Combine(dbg, "forge.exe")));
                A.Eq(1, ForgeCatalog.Load(ForgeTool.DocsFolder(Path.Combine(dbg, "forge.exe"))).Count);
                A.True(ForgeTool.DocsFolder(null) == null, "no exe, no docs");
            }
            finally { try { Directory.Delete(root, true); } catch { } }
        }
    }
}
