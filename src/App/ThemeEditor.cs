using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using AndersCraftStudio.Core;
using DS = global::Studio.DesignSystem;

namespace AndersCraftStudio
{
    /// <summary>
    /// The theme editor: the six anchor colours with pickers, every single colour token, glow / glass / corners / ambient
    /// light / font / size / calm motion, a readability check, and a live preview drawn in the theme being edited.
    /// Built-in themes are never changed: editing one makes the person's own copy. Save, save as new, reset to the preset,
    /// delete, export and import (.acstheme files).
    /// </summary>
    public sealed class ThemeEditorWindow : Window
    {
        readonly MainWindow w;
        DS.StudioScheme draft;
        bool saved;                       // the draft exists in the person's themes
        readonly Border preview = new Border { CornerRadius = new CornerRadius(16), ClipToBounds = true };
        readonly StackPanel checks = new StackPanel();
        readonly StackPanel tokenList = new StackPanel();
        readonly TextBlock previewError = new TextBlock { TextWrapping = TextWrapping.Wrap };
        readonly DispatcherTimer debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        TextBox nameBox, tokenSearch;
        readonly Dictionary<string, (TextBox box, Border swatch)> anchors = new();
        public static ThemeEditorWindow Last;

        static readonly (string prop, string label, string hint)[] Anchors =
        {
            ("Background", "Page", "The window's background."),
            ("Surface", "Surfaces", "Panels, fields and lists, just above the page."),
            ("Deep", "Deep colour", "Main buttons, the selected tab, the crest and the light pooling behind selections."),
            ("Glow", "Second glow", "The glows and highlights next to the deep colour."),
            ("Accent", "Accent", "Titles' warm light, labels, the review button and the motes."),
            ("Text", "Text", "Body text. Hints and labels are softer shades of it."),
        };

        // ------------------------------------------------------------------------------------------------ opening
        /// <summary>Opens the editor. A built-in theme (or a new one) is edited as the person's own copy.</summary>
        public static void Open(MainWindow owner, DS.StudioScheme t, bool fresh = false)
        {
            var d = t.Clone();
            bool isSaved = t.Custom && !fresh && App.Themes.Saved.Any(x => x.Id == t.Id);
            if (!isSaved)
            {
                d.Id = ""; d.Custom = true; d.BasedOn = t.Custom ? t.BasedOn : t.Id; d.Overrides = new(t.Overrides);
                d.Name = App.Themes.UniqueName(fresh ? "My theme" : t.Name + " copy");
                d.Description = fresh ? "My own theme." : "My copy of " + t.Name + ".";
            }
            var win = new ThemeEditorWindow(owner, d, isSaved);
            if (owner.IsScreens) { win.WindowStartupLocation = WindowStartupLocation.Manual; win.Left = -20000; win.Top = -20000; win.ShowActivated = false; Last = win; win.Show(); return; }
            win.ShowDialog();
        }

