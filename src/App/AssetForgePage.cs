using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using AndersCraftStudio.Core;

namespace AndersCraftStudio
{
    /// <summary>
    /// Asset Forge on your server: give a creature or item a new look (Asset Forge's skins or any display), bring an Asset Forge
    /// model in as a look of its own, and see / check / undo what Asset Forge has put into the game. Everything server-side is
    /// staged (Review, backup, typed Apply); client files go into the patch work folder and reach the game through Send to game.
    /// Studio runs only Asset Forge's checks itself; "works / broken" and Restore run when you press them.
    /// </summary>
    public sealed class AssetForgePage : IPage
    {
        readonly MainWindow w;
        Studio S => w.S;
        readonly Grid view = new Grid();
        public UIElement View => view;
        readonly ContentControl body = new ContentControl { Focusable = false };
        readonly ContentControl status = new ContentControl { Focusable = false };
        string tab = "look";
        readonly Dictionary<string, RadioButton> tabButtons = new();

        string forge;
        List<ForgeOverlay> overlays = new();
        List<ForgeSkin> skins = new();
        List<ForgeMorph> morphs = new();

        public AssetForgePage(MainWindow w)
        {
            this.w = w;
            view.Margin = new Thickness(28, 22, 28, 20);
            view.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            view.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            view.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
            var strip = U.StepStrip(1); DockPanel.SetDock(strip, Dock.Right); strip.VerticalAlignment = VerticalAlignment.Center; head.Children.Add(strip);
            head.Children.Add(U.Stack(U.H1("Asset Forge"),
                U.T("Models rebuilt from other games, on your server. Give a creature or an item a new look, bring a model in as a look of its own, and see or undo what Asset Forge put into the game. Server changes are staged for Review and Apply; client files go out with Send to game.", 13.5, "Muted"),
                status));
            view.Children.Add(U.Hero(head));

            var tabs = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var (key, text, tip) in new[]
            {
                ("look", "Change a look", "Give a creature or an item another model: an Asset Forge skin or any display."),
                ("import", "Bring a model in", "Turn an Asset Forge skin into a look of its own, with its own display number."),
                ("game", "In the game", "What Asset Forge has put into the game: check it, mark it, or take it out."),
            })
            {
                var k = key;
                var r = new RadioButton { Style = U.S("SegBtn"), Content = text, GroupName = "aftab", IsChecked = key == tab, ToolTip = tip };
                r.Checked += (s, e) => { tab = k; Build(); };
                tabButtons[k] = r;
                tabs.Children.Add(r);
            }
            var seg = U.Segments(tabs); seg.Margin = new Thickness(0, 0, 0, 14);
            Grid.SetRow(seg, 1); view.Children.Add(seg);
            Grid.SetRow(body, 2); view.Children.Add(body);
            restoreBox.TextChanged += (s, e) => restoreUpd?.Invoke();
            find.KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Enter) Search(); };
            found.SelectionChanged += FoundChanged;
        }

        public void OnShow() { Reload(); Build(); }

        string ClientData => string.IsNullOrEmpty(S.Profile?.ClientDir) ? null : Path.Combine(S.Profile.ClientDir, "Data");
        string Workspace => w.IsScreens ? Path.Combine(Path.GetTempPath(), "AndersCraftStudio_screens_patches") : S.Profiles.Settings.Workspace();
        string WorkFolder => Path.Combine(Workspace, "patch_work", "dbc_edits");
        string ServerDbcDir { get { try { var d = ConfParser.ParseFile(S.Profile.ConfPath).DataDir; return string.IsNullOrEmpty(d) ? null : Path.Combine(d, "dbc"); } catch { return null; } } }
        uint CustomStart => (uint)Math.Min(uint.MaxValue, Math.Max(1, S.Profiles.Settings.CustomIdStart));

        void Reload()
        {
            forge = ForgeTool.Find(S.Profiles.Settings.AssetForgeExe);
            try { overlays = ForgeOverlays.ForClient(ForgeOverlays.List(), ClientData); } catch { overlays = new(); }
            try { skins = ForgeStaged.List(); } catch { skins = new(); }
            morphs = ForgeCatalog.Load(ForgeTool.DocsFolder(forge));
            var inGame = overlays.Count(o => !o.Restored);
            status.Content = U.Row(
                forge != null ? U.Pill("Asset Forge found", "OkBg", "Ok", U.Technical ? forge : "Studio runs its checks from here.") : U.Pill("Asset Forge not found", "AmberDim", "Amber", "Set where forge.exe is at the bottom of this page."),
                U.Pill($"{skins.Count} model(s) ready", "Panel2", "Muted", "Skins Asset Forge has built for this client."),
                U.Pill($"{inGame} in the game", "Panel2", "Muted", "Asset Forge patches in this client's Data folder now."));
            ((FrameworkElement)status.Content).Margin = new Thickness(0, 10, 0, 0);
        }

        void Build()
        {
            body.Content = tab switch { "import" => ImportView(), "game" => GameView(), _ => LookView() };
        }

        // ================================================================== change a look
        string lookKind = "creature";
        readonly TextBox find = U.Box("", false, "A name or a number.");
        Grid findHost;
        readonly ListBox found = new ListBox { Height = 300 };
        (long id, string name, long display)? target;
        long? pickedDisplay; string pickedName;
        readonly ContentControl lookSide = new ContentControl { Focusable = false };
        string lookMessage; string lookKindOfMessage = "ok";

        UIElement LookView()
        {
            var g = Columns(320, 1, 380);
            // 1: what to change
            var what = new StackPanel();
            what.Children.Add(U.Eyebrow("1 · What to change"));
            var kinds = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
            foreach (var (k, t) in new[] { ("creature", "A creature"), ("item", "An item") })
            {
                var kk = k;
                var r = new RadioButton { Style = U.S("SegBtn"), Content = t, GroupName = "aflookkind", IsChecked = lookKind == k };
                r.Checked += (s, e) => { if (lookKind == kk) return; lookKind = kk; target = null; pickedDisplay = null; lookMessage = null; found.Items.Clear(); find.Text = ""; Build(); };
                kinds.Children.Add(r);
            }
            what.Children.Add(U.Segments(kinds));
            if (!S.HasReadAccount) what.Children.Add(U.Callout("Finding creatures and items reads your world database, so it needs the read-only account from setup step 3.", "warn", "Not set up yet"));
            else
            {
                what.Children.Add(U.Field(lookKind == "creature" ? "Find a creature" : "Find an item", "A name or its number, then Enter.", Free(findHost ??= U.WithPlaceholder(find, "A name, or its number"))));
                what.Children.Add(Free(found));
            }
            Place(g, 0, U.Card(what));

            // 2: its new look
            var look = new StackPanel();
            look.Children.Add(U.Eyebrow("2 · Its new look"));
            look.Children.Add(U.T(target == null ? "Pick what to change first." : $"Now: {target.Value.name} shows display {target.Value.display}.", 13, "Muted", null, true, new Thickness(0, 0, 0, 12)));
            if (lookKind == "creature")
            {
                look.Children.Add(U.T("Asset Forge's skins", 15, "TextStrong", FontWeights.SemiBold, false, new Thickness(0, 0, 0, 4)));
                look.Children.Add(U.T("Each skin replaces one of the game's models, so every display of that model shows it once its patch is in the game.", 12.5, "Muted", null, true, new Thickness(0, 0, 0, 10)));
                var list = new StackPanel();
                foreach (var m in Looks())
                {
                    var mm = m;
                    var row = new DockPanel();
                    var pills = U.Row(StatePill(m.state));
                    DockPanel.SetDock(pills, Dock.Right); row.Children.Add(pills);
                    row.Children.Add(U.Stack(U.T(m.name, 13.5, "Text", FontWeights.SemiBold, false),
                        U.T($"display {m.display}" + (U.Technical ? $" · replaces {m.host} · {m.patch}" : $" · on the game's {Plain(m.host)}"), 12, "Muted", null, false)));
                    list.Children.Add(Spaced(U.Tile(row, pickedDisplay == m.display ? "Bleed.Accent" : "Fill.Row", 12, new Thickness(12, 8, 12, 8), () => Pick(mm.display, mm.name), "Use " + m.name)));
                }
                if (list.Children.Count == 0) list.Children.Add(U.Callout(forge == null ? "Asset Forge wasn't found, so its list of skins can't be read. Set where it is at the bottom of the Bring a model in tab." : "Asset Forge hasn't built a WoW skin for this client yet.", "info"));
                look.Children.Add(list);
            }
            else look.Children.Add(U.Callout("Items take any item display. A model Asset Forge built for an item (like a gun) gets its display number from Asset import or from Asset Forge's notes.", "info"));
            var disp = U.Box(pickedDisplay?.ToString(CultureInfo.InvariantCulture) ?? "", true);
            var useNum = U.Btn("Use this number", () => { if (long.TryParse(disp.Text.Trim(), out var v) && v > 0) Pick(v, "Display " + v); else Toast("Type a display number.", "warn"); }, "Pill");
            look.Children.Add(new Border { Height = 12 });
            look.Children.Add(U.Field("Or any display number", lookKind == "creature" ? "A creature display (CreatureDisplayInfo)." : "An item display (ItemDisplayInfo).", U.Row(Sized(disp, 160), useNum)));
            Place(g, 2, U.Card(U.Scroll(look)));

            // 3: preview + stage
            BuildLookSide();
            Place(g, 4, U.Card(U.Scroll(Free(lookSide))));
            return g;
        }

        IEnumerable<(long display, string name, string host, string patch, string state)> Looks()
        {
            var seen = new HashSet<long>();
            foreach (var m in morphs)
            {
                if (!seen.Add(m.DisplayId)) continue;
                var ov = overlays.FirstOrDefault(o => o.Id == m.OverlayId && !o.Restored) ?? ForgeOverlays.Holding(overlays, m.Patch + ".MPQ");
                yield return (m.DisplayId, m.Skin, m.Host, m.Patch, ov == null || ov.Restored ? "out" : ov.Kind);
            }
            foreach (var s in skins)
            {
                var d = s.DisplayIds.FirstOrDefault(); if (d == 0 || !seen.Add(d)) continue;
                var ov = ForgeOverlays.Holding(overlays, s.PatchFile ?? "");
                yield return (d, s.Name, s.HostName, Path.GetFileNameWithoutExtension(s.PatchFile ?? ""), ov == null ? "out" : ov.Kind);
            }
        }

        static string Plain(string host)
        {
            var h = Path.GetFileNameWithoutExtension((host ?? "").Replace('\\', Path.DirectorySeparatorChar));
            var sb = new System.Text.StringBuilder();
            foreach (var c in h) { if (char.IsUpper(c) && sb.Length > 0 && sb[^1] != ' ') sb.Append(' '); sb.Append(c == '_' ? ' ' : c); }
            return sb.ToString().ToLowerInvariant();
        }

        static UIElement StatePill(string state) => state switch
        {
            "ok" => U.Pill("works in game", "OkBg", "Ok"),
            "bad" => U.Pill("broken in game", "BadBg", "Bad"),
            "applied" => U.Pill("in the game", "Panel2", "Muted", "Its patch is in the game; nobody has marked it as checked in game yet."),
            "restored" or "out" => U.Pill("not in the game", "AmberDim", "Amber", "Until its patch is in the game, this display shows the game's own model."),
            _ => U.Pill(state, "Panel2", "Muted"),
        };

        /// <summary>Takes a control that lives across rebuilds out of its old parent, so the new layout can hold it.</summary>
        static T Free<T>(T e) where T : FrameworkElement
        {
            switch (e.Parent)
            {
                case Panel p: p.Children.Remove(e); break;
                case Decorator d: d.Child = null; break;
                case ContentControl c: c.Content = null; break;
            }
            return e;
        }

        static UIElement Spaced(UIElement e) => new Border { Margin = new Thickness(0, 0, 0, 6), Child = e };

        static FrameworkElement Sized(FrameworkElement e, double width) { e.Width = width; e.HorizontalAlignment = HorizontalAlignment.Left; return e; }

        void Search()
        {
            found.Items.Clear();
            var q = find.Text.Trim();
            if (q.Length == 0 || !S.HasReadAccount) return;
            try
            {
                using var db = S.OpenRead(S.Profile.WorldDb);
                bool num = long.TryParse(q, out var n);
                string sql = lookKind == "creature"
                    ? "SELECT t.entry, t.name, COALESCE((SELECT m.CreatureDisplayID FROM creature_template_model m WHERE m.CreatureID = t.entry AND m.Idx = 0), 0) FROM creature_template t WHERE " + (num ? $"t.entry = {n}" : "t.name LIKE " + SqlGen.Literal("%" + q + "%")) + " ORDER BY t.entry LIMIT 60"
                    : "SELECT entry, name, displayid FROM item_template WHERE " + (num ? $"entry = {n}" : "name LIKE " + SqlGen.Literal("%" + q + "%")) + " ORDER BY entry LIMIT 60";
                var t = db.Query(sql, 60);
                foreach (var r in t.Rows)
                {
                    long id = Convert.ToInt64(r[0], CultureInfo.InvariantCulture), d = Convert.ToInt64(r[2] ?? 0L, CultureInfo.InvariantCulture);
                    var name = Convert.ToString(r[1], CultureInfo.InvariantCulture);
                    found.Items.Add(new ListBoxItem { Content = U.Stack(U.T(name, 13.5, "Text", FontWeights.SemiBold, false), U.T($"#{id} · display {d}", 12, "Muted", null, false)), Tag = (id, name, d) });
                }
                if (found.Items.Count == 0) found.Items.Add(new ListBoxItem { Content = U.T("Nothing found.", 13, "Muted"), IsEnabled = false });
            }
            catch (Exception ex) { Toast("Couldn't search: " + AndersCraftStudio.Core.Friendly.Text(ex), "bad"); }
        }

        void FoundChanged(object s, SelectionChangedEventArgs e)
        {
            if (found.SelectedItem is ListBoxItem li && li.Tag is ValueTuple<long, string, long> t) { target = t; lookMessage = null; BuildLookSideOnly(); }
        }

        void Pick(long display, string name) { pickedDisplay = display; pickedName = name; lookMessage = null; Build(); }

        void BuildLookSideOnly() { BuildLookSide(); }

        void BuildLookSide()
        {
            var sp = new StackPanel();
            sp.Children.Add(U.Eyebrow("3 · Look and stage"));
            if (pickedDisplay is long d)
            {
                sp.Children.Add(U.T(pickedName ?? "Display " + d, 15, "TextStrong", FontWeights.SemiBold, false, new Thickness(0, 0, 0, 8)));
                try
                {
                    var v = new ModelViewer(S.Models, 300);
                    v.Load(lookKind == "creature" ? S.Models.Creature(d) : S.Models.Item(d, 0));
                    sp.Children.Add(new Border { Margin = new Thickness(0, 0, 0, 12), Child = v.View });
                }
                catch (Exception ex) { sp.Children.Add(U.Callout("No preview: " + AndersCraftStudio.Core.Friendly.Text(ex), "info")); }
                var m = Looks().FirstOrDefault(x => x.display == d);
                if (m.name != null && (m.state == "out" || m.state == "restored"))
                    sp.Children.Add(U.Callout($"{m.name}'s patch isn't in the game right now, so display {d} shows the game's own {Plain(m.host)} until it is.", "warn"));
                else if (m.name != null && m.state == "bad")
                    sp.Children.Add(U.Callout($"{m.name} is marked broken in game. See the In the game tab.", "warn"));
                else if (m.name != null) sp.Children.Add(U.T("The preview shows what this client has: Asset Forge's patch is part of it.", 12.5, "Muted", null, true, new Thickness(0, 0, 0, 10)));
            }
            else sp.Children.Add(U.T("Pick a new look to see it here.", 13, "Muted", null, true, new Thickness(0, 0, 0, 12)));
            var stage = U.Btn(target == null ? "Stage the new look" : $"Stage it on {target.Value.name}", StageLook, "BtnPrimary", "Adds the change to Changes. Nothing reaches the database until you review and apply it.");
            stage.IsEnabled = target != null && pickedDisplay != null && !w.IsScreens;
            sp.Children.Add(U.Row(stage, U.Btn("Review in Changes", () => w.Navigate("changes"), "BtnGhost")));
            if (lookMessage != null) { var c = U.Callout(lookMessage, lookKindOfMessage); c.Margin = new Thickness(0, 12, 0, 0); sp.Children.Add(c); }
            lookSide.Content = sp;
        }

        void StageLook()
        {
            if (target is not { } t || pickedDisplay is not long d) return;
            try
            {
                using var db = S.OpenRead(S.Profile.WorldDb);
                var id = t.id.ToString(CultureInfo.InvariantCulture);
                var ds = d.ToString(CultureInfo.InvariantCulture);
                if (lookKind == "creature")
                {
                    var cur = db.Query($"SELECT CreatureDisplayID FROM creature_template_model WHERE CreatureID = {id} AND Idx = 0", 1);
                    if (cur.Rows.Count == 0) throw new InvalidOperationException($"{t.name} has no model row yet (creature look). Give it one in Creatures › Look & movement first.");
                    var c = ChangeFactory.StageCellEdit(S.Changes.Pending, "creature_template_model", new List<KeyPart> { new KeyPart("CreatureID", id, "#" + id), new KeyPart("Idx", "0") }, "CreatureDisplayID",
                        SqlGen.Literal(cur.Rows[0][0]), SqlGen.Display(cur.Rows[0][0]), ds, ds);
                    lookMessage = c == null ? $"{t.name} already uses display {d}; nothing to stage." : $"Staged: {t.name} shows display {d}. Review it in Changes and Apply; then .reload or restart worldserver and look again.";
                }
                else
                {
                    var cur = db.Query($"SELECT displayid FROM item_template WHERE entry = {id}", 1);
                    if (cur.Rows.Count == 0) throw new InvalidOperationException($"There's no item {id}.");
                    var c = ChangeFactory.StageCellEdit(S.Changes.Pending, "item_template", new List<KeyPart> { new KeyPart("entry", id, "#" + id) }, "displayid",
                        SqlGen.Literal(cur.Rows[0][0]), SqlGen.Display(cur.Rows[0][0]), ds, ds);
                    lookMessage = c == null ? $"{t.name} already uses display {d}; nothing to stage." : $"Staged: {t.name} uses display {d}. Review it in Changes and Apply.";
                }
                lookKindOfMessage = "ok";
                S.Changes.SavePending(); S.RaiseChanges();
            }
            catch (Exception ex) { lookMessage = "Not staged: " + AndersCraftStudio.Core.Friendly.Text(ex); lookKindOfMessage = "bad"; }
            BuildLookSide();
        }

        // ================================================================== bring a model in
        ForgeSkin chosen;
        readonly TextBox newName = U.Box("");
        readonly TextBox scaleBox = U.Box("1", true);
        readonly TextBox useOn = U.Box("", true, "A creature number, or empty.");
        ForgeTool.Result check; string checkFor;
        string importMessage; string importKind = "ok";
        uint lastDisplay;

        UIElement ImportView()
        {
            var g = Columns(320, 1, 380);
            var left = new StackPanel();
            left.Children.Add(U.Eyebrow("Models Asset Forge built"));
            left.Children.Add(U.T("Each one was made to replace a game model. Brought in here, it gets its own display number instead, so it changes nothing else in the game.", 12.5, "Muted", null, true, new Thickness(0, 0, 0, 10)));
            foreach (var s in skins)
            {
                var ss = s;
                var ov = ForgeOverlays.Holding(overlays, s.PatchFile ?? "");
                var row = U.Stack(U.T(s.Name, 13.5, "Text", FontWeights.SemiBold, false),
                    U.T($"from the game's {Plain(s.HostModel)} · {s.Staged:MMM d, HH:mm}" + (ov != null ? " · its skin is in the game" : ""), 12, "Muted", null, false));
                left.Children.Add(Spaced(U.Tile(row, chosen?.Folder == s.Folder ? "Bleed.Accent" : "Fill.Row", 12, new Thickness(12, 8, 12, 8), () => Choose(ss), s.Name)));
            }
            if (skins.Count == 0) left.Children.Add(U.Callout("No WoW model is staged in Asset Forge yet. Build one there (Recipes, or forge skin --to wow:<model>), then come back.", "info"));
            left.Children.Add(new Border { Height = 10 });
            left.Children.Add(U.Row(U.Btn("Refresh", () => { Reload(); Build(); }, "Pill"), U.Btn("Open Asset Forge's folder", () => OpenFolder(ForgeTool.StagedFolder), "Pill")));
            Place(g, 0, U.Card(U.Scroll(left)));

            var mid = new StackPanel();
            if (chosen == null) mid.Children.Add(U.T("Pick a model on the left.", 13, "Muted"));
            else
            {
                mid.Children.Add(U.Eyebrow("Bring it in"));
                mid.Children.Add(U.T(chosen.Name, 20, "TextStrong", FontWeights.SemiBold, false, new Thickness(0, 0, 0, 6)));
                if (chosen.PreviewPng != null)
                    try
                    {
                        var bi = new BitmapImage(); bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.UriSource = new Uri(chosen.PreviewPng); bi.DecodePixelWidth = 256; bi.EndInit();
                        mid.Children.Add(new Border { CornerRadius = new CornerRadius(12), ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 12), Child = new Image { Source = bi, Width = 160, Height = 160, ToolTip = "The model's texture, as Asset Forge baked it." } });
                    }
                    catch { }
                mid.Children.Add(U.Field("Name", "Its folder becomes Creature\\AF_<Name>.", Free(newName)));
                mid.Children.Add(U.Field("Size", "1 = as built. 1.2 = a fifth bigger.", Sized(Free(scaleBox), 120)));
                mid.Children.Add(U.Field("Put it on a creature (optional)", "That creature's look is staged too; you still Apply it.", Sized(Free(useOn), 160)));
                // the check
                var ck = U.Btn("Check it with Asset Forge", RunCheck, "Pill", "Asset Forge's game-side checks on this model (reads only).");
                ck.IsEnabled = forge != null && chosen.HostModel != null;
                mid.Children.Add(U.Row(ck));
                if (check != null && checkFor == chosen.Folder)
                {
                    var lines = check.Lines.ToList();
                    var fails = lines.Count(l => l.StartsWith("FAIL"));
                    var c = U.Callout(fails == 0 ? $"Passed ({lines.Count} check line(s))." : $"{fails} check(s) failed:\n" + string.Join("\n", lines.Where(l => l.StartsWith("FAIL")).Take(6)), fails == 0 && check.Ok ? "ok" : "bad", "Asset Forge's check");
                    c.Margin = new Thickness(0, 10, 0, 0); mid.Children.Add(c);
                    if (U.Technical) mid.Children.Add(U.Code(string.Join("\n", lines), 140));
                }
                else if (forge == null) mid.Children.Add(U.Callout("Asset Forge wasn't found, so its check can't run. You can still bring the model in.", "warn"));
                var go = U.Btn("Bring it in", StageImport, "BtnPrimary", "Puts the files in the patch work folder and stages the display rows (and the creature's look). Nothing reaches the game until Send to game and Apply.");
                bool failed = check != null && checkFor == chosen.Folder && (!check.Ok || check.Lines.Any(l => l.StartsWith("FAIL")));
                go.IsEnabled = !w.IsScreens && !failed && (forge == null || (check != null && checkFor == chosen.Folder));
                var row = U.Row(go); row.Margin = new Thickness(0, 14, 0, 0);
                mid.Children.Add(row);
                if (forge != null && !(check != null && checkFor == chosen.Folder)) mid.Children.Add(U.T("Run the check first.", 12.5, "Muted", null, true, new Thickness(0, 6, 0, 0)));
                if (importMessage != null) { var c = U.Callout(importMessage, importKind); c.Margin = new Thickness(0, 12, 0, 0); mid.Children.Add(c); }
                if (lastDisplay > 0)
                    mid.Children.Add(U.Row(U.Btn("Send to game…", () => { var win = new GameShipWindow(w); win.ShowDialog(); }, "BtnPrimary", "Ships the model files and display rows to the client (type SEND, backup first)."),
                                           U.Btn("Review in Changes", () => w.Navigate("changes"), "BtnGhost")));
                if (U.Technical) mid.Children.Add(U.T($"Staged in {chosen.Folder}\nReplaces {chosen.HostModel} in {chosen.PatchFile}\nDisplays {string.Join(", ", chosen.DisplayIds)}", 12, "Faint", null, true, new Thickness(0, 12, 0, 0)));
            }
            Place(g, 2, U.Card(U.Scroll(mid)));

            var right = new StackPanel();
            right.Children.Add(U.Eyebrow("How it reaches the game"));
            foreach (var (n, t) in new[]
            {
                ("1", "Bring it in: the model, its detail levels and its texture go into the patch work folder under a new name; two display rows are staged."),
                ("2", "Send to game (type SEND): Studio puts the files and rows into the patch your client loads last, after a backup, and updates the server's copy."),
                ("3", "Apply in Changes: the creature's new look reaches the database, after its backup."),
                ("4", "Restart worldserver, clear WoW's Cache folder and look."),
            })
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
                var mk = DsMarker(n); DockPanel.SetDock(mk, Dock.Left); row.Children.Add(mk);
                row.Children.Add(U.T(t, 13, "Text", null, true, new Thickness(10, 0, 0, 0)));
                right.Children.Add(row);
            }
            if (lastDisplay > 0)
                try
                {
                    var v = new ModelViewer(S.Models, 300);
                    v.Load(S.Models.Creature(lastDisplay));
                    right.Children.Add(U.T($"Display {lastDisplay}, from the work folder:", 12.5, "Muted", null, true, new Thickness(0, 6, 0, 6)));
                    right.Children.Add(new Border { Child = v.View });
                }
                catch { }
            Place(g, 4, U.Card(U.Scroll(U.Stack(right, ForgeLocation()))));
            return g;
        }

        static UIElement DsMarker(string n) { var m = global::Studio.DesignSystem.U.Marker(int.Parse(n, CultureInfo.InvariantCulture), 24, 12); m.VerticalAlignment = VerticalAlignment.Top; return m; }

        void Choose(ForgeSkin s) { chosen = s; newName.Text = AssetImport.SafeName(s.Name); importMessage = null; lastDisplay = 0; Build(); }

        async void RunCheck()
        {
            if (chosen == null || forge == null) return;
            var s = chosen; var exe = forge;
            importMessage = "Checking…"; importKind = "info"; Build();
            try { check = await Task.Run(() => ForgeTool.Run(exe, new[] { "wow-validate", s.HostModel, s.Folder })); checkFor = s.Folder; importMessage = null; }
            catch (Exception ex) { importMessage = "The check didn't run: " + AndersCraftStudio.Core.Friendly.Text(ex); importKind = "bad"; }
            Build();
        }

        (DbcTable baseT, DbcTable work)? Dbc(string file)
        {
            var dir = ServerDbcDir;
            var p = dir == null ? null : Path.Combine(dir, file);
            if (p == null || !File.Exists(p)) return null;
            var b = DbcTable.Load(p);
            var wk = DbcPatcher.Apply(b, S.Changes.Pending.Changes, false, new List<string>()) ?? b.Clone();
            return (b, wk);
        }

        void StageImport()
        {
            if (chosen == null) return;
            try
            {
                var name = AssetImport.SafeName(newName.Text.Trim());
                if (!float.TryParse(scaleBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var scale) || scale <= 0) throw new FormatException("Size: a number like 1 or 1.2.");
                long creature = 0;
                if (useOn.Text.Trim().Length > 0 && !long.TryParse(useOn.Text.Trim(), out creature)) throw new FormatException("Put it on a creature: a creature number, or leave it empty.");
                var baseDisplay = (uint)(chosen.DisplayIds.FirstOrDefault());
                if (baseDisplay == 0) throw new InvalidOperationException("Asset Forge's notes for this model name no display to copy from.");
                var plan = SkinImport.Build(name, SkinImport.ReadPatch(chosen.Patch), p => S.Models.Read(p));
                if (!plan.Ok) throw new InvalidOperationException(string.Join(" ", plan.Problems));
                var cmd = Dbc("CreatureModelData.dbc") ?? throw new InvalidOperationException("The server's CreatureModelData.dbc wasn't found (worldserver.conf DataDir).");
                var cdi = Dbc("CreatureDisplayInfo.dbc") ?? throw new InvalidOperationException("The server's CreatureDisplayInfo.dbc wasn't found (worldserver.conf DataDir).");
                var bd = cdi.work.Find(baseDisplay) ?? throw new InvalidOperationException($"Display {baseDisplay} isn't in the server's CreatureDisplayInfo.dbc.");
                uint.TryParse(cdi.work.FieldText(bd, cdi.work.Layout.FieldByName("ModelID")), out var baseModel);
                // files first (the work folder is Studio's own), then the rows
                var work = WorkFolder;
                foreach (var (path, data) in plan.Files) AssetImport.Place(work, path, data);
                var (mrow, drow) = AssetImport.CreatureRows(cmd.work, cdi.work, baseModel, baseDisplay, "AF_" + name, plan.TextureVariations, CustomStart, scale);
                cmd.work.Rows.Add(mrow); cmd.work.InvalidateIndex();
                cdi.work.Rows.Add(drow); cdi.work.InvalidateIndex();
                DbcStager.Restage(S.Changes.Pending, cmd.baseT, cmd.work, "server");
                DbcStager.Restage(S.Changes.Pending, cdi.baseT, cdi.work, "server");
                var added = new List<string> { $"CreatureModelData.dbc {mrow.V[0]}", $"CreatureDisplayInfo.dbc {drow.V[0]}" };
                string onCreature = "";
                if (creature > 0)
                {
                    using var db = S.OpenRead(S.Profile.WorldDb);
                    var id = creature.ToString(CultureInfo.InvariantCulture);
                    var cur = db.Query($"SELECT CreatureDisplayID FROM creature_template_model WHERE CreatureID = {id} AND Idx = 0", 1);
                    if (cur.Rows.Count == 0) onCreature = $" Creature {creature} has no model row, so its look wasn't staged.";
                    else
                    {
                        var ds = drow.V[0].ToString(CultureInfo.InvariantCulture);
                        ChangeFactory.StageCellEdit(S.Changes.Pending, "creature_template_model", new List<KeyPart> { new KeyPart("CreatureID", id, "#" + id), new KeyPart("Idx", "0") }, "CreatureDisplayID",
                            SqlGen.Literal(cur.Rows[0][0]), SqlGen.Display(cur.Rows[0][0]), ds, ds);
                        added.Add($"creature {creature} look"); onCreature = $" Creature {creature} now shows it (staged).";
                    }
                }
                AssetImport.AddToManifest(work, new AssetRecord { Kind = "model", Source = "Asset Forge: " + chosen.Folder, ArchivePath = plan.ModelPath, DbcRows = added, Note = $"from {chosen.HostModel}; {plan.Files.Count} file(s)" });
                S.Changes.SavePending(); S.RaiseChanges();
                lastDisplay = drow.V[0];
                importMessage = $"{chosen.Name} is in the patch work folder as {plan.ModelPath} ({plan.Files.Count} file(s)), display {drow.V[0]} staged." + onCreature +
                                (plan.Notes.Count > 0 ? "\n" + string.Join("\n", plan.Notes.Take(4)) : "") + "\nSend to game ships it; Apply does the creature.";
                importKind = "ok";
            }
            catch (Exception ex) { importMessage = "Not brought in: " + AndersCraftStudio.Core.Friendly.Text(ex); importKind = "bad"; }
            Build();
        }

        UIElement ForgeLocation()
        {
            var sp = new StackPanel { Margin = new Thickness(0, 18, 0, 0) };
            sp.Children.Add(U.Eyebrow("Where Asset Forge is"));
            var box = U.Box(S.Profiles.Settings.AssetForgeExe ?? "", true, "forge.exe. Empty: Studio looks for it.");
            sp.Children.Add(U.T(forge != null ? (U.Technical ? "Using " + forge : "Found.") : "Not found. Asset Forge is a separate tool; point Studio at its forge.exe.", 12.5, forge != null ? "Muted" : "Amber", null, true, new Thickness(0, 0, 0, 8)));
            sp.Children.Add(box);
            sp.Children.Add(U.Row(
                U.Btn("Browse…", () =>
                {
                    var d = new Microsoft.Win32.OpenFileDialog { Title = "Asset Forge's forge.exe", Filter = "forge.exe|forge.exe|Programs (*.exe)|*.exe" };
                    if (d.ShowDialog(w) == true) { box.Text = d.FileName; SaveForge(box.Text); }
                }, "Pill"),
                U.Btn("Save", () => SaveForge(box.Text), "Pill"),
                U.Btn("Find it for me", () => SaveForge(""), "Pill.Quiet", "Forget the saved path and look again.")));
            ((FrameworkElement)sp.Children[^1]).Margin = new Thickness(0, 8, 0, 0);
            return sp;
        }

        void SaveForge(string path)
        {
            path = (path ?? "").Trim().Trim('"');
            if (path.Length > 0 && !File.Exists(path)) { Toast("There's no file at " + path + ".", "warn"); return; }
            S.Profiles.Settings.AssetForgeExe = path.Length == 0 ? null : path;
            if (!w.IsScreens) S.Profiles.SaveSettings();
            Reload(); Build();
            Toast(forge != null ? "Asset Forge found." : "Asset Forge still not found.", forge != null ? "ok" : "warn");
        }

        // ================================================================== in the game
        ForgeOverlay sel; bool showOut;
        readonly TextBox restoreBox = U.Box("", true);
        Action restoreUpd;
        readonly TextBox noteBox = U.Box("");
        string gameMessage; string gameKind = "ok";
        ForgeTool.Result gameCheck; string gameCheckFor;

        UIElement GameView()
        {
            var g = Columns(380, 1, 0);
            var left = new StackPanel();
            left.Children.Add(U.Eyebrow("Asset Forge in this game"));
            if (ClientData == null) left.Children.Add(U.Callout("Set your game client folder in Settings to see what's in it.", "warn"));
            var list = overlays.Where(o => showOut || !o.Restored).ToList();
            foreach (var o in list)
            {
                var oo = o;
                var row = new DockPanel();
                var p = StatePill(o.Kind); DockPanel.SetDock(p, Dock.Right); row.Children.Add(p);
                row.Children.Add(U.Stack(U.T(NameOf(o), 13.5, "Text", FontWeights.SemiBold, false),
                    U.T($"{string.Join(", ", o.Patches.Select(Path.GetFileNameWithoutExtension))} · {o.Applied:MMM d, HH:mm}", 12, "Muted", null, false)));
                left.Children.Add(Spaced(U.Tile(row, sel?.Id == o.Id ? "Bleed.Accent" : "Fill.Row", 12, new Thickness(12, 8, 12, 8), () => { sel = oo; gameMessage = null; restoreBox.Text = ""; Build(); }, NameOf(o))));
            }
            if (list.Count == 0) left.Children.Add(U.Callout(showOut ? "Asset Forge hasn't put anything into this game." : "Nothing from Asset Forge is in this game right now.", "info"));
            var toggle = new CheckBox { Content = "Show ones taken out", IsChecked = showOut, Margin = new Thickness(0, 12, 0, 0) };
            toggle.Checked += (s, e) => { showOut = true; Build(); }; toggle.Unchecked += (s, e) => { showOut = false; Build(); };
            left.Children.Add(toggle);
            left.Children.Add(U.Row(U.Btn("Refresh", () => { Reload(); sel = sel == null ? null : overlays.FirstOrDefault(x => x.Id == sel.Id); Build(); }, "Pill")));
            Place(g, 0, U.Card(U.Scroll(left)));

            var right = new StackPanel();
            if (sel == null) right.Children.Add(U.T("Pick one on the left to check it, mark how it looks in game, or take it out.", 13, "Muted"));
            else
            {
                right.Children.Add(U.Eyebrow(sel.Restored ? "Taken out" : "In the game"));
                right.Children.Add(U.T(NameOf(sel), 22, "TextStrong", FontWeights.SemiBold, false, new Thickness(0, 0, 0, 4)));
                right.Children.Add(U.T($"Put in {sel.Applied:MMM d yyyy, HH:mm} · {sel.Files.Count} file(s) · {sel.Status}" + (sel.InGameNote != null ? $" · \"{sel.InGameNote}\"" : ""), 13, "Muted", null, true, new Thickness(0, 0, 0, 12)));
                if (U.Technical)
                {
                    right.Children.Add(U.T("Overlay " + sel.Id + " → " + sel.GameRoot, 12, "Faint", null, true, new Thickness(0, 0, 0, 4)));
                    foreach (var f in sel.Files) right.Children.Add(U.T($"{f.Rel} · {(f.Added ? "added" : "replaced, backed up")}", 12, "Faint", null, true));
                }
                var host = HostOf(sel);
                // checks (read only)
                var check = U.Btn("Check it", () => RunGameCheck(host), "Pill", "Asset Forge's game-side checks on the model as the game loads it (reads only).");
                check.IsEnabled = forge != null && host != null && !sel.Restored;
                var who = U.Btn("Which patch wins?", () => RunWho(host), "Pill", "Which of the game's patches the model is loaded from.");
                who.IsEnabled = forge != null && host != null;
                var cr = U.Row(check, who); cr.Margin = new Thickness(0, 12, 0, 0); right.Children.Add(cr);
                if (gameCheck != null && gameCheckFor == sel.Id)
                {
                    var lines = gameCheck.Lines.ToList();
                    var fails = lines.Count(l => l.StartsWith("FAIL"));
                    var c = U.Callout(string.Join("\n", lines.Where(l => !U.Technical ? l.StartsWith("FAIL") || l.Contains("loads it from") : true).Take(12).DefaultIfEmpty(fails == 0 ? "Passed." : "")), fails == 0 && gameCheck.Ok ? "ok" : "bad", "Asset Forge says");
                    c.Margin = new Thickness(0, 10, 0, 0); right.Children.Add(c);
                }
                if (!sel.Restored)
                {
                    // the in-game verdict: written to Asset Forge's notes, nothing in the game changes
                    right.Children.Add(new Border { Height = 14 });
                    right.Children.Add(U.T("How does it look in game?", 15, "TextStrong", FontWeights.SemiBold, false, new Thickness(0, 0, 0, 6)));
                    right.Children.Add(U.Field("What you saw (optional)", "Kept with Asset Forge's notes for this patch.", Free(noteBox)));
                    var ok = U.Btn("It works", () => Verify(true), "Pill.Go"); var bad = U.Btn("It's broken", () => Verify(false), "Pill");
                    ok.IsEnabled = bad.IsEnabled = forge != null && !w.IsScreens;
                    right.Children.Add(U.Row(ok, bad));
                    // restore
                    right.Children.Add(new Border { Height = 18 });
                    right.Children.Add(U.T("Take it out", 15, "TextStrong", FontWeights.SemiBold, false, new Thickness(0, 0, 0, 6)));
                    right.Children.Add(U.T("Asset Forge puts the game's own files back from its backup and removes the patch it added. Close WoW first. Creatures and items that use these displays show the game's model again.", 12.5, "Muted", null, true, new Thickness(0, 0, 0, 8)));
                    var go = U.Btn("Take it out of the game", Restore, "BtnPrimary");
                    void Upd() => go.IsEnabled = forge != null && !w.IsScreens && restoreBox.Text.Trim() == "RESTORE";
                    restoreUpd = Upd;
                    right.Children.Add(U.Field("Type RESTORE to confirm", null, Sized(Free(restoreBox), 200)));
                    right.Children.Add(U.Row(go));
                    Upd();
                }
                if (gameMessage != null) { var c = U.Callout(gameMessage, gameKind); c.Margin = new Thickness(0, 12, 0, 0); right.Children.Add(c); }
            }
            Place(g, 2, U.Card(U.Scroll(right)));
            return g;
        }

        /// <summary>A readable name: Asset Forge's morph list or the staged skin's label, else the overlay's own label.</summary>
        string NameOf(ForgeOverlay o)
        {
            var m = morphs.FirstOrDefault(x => x.OverlayId == o.Id);
            if (m != null) return m.Skin;
            var label = (o.Label ?? "").Replace(" ", "");
            var s = skins.FirstOrDefault(x => x.PatchFile != null && o.Patches.Contains(x.PatchFile, StringComparer.OrdinalIgnoreCase) && label.StartsWith(Path.GetFileName(x.Folder).Split("-on-")[0], StringComparison.OrdinalIgnoreCase));
            return s?.Name ?? o.Name;
        }

        /// <summary>The model an overlay replaces: from the staged skin that built its patch, else read from the patch itself.</summary>
        string HostOf(ForgeOverlay o)
        {
            var label = (o.Label ?? "").Replace(" ", "");
            var s = skins.FirstOrDefault(x => x.PatchFile != null && o.Patches.Contains(x.PatchFile, StringComparer.OrdinalIgnoreCase) && label.StartsWith(Path.GetFileName(x.Folder).Split("-on-")[0], StringComparison.OrdinalIgnoreCase));
            if (s?.HostModel != null) return s.HostModel;
            try
            {
                var patch = o.Files.FirstOrDefault(f => f.Rel != null && f.Rel.EndsWith(".mpq", StringComparison.OrdinalIgnoreCase));
                var file = patch == null ? null : Path.Combine(o.GameRoot, patch.Rel);
                if (file == null || !File.Exists(file)) return null;
                using var r = new MpqReader(file);
                return r.Files.Select(e => e.Name).FirstOrDefault(n => n != null && n.EndsWith(".m2", StringComparison.OrdinalIgnoreCase));
            }
            catch { return null; }
        }

        async void RunGameCheck(string host)
        {
            if (forge == null || host == null || sel == null) return;
            var exe = forge; var id = sel.Id;
            gameMessage = "Checking…"; gameKind = "info"; Build();
            try { gameCheck = await Task.Run(() => ForgeTool.Run(exe, new[] { "wow-validate", host })); gameCheckFor = id; gameMessage = null; }
            catch (Exception ex) { gameMessage = "The check didn't run: " + AndersCraftStudio.Core.Friendly.Text(ex); gameKind = "bad"; }
            Build();
        }

        async void RunWho(string host)
        {
            if (forge == null || host == null || sel == null) return;
            var exe = forge; var id = sel.Id;
            gameMessage = "Looking…"; gameKind = "info"; Build();
            try { gameCheck = await Task.Run(() => ForgeTool.Run(exe, new[] { "wow-who", host })); gameCheckFor = id; gameMessage = null; }
            catch (Exception ex) { gameMessage = "Didn't run: " + AndersCraftStudio.Core.Friendly.Text(ex); gameKind = "bad"; }
            Build();
        }

        async void Verify(bool works)
        {
            if (forge == null || sel == null || w.IsScreens) return;
            var exe = forge; var id = sel.Id; var note = noteBox.Text.Trim();
            var args = new List<string> { "overlay", "verify", id, works ? "ok" : "bad" };
            if (note.Length > 0) args.Add(note);
            try
            {
                var r = await Task.Run(() => ForgeTool.Run(exe, args, 60000, personAsked: true));
                gameMessage = r.Ok ? (works ? "Marked as working in game." : "Marked as broken in game.") : "Asset Forge said: " + string.Join(" ", r.Lines.Take(3));
                gameKind = r.Ok ? "ok" : "bad";
            }
            catch (Exception ex) { gameMessage = "Not marked: " + AndersCraftStudio.Core.Friendly.Text(ex); gameKind = "bad"; }
            Reload(); sel = overlays.FirstOrDefault(x => x.Id == id) ?? sel; Build();
        }

        async void Restore()
        {
            if (forge == null || sel == null || w.IsScreens || restoreBox.Text.Trim() != "RESTORE") return;
            var running = string.IsNullOrEmpty(S.Profile?.ClientDir) ? new List<string>() : PatchInstaller.RunningClients(S.Profile.ClientDir);
            if (running.Count > 0) { gameMessage = "Close the game first: " + string.Join(", ", running) + " is running and has the patches open."; gameKind = "bad"; Build(); return; }
            var exe = forge; var id = sel.Id; var name = NameOf(sel);
            gameMessage = "Taking it out…"; gameKind = "info"; Build();
            try
            {
                var r = await Task.Run(() => ForgeTool.Run(exe, new[] { "overlay", "restore", id }, 300000, personAsked: true));
                gameMessage = r.Ok ? $"{name} is out of the game; the game's own files are back. Clear WoW's Cache folder before you look." : "Not fully taken out. Asset Forge said:\n" + string.Join("\n", r.Lines.Take(6));
                gameKind = r.Ok ? "ok" : "bad";
                S.Changes.Pending.Log.Add(new ApplyRecord { Utc = DateTime.UtcNow, Target = "Asset Forge: take out " + name, Database = "client", Success = r.Ok, Message = string.Join(" ", r.Lines.Take(4)), Kind = "Asset Forge restore" });
                S.Changes.SavePending();
            }
            catch (Exception ex) { gameMessage = "Not taken out: " + AndersCraftStudio.Core.Friendly.Text(ex); gameKind = "bad"; }
            restoreBox.Text = "";
            Reload(); sel = overlays.FirstOrDefault(x => x.Id == id) ?? sel; Build();
        }

        // ================================================================== layout bits
        static Grid Columns(double a, double b, double c)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(a) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(b, GridUnitType.Star) });
            if (c > 0)
            {
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(c) });
            }
            return g;
        }

        static void Place(Grid g, int col, Border card) { card.Margin = new Thickness(0); card.VerticalAlignment = VerticalAlignment.Stretch; Grid.SetColumn(card, col); g.Children.Add(card); }

        static void OpenFolder(string dir) { try { if (Directory.Exists(dir)) Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true }); } catch { } }

        void Toast(string text, string kind) => w.Toast(text, kind);

        // ---- screenshots
        public void ScreensTab(string t) { if (tabButtons.TryGetValue(t, out var rb)) rb.IsChecked = true; tab = t; Build(); }
        public void ScreensLook(long creature, string name, long display, long newDisplay, string newName) { lookKind = "creature"; target = (creature, name, display); pickedDisplay = newDisplay; pickedName = newName; Build(); }
        public void ScreensImport(string label) { var s = skins.FirstOrDefault(x => x.Name.Equals(label, StringComparison.OrdinalIgnoreCase)) ?? skins.FirstOrDefault(); if (s != null) Choose(s); }
        public void ScreensGame(int index) { var l = overlays.Where(o => !o.Restored).ToList(); if (l.Count > 0) { sel = l[Math.Min(index, l.Count - 1)]; Build(); } }
    }
}