        ThemeEditorWindow(MainWindow owner, DS.StudioScheme d, bool isSaved)
        {
            w = owner; draft = d; saved = isSaved;
            Owner = owner; Title = "Theme editor"; Width = 1240; Height = 860; MinWidth = 980; MinHeight = 640;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.CanResizeWithGrip;
            ShowInTaskbar = false; Background = U.R("Bg"); FontFamily = U.Font; Foreground = U.R("Text");
            WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 34, GlassFrameThickness = new Thickness(0), ResizeBorderThickness = new Thickness(6) });
            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) Close(); };
            debounce.Tick += (s, e) => { debounce.Stop(); Refresh(); };

            var grid = new Grid { Margin = new Thickness(26, 20, 26, 18) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(460) });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            grid.Children.Add(U.Scroll(BuildForm()));
            var right = new DockPanel();
            var ph = U.Stack(U.Eyebrow("Live preview"), U.T("Drawn in the theme you're editing. The whole app looks like this once you press Use this theme.", 12.5, "Muted", null, true, new Thickness(0, 0, 0, 10)));
            DockPanel.SetDock(ph, Dock.Top); right.Children.Add(ph);
            var errHost = new Border { Child = previewError }; DockPanel.SetDock(errHost, Dock.Bottom); right.Children.Add(errHost);
            right.Children.Add(preview);
            Grid.SetColumn(right, 2); grid.Children.Add(right);

            var foot = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
            foot.Children.Add(U.Btn("Use this theme", UseIt, "BtnPrimary", "Saves it and turns it on for the whole app."));
            foot.Children.Add(U.Btn("Save", () => SaveDraft(false), "Pill", "Keeps your changes as your own theme."));
            foot.Children.Add(U.Btn("Save as new…", () => SaveDraft(true), "Pill", "Keeps this as another theme, leaving the first one as it was."));
            foot.Children.Add(U.Btn("Reset to preset", ResetToPreset, "Pill.Quiet", "Puts every colour and setting back to the built-in theme this one came from. The name stays."));
            foot.Children.Add(U.Btn("Export…", () => ExportFile(this, draft), "Pill.Quiet", "Saves the theme as an .acstheme file to share."));
            if (saved) foot.Children.Add(U.Btn("Delete", DeleteIt, "Pill.Quiet", "Removes this theme of yours."));
            foot.Children.Add(U.Btn("Close", Close, "BtnGhost", "Closes the editor. Unsaved changes are dropped."));
            Grid.SetRow(foot, 1); Grid.SetColumnSpan(foot, 3); grid.Children.Add(foot);

            Content = U.Frame(new Border { Child = grid });
            Refresh();
        }

        // ------------------------------------------------------------------------------------------------ the form
        UIElement BuildForm()
        {
            var sp = new StackPanel();
            sp.Children.Add(U.Eyebrow("Theme editor"));
            nameBox = U.Box(draft.Name);
            nameBox.TextChanged += (s, e) => { draft.Name = nameBox.Text; };
            sp.Children.Add(U.Field("Name", saved ? "Your theme." : "A copy of " + DS.StudioScheme.ById(draft.BasedOn).Name + ": the built-in theme stays as it is.", nameBox));

            // colours
            var col = new StackPanel();
            col.Children.Add(U.H2("Colours"));
            col.Children.Add(U.T("Six colours set the whole design: every glow, gradient, title, selection and the crest are worked out from them. Type a colour (#RRGGBB) or press Pick.", 12.5, "Muted", null, true, new Thickness(0, 0, 0, 10)));
            foreach (var (prop, label, hint) in Anchors) col.Children.Add(ColourRow(prop, label, hint));
            sp.Children.Add(U.Card(col, new Thickness(22, 18, 22, 14)));

            // feel
            var feel = new StackPanel();
            feel.Children.Add(U.H2("Feel"));
            feel.Children.Add(SliderRow("Glow", "How strongly buttons, titles and selections glow.", 0, 200, draft.GlowStrength * 100, "%", v => draft.GlowStrength = v / 100));
            feel.Children.Add(SliderRow("Glass", "How solid the panels are: lower lets more of the light through.", 40, 200, draft.Glass * 100, "%", v => draft.Glass = v / 100));
            feel.Children.Add(SliderRow("Corners", "From nearly square to very round.", 25, 175, draft.Corners * 100, "%", v => draft.Corners = v / 100));
            feel.Children.Add(SliderRow("Ambient light", "The drifting light and motes behind everything. 0 turns them off.", 0, 150, draft.Ambient * 100, "%", v => draft.Ambient = v / 100));
            feel.Children.Add(SliderRow("Interface size", "Text and controls everywhere.", 80, 150, draft.UiScale * 100, "%", v => draft.UiScale = v / 100));
            var fonts = new ComboBox { Width = 320, HorizontalAlignment = HorizontalAlignment.Left, MaxDropDownHeight = 420 };
            fonts.Items.Add(new ComboBoxItem { Content = "The design's font (Segoe UI Variable)", Tag = "" });
            foreach (var f in Fonts.SystemFontFamilies.Select(f => f.Source).Where(n => !n.Contains('#')).Distinct().OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
                fonts.Items.Add(new ComboBoxItem { Content = f, Tag = f, FontFamily = new FontFamily(f) });
            fonts.SelectedItem = fonts.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals((string)i.Tag, draft.Font, StringComparison.OrdinalIgnoreCase)) ?? fonts.Items[0];
            fonts.SelectionChanged += (s, e) => { draft.Font = (string)((ComboBoxItem)fonts.SelectedItem).Tag; Changed(); };
            feel.Children.Add(U.Field("Font", "Any font installed on this PC.", fonts));
            var calm = new CheckBox { IsChecked = draft.Calm, Content = U.T("Calm: no moving light, shimmer or breathing", 13.5, "Text", null, false), ToolTip = "Windows' own \"Animation effects\" setting is always honoured as well." };
            calm.Checked += (s, e) => { draft.Calm = true; Changed(); }; calm.Unchecked += (s, e) => { draft.Calm = false; Changed(); };
            feel.Children.Add(calm);
            sp.Children.Add(U.Card(feel, new Thickness(22, 18, 22, 18)));

            // readability
            var rd = new StackPanel();
            rd.Children.Add(U.H2("Readability"));
            rd.Children.Add(checks);
            sp.Children.Add(U.Card(rd, new Thickness(22, 18, 22, 14)));

            // every token
            var adv = new StackPanel();
            adv.Children.Add(U.H2("Every colour token"));
            adv.Children.Add(U.T("Each colour the design uses, as this theme works it out. Type your own colours for any of them (gradients take several, comma-separated); Reset gives it back to the theme.", 12.5, "Muted", null, true, new Thickness(0, 0, 0, 10)));
            tokenSearch = U.Box("");
            tokenSearch.TextChanged += (s, e) => FillTokens();
            adv.Children.Add(U.WithPlaceholder(tokenSearch, "Find a token (for example Accent.Gradient, Text.Magic, Bleed.Accent, Glow)…"));
            tokenList.Margin = new Thickness(0, 10, 0, 0);
            adv.Children.Add(tokenList);
            var exp = new Expander { Header = U.T("Show every colour token", 14, "Text", FontWeights.SemiBold, false), Content = adv, IsExpanded = false };
            exp.Expanded += (s, e) => FillTokens();
            sp.Children.Add(U.Card(exp, new Thickness(22, 16, 22, 16)));
            return sp;
        }

        UIElement ColourRow(string prop, string label, string hint)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var text = U.Stack(U.T(label, 13.5, "Text", FontWeights.SemiBold, false), U.T(hint, 12, "Muted", null, true));
            text.Margin = new Thickness(0, 0, 12, 0); g.Children.Add(text);
            var sw = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(sw, 1); g.Children.Add(sw);
            var box = U.Box(Get(prop), true); box.VerticalAlignment = VerticalAlignment.Center;
            U.AutomationName(box, label + " colour");
            box.TextChanged += (s, e) => { var n = DS.StudioScheme.Norm(box.Text); if (n != null) { Set(prop, n.Length == 9 ? "#" + n.Substring(3) : n); sw.Background = DS.U.BrushOf(n); Changed(); } };
            Grid.SetColumn(box, 2); g.Children.Add(box);
            var pick = U.Btn("Pick…", null, "Pill", "Hue, strength and lightness sliders.");
            pick.Margin = new Thickness(10, 0, 0, 0); pick.VerticalAlignment = VerticalAlignment.Center;
            pick.Click += (s, e) => Picker(pick, box);
            Grid.SetColumn(pick, 3); g.Children.Add(pick);
            sw.Background = DS.U.BrushOf(Get(prop));
            anchors[prop] = (box, sw);
            return g;
        }

        /// <summary>A small colour picker: hue, strength (saturation) and lightness.</summary>
        void Picker(FrameworkElement anchor, TextBox box)
        {
            var (h, s, l) = DS.StudioScheme.Hsl(DS.StudioScheme.Rgb(box.Text));
            var sw = new Border { Height = 40, CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 0, 12), Background = DS.U.BrushOf(box.Text) };
            Slider Sl(double max, double v) => new Slider { Minimum = 0, Maximum = max, Value = v, Width = 260, Margin = new Thickness(0, 2, 0, 10) };
            var hs = Sl(360, h); var ss = Sl(100, s * 100); var ls = Sl(100, l * 100);
            void Upd()
            {
                var hex = "#" + DS.StudioScheme.Hex6(DS.StudioScheme.FromHsl(hs.Value, ss.Value / 100, ls.Value / 100));
                sw.Background = DS.U.BrushOf(hex); box.Text = hex;
            }
            hs.ValueChanged += (a, b) => Upd(); ss.ValueChanged += (a, b) => Upd(); ls.ValueChanged += (a, b) => Upd();
            var body = U.Stack(sw, U.T("Hue", 12.5, "Muted", null, false), hs, U.T("Strength", 12.5, "Muted", null, false), ss, U.T("Lightness", 12.5, "Muted", null, false), ls);
            var pop = new Popup { PlacementTarget = anchor, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true,
                Child = new Border { Background = U.R("Panel2"), CornerRadius = new CornerRadius(16), Padding = new Thickness(18, 16, 18, 8), Child = body, Effect = (System.Windows.Media.Effects.Effect)Application.Current.Resources["Elevation.2"] } };
            pop.IsOpen = true;
        }

        UIElement SliderRow(string label, string hint, double min, double max, double value, string unit, Action<double> set)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
            var text = U.Stack(U.T(label, 13.5, "Text", FontWeights.SemiBold, false), U.T(hint, 12, "Muted", null, true));
            text.Margin = new Thickness(0, 0, 12, 0); g.Children.Add(text);
            var sl = new Slider { Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max), VerticalAlignment = VerticalAlignment.Center, IsSnapToTickEnabled = true, TickFrequency = 5 };
            U.AutomationName(sl, label);
            var val = U.T(Math.Round(sl.Value) + unit, 13, "Text", FontWeights.SemiBold, false); val.VerticalAlignment = VerticalAlignment.Center; val.TextAlignment = TextAlignment.Right;
            sl.ValueChanged += (s, e) => { val.Text = Math.Round(sl.Value) + unit; set(sl.Value); Changed(); };
            Grid.SetColumn(sl, 1); g.Children.Add(sl);
            Grid.SetColumn(val, 2); g.Children.Add(val);
            return g;
        }

        void FillTokens()
        {
            tokenList.Children.Clear();
            List<(string key, List<string> colours)> all;
            try { all = DS.StudioLook.TokensOf(draft); } catch (Exception ex) { tokenList.Children.Add(U.T("The tokens couldn't be listed: " + Friendly.Text(ex), 12.5, "Bad")); return; }
            var q = (tokenSearch?.Text ?? "").Trim();
            var shown = all.Where(t => q.Length == 0 || t.key.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0).Take(80).ToList();
            foreach (var (key, colours) in shown)
            {
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var name = U.T(key, 12.5, draft.Overrides.ContainsKey(key) ? "Amber" : "Text", FontWeights.SemiBold, false); name.FontFamily = U.Mono; name.VerticalAlignment = VerticalAlignment.Center; name.ToolTip = draft.Overrides.ContainsKey(key) ? "Your own colours." : "Worked out from the theme's colours.";
                g.Children.Add(name);
                var sws = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
                foreach (var c in colours.Take(4)) sws.Children.Add(new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 4, 0), Background = DS.U.BrushOf(c) });
                Grid.SetColumn(sws, 1); g.Children.Add(sws);
                var box = U.Box(string.Join(", ", colours), true); box.FontSize = 12;
                var k = key;
                void Commit() { var vals = box.Text.Split(',').Select(DS.StudioScheme.Norm).Where(x => x != null).ToList(); if (vals.Count == 0) return; draft.Overrides[k] = string.Join(",", vals); Changed(); }
                box.LostKeyboardFocus += (s, e) => Commit();
                box.KeyDown += (s, e) => { if (e.Key == Key.Enter) { Commit(); e.Handled = true; } };
                Grid.SetColumn(box, 2); g.Children.Add(box);
                var reset = U.Btn("Reset", () => { draft.Overrides.Remove(k); Changed(); FillTokens(); }, "BtnGhost", "Back to the theme's own colours for this token.");
                reset.IsEnabled = draft.Overrides.ContainsKey(key); reset.Margin = new Thickness(8, 0, 0, 0);
                Grid.SetColumn(reset, 3); g.Children.Add(reset);
                tokenList.Children.Add(U.Strip(g, new Thickness(12, 6, 8, 6), false));
            }
            if (all.Count > shown.Count) tokenList.Children.Add(U.T($"{shown.Count} of {all.Count} shown. Type part of a name to find others.", 12, "Muted", null, true, new Thickness(4, 6, 0, 0)));
        }

        string Get(string prop) => (string)typeof(DS.StudioScheme).GetProperty(prop).GetValue(draft);
        void Set(string prop, string v) => typeof(DS.StudioScheme).GetProperty(prop).SetValue(draft, v);

        void Changed() { debounce.Stop(); debounce.Start(); }

        // ------------------------------------------------------------------------------------------------ preview + checks
        void Refresh()
        {
            checks.Children.Clear();
            var probs = draft.Check();
            if (probs.Count == 0) checks.Children.Add(U.CheckRow(U.Check.Ok, "All readable", "Text, hints, the accent and button labels all pass the WCAG contrast checks.", null, 120));
            foreach (var p in probs) checks.Children.Add(U.CheckRow(p.Serious ? U.Check.Bad : U.Check.Warn, p.Serious ? "Hard to read" : "Worth a look", p.Text, null, 120));
            try
            {
                var dict = DS.StudioLook.Build(draft);
                preview.Resources = dict;
                preview.Child = PreviewContent(dict);
                previewError.Text = "";
            }
            catch (Exception ex) { previewError.Text = "The preview couldn't be drawn: " + Friendly.Text(ex); }
        }

        /// <summary>A small piece of Studio drawn only from the preview's own resources, so it shows the theme being edited.</summary>
        UIElement PreviewContent(ResourceDictionary res)
        {
            T Ref<T>(T el, DependencyProperty p, string key) where T : FrameworkElement { el.SetResourceReference(p, key); return el; }
            TextBlock Tx(string text, double size, string brush, FontWeight? wt = null) { var t = new TextBlock { Text = text, FontSize = size, FontWeight = wt ?? FontWeights.Normal, TextWrapping = TextWrapping.Wrap }; t.SetResourceReference(TextBlock.ForegroundProperty, brush); t.SetResourceReference(TextBlock.FontFamilyProperty, "UiFont"); return t; }

            var root = new Grid();
            root.SetResourceReference(Panel.BackgroundProperty, "Bg");
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // rail
            var rail = new StackPanel { Margin = new Thickness(10, 14, 6, 0) };
            var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 0, 14) };
            brand.Children.Add(DS.U.SwordsCrest(26, res));
            var bn = Tx("Studio", 13, "Amber", FontWeights.Bold); bn.Margin = new Thickness(8, 0, 0, 0); bn.VerticalAlignment = VerticalAlignment.Center; brand.Children.Add(bn);
            rail.Children.Add(brand);
            foreach (var (n, on) in new[] { ("Home", false), ("Creatures", true), ("Spells", false) })
            {
                var rb = new RadioButton { Content = n, GroupName = "pv-nav", IsChecked = on, IsHitTestVisible = false, Focusable = false };
                rb.SetResourceReference(StyleProperty, "NavBtn.Dense");
                rail.Children.Add(rb);
            }
            root.Children.Add(rail);

            // page
            var page = new StackPanel { Margin = new Thickness(6, 14, 14, 14) };
            var hero = new Border { Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 0, 0, 12) };
            Ref(hero, Border.BackgroundProperty, "Fill.Bleed"); Ref(hero, Border.CornerRadiusProperty, "Radius.Hero");
            var title = Tx("Creatures", 22, "Text.Magic", FontWeights.SemiBold); title.SetResourceReference(EffectProperty, "Glow.Title");
            var line = new Border { Width = 40, Height = 3, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
            Ref(line, Border.BackgroundProperty, "Text.Magic");
            hero.Child = new StackPanel { Children = { title, Tx("Find a creature and change it with plain fields.", 11.5, "Muted"), line } };
            page.Children.Add(hero);

            var card = new Border { Padding = new Thickness(16, 12, 16, 14), Margin = new Thickness(0, 0, 0, 12) };
            Ref(card, Border.BackgroundProperty, "Card.Surface"); Ref(card, Border.CornerRadiusProperty, "Radius.Card"); Ref(card, EffectProperty, "Glow.Card");
            var cs = new StackPanel();
            var eb = Tx("GUIDE · BASICS", 10, "Amber", FontWeights.Bold); eb.SetResourceReference(EffectProperty, "Glow.Text"); cs.Children.Add(eb);
            cs.Children.Add(Tx("Hogger", 16, "TextStrong", FontWeights.SemiBold));
            cs.Children.Add(Tx("Level 11 · Elite · Gnoll", 11.5, "Muted"));
            var segs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-2, 8, 0, 8) };
            foreach (var (n, on) in new[] { ("Basics", true), ("Stats", false), ("Loot", false) })
            {
                var rb = new RadioButton { Content = n, GroupName = "pv-seg", IsChecked = on, IsHitTestVisible = false, Focusable = false };
                rb.SetResourceReference(StyleProperty, "SegBtn"); segs.Children.Add(rb);
            }
            cs.Children.Add(segs);
            cs.Children.Add(Tx("Name", 11.5, "Text", FontWeights.SemiBold));
            cs.Children.Add(new TextBox { Text = "Hogger", Margin = new Thickness(0, 4, 0, 8), IsReadOnly = false, Focusable = false });
            cs.Children.Add(new CheckBox { IsChecked = true, Content = "Elite", IsHitTestVisible = false, Focusable = false, Margin = new Thickness(0, 0, 0, 10) });
            var btns = new WrapPanel();
            var b1 = new Button { Content = "Stage edits", IsHitTestVisible = false, Focusable = false, Margin = new Thickness(0, 0, 8, 6) }; b1.SetResourceReference(StyleProperty, "BtnPrimary"); btns.Children.Add(b1);
            var b2 = new Button { Content = "Duplicate", IsHitTestVisible = false, Focusable = false, Margin = new Thickness(0, 0, 8, 6) }; b2.SetResourceReference(StyleProperty, "Pill"); btns.Children.Add(b2);
            var b3 = new Button { Content = "3 staged · Review", IsHitTestVisible = false, Focusable = false, Margin = new Thickness(0, 0, 8, 6) }; b3.SetResourceReference(StyleProperty, "BtnAmber"); btns.Children.Add(b3);
            cs.Children.Add(btns);
            card.Child = cs;
            page.Children.Add(card);

            var list = new ListBox { IsHitTestVisible = false, Focusable = false, Height = 112 };
            foreach (var n in new[] { "Flesh Eater · level 24", "Kobold Vermin · level 1", "Forest Spider · level 5" }) list.Items.Add(n);
            list.SelectedIndex = 1;
            page.Children.Add(list);

            var status = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            foreach (var (t, bg, fg) in new[] { ("ok", "OkBg", "Ok"), ("problem", "BadBg", "Bad"), ("staged", "AmberDim", "Amber") })
            {
                var pill = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 3, 9, 3), Margin = new Thickness(0, 0, 6, 0), Child = Tx(t, 11, fg, FontWeights.SemiBold) };
                Ref(pill, Border.BackgroundProperty, bg); status.Children.Add(pill);
            }
            page.Children.Add(status);
            Grid.SetColumn(page, 1); root.Children.Add(page);
            if (draft.UiScale != 1) root.LayoutTransform = new ScaleTransform(Math.Min(1.15, draft.UiScale), Math.Min(1.15, draft.UiScale));
            return root;
        }

        // ------------------------------------------------------------------------------------------------ actions
        DS.StudioScheme Store(bool asNew)
        {
            draft.Name = App.Themes.UniqueNameFor(draft.Name, asNew || !saved ? null : draft.Id);
            if (asNew || !saved) draft.Id = "";
            App.Themes.Put(draft);
            var stored = App.Themes.Saved.Last(t => t.Name == draft.Name);
            draft = stored.Clone(); saved = true;
            App.Themes.Save();
            return stored;
        }

        void SaveDraft(bool asNew)
        {
            if (asNew)
            {
                var n = TextAsk.Ask(this, "Save as new theme", "A name for the new theme.", draft.Name + " 2");
                if (string.IsNullOrWhiteSpace(n)) return;
                draft.Name = n; nameBox.Text = n;
            }
            try { var t = Store(asNew); nameBox.Text = t.Name; w.Toast($"Saved \"{t.Name}\". Settings › Look lists it.", "ok"); }
            catch (Exception ex) { DS.StudioDialog.Show(this, "The theme couldn't be saved: " + Friendly.Text(ex), "Theme editor", MessageBoxButton.OK, MessageBoxImage.Warning); }
        }

        void UseIt()
        {
            var bad = draft.Check().Where(p => p.Serious).ToList();
            if (bad.Count > 0 && DS.StudioDialog.Show(this, string.Join("\n", bad.Select(p => "• " + p.Text)) + "\n\nUse it anyway?", "Hard to read", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            DS.StudioScheme t;
            try { t = Store(false); }
            catch (Exception ex) { DS.StudioDialog.Show(this, "The theme couldn't be saved: " + Friendly.Text(ex), "Theme editor", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            Close();
            w.UseTheme(t);
        }

        void ResetToPreset()
        {
            var p = App.Themes.ResetToPreset(draft);
            p.Id = draft.Id; p.Name = draft.Name; p.Description = draft.Description;
            draft = p;
            foreach (var (prop, _, _) in Anchors) { anchors[prop].box.Text = Get(prop); }
            Content = null;
            var fresh = new ThemeEditorWindow(w, draft, saved) { Left = Left, Top = Top, Width = Width, Height = Height, WindowStartupLocation = WindowStartupLocation.Manual };
            Close();
            fresh.ShowDialog();
        }

        void DeleteIt()
        {
            if (DS.StudioDialog.Show(this, $"Delete your theme \"{draft.Name}\"? Built-in themes aren't affected.", "Delete theme", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            bool wasActive = App.Themes.Active == draft.Id;
            App.Themes.Delete(draft.Id);
            try { App.Themes.Save(); } catch { }
            Close();
            if (wasActive) w.UseTheme(DS.StudioScheme.Default);
        }

        // ------------------------------------------------------------------------------------------------ files
        public static void ExportFile(Window owner, DS.StudioScheme t)
        {
            var d = new Microsoft.Win32.SaveFileDialog { Title = "Export theme", FileName = string.Concat((t.Name ?? "theme").Split(Path.GetInvalidFileNameChars())) + ".acstheme", Filter = "AndersCraft Studio theme (*.acstheme)|*.acstheme|All files (*.*)|*.*", DefaultExt = ".acstheme" };
            if (d.ShowDialog(owner) != true) return;
            try
            {
                var c = t.Clone(); c.Custom = true; if (!t.Custom) c.BasedOn = t.Id;
                File.WriteAllText(d.FileName, c.Export());
                (owner as MainWindow ?? MainWindow.Instance)?.Toast("Exported to " + d.FileName, "ok");
            }
            catch (Exception ex) { DS.StudioDialog.Show(owner, "The theme couldn't be written: " + Friendly.Text(ex), "Export theme", MessageBoxButton.OK, MessageBoxImage.Warning); }
        }

        public static void ImportFile(MainWindow owner)
        {
            var d = new Microsoft.Win32.OpenFileDialog { Title = "Import a theme", Filter = "AndersCraft Studio theme (*.acstheme;*.json)|*.acstheme;*.json|All files (*.*)|*.*" };
            if (d.ShowDialog(owner) != true) return;
            string text;
            try { var fi = new FileInfo(d.FileName); if (fi.Length > 512 * 1024) throw new InvalidDataException("That file is too big to be a theme."); text = File.ReadAllText(d.FileName); }
            catch (Exception ex) { DS.StudioDialog.Show(owner, "The file couldn't be read: " + Friendly.Text(ex), "Import a theme", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            var t = DS.StudioScheme.Import(text, out var why);
            if (t == null) { DS.StudioDialog.Show(owner, why, "Import a theme", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            t.Id = ""; t.Name = App.Themes.UniqueName(t.Name);
            App.Themes.Put(t);
            try { App.Themes.Save(); } catch { }
            var stored = App.Themes.Saved.Last();
            owner.Toast($"Imported \"{stored.Name}\". Check it in the editor, then Use this theme.", "ok");
            Open(owner, stored);
        }
    }
}
