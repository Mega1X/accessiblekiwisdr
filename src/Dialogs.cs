// Standard dialogs: ask for a value, show read-only text, choose a receiver,
// and manage bookmarks. All ordinary Windows controls, so screen readers
// read them without help.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace KiwiAccessible
{
    static class Ui
    {
        public static Font Font => new Font("Segoe UI", 10.5f);

        public static string Plain(string label) => label.Replace("&&", "\u0001").Replace("&", "").Replace("\u0001", "&");
    }

    class AskDialog : Form
    {
        readonly TextBox box;

        public string Value => box.Text.Trim();

        public AskDialog(string title, string prompt, string value, bool secret = false)
        {
            Text = title;
            Font = Ui.Font;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = MaximizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(520, 150);

            var label = new Label { Text = prompt, AutoSize = false, Bounds = new Rectangle(12, 10, 496, 48), TabIndex = 0 };
            box = new TextBox { Bounds = new Rectangle(12, 62, 496, 28), Text = value ?? "", TabIndex = 1, AccessibleName = Ui.Plain(prompt).TrimEnd(':'), UseSystemPasswordChar = secret };
            var ok = new Button { Text = "OK", Bounds = new Rectangle(332, 106, 84, 32), DialogResult = DialogResult.OK, TabIndex = 2 };
            var cancel = new Button { Text = "Cancel", Bounds = new Rectangle(424, 106, 84, 32), DialogResult = DialogResult.Cancel, TabIndex = 3 };
            AcceptButton = ok;
            CancelButton = cancel;
            Controls.AddRange(new Control[] { label, box, ok, cancel });
            Shown += (s, e) => { box.Focus(); box.SelectAll(); };
        }

        // null when cancelled. allowEmpty: OK on an empty box returns "".
        public static string Ask(IWin32Window owner, string title, string prompt, string value = "", bool allowEmpty = false, bool secret = false)
        {
            using (var d = new AskDialog(title, prompt, value, secret))
            {
                if (d.ShowDialog(owner) != DialogResult.OK) return null;
                return d.Value != "" || allowEmpty ? d.Value : null;
            }
        }
    }

    class TextDialog : Form
    {
        public TextDialog(string title, string text)
        {
            Text = title;
            Font = Ui.Font;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            ClientSize = new Size(760, 560);
            var box = new TextBox
            {
                Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = true,
                Text = text.Replace("\r\n", "\n").Replace("\n", "\r\n"), Dock = DockStyle.Fill,
                AccessibleName = title, TabIndex = 0, BackColor = SystemColors.Window,
            };
            var close = new Button { Text = "Close", Dock = DockStyle.Bottom, Height = 36, DialogResult = DialogResult.Cancel, TabIndex = 1 };
            CancelButton = close;
            Controls.Add(box);
            Controls.Add(close);
            Shown += (s, e) => { box.Focus(); box.Select(0, 0); };
        }

        public static void Show(IWin32Window owner, string title, string text)
        {
            using (var d = new TextDialog(title, text)) d.ShowDialog(owner);
        }
    }

    class ReceiverDialog : Form
    {
        static ReceiverDirectory.Result cache;

        readonly Settings settings;
        readonly TextBox search;
        readonly ComboBox sort;
        readonly CheckBox freeOnly, favOnly, covers;
        readonly ListBox list;
        readonly Label status;
        readonly Button favButton;
        readonly string current;
        readonly double currentKHz;
        List<Receiver> shown = new List<Receiver>();

        public string ChosenUrl { get; private set; }

        public ReceiverDialog(Settings settings, string query, string currentUrl, double currentKHz, bool favouritesOnly)
        {
            this.settings = settings;
            this.currentKHz = currentKHz;
            current = currentUrl == null ? null : Net.HostKey(currentUrl);
            Text = "Choose a receiver";
            Font = Ui.Font;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            ClientSize = new Size(900, 620);
            AutoScaleMode = AutoScaleMode.Font;

            var lSearch = new Label { Text = "&Search:", AutoSize = true, Location = new Point(12, 14), TabIndex = 0 };
            search = new TextBox { Bounds = new Rectangle(100, 10, 420, 28), Text = query ?? "", TabIndex = 1, AccessibleName = "Search" };
            var lSort = new Label { Text = "Sor&t by:", AutoSize = true, Location = new Point(536, 14), TabIndex = 2 };
            sort = new AccessibleComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Bounds = new Rectangle(616, 10, 272, 28), TabIndex = 3, AccessibleName = "Sort by" };
            foreach (var n in ReceiverDirectory.SortNames) sort.Items.Add(n);
            sort.SelectedIndex = Math.Max(0, Math.Min(sort.Items.Count - 1, settings.ServerSort));

            freeOnly = new CheckBox { Text = "Only receivers with a &free channel", AutoSize = true, Location = new Point(12, 46), Checked = settings.FreeOnly, TabIndex = 4 };
            favOnly = new CheckBox { Text = "Favour&ites only", AutoSize = true, Location = new Point(330, 46), Checked = favouritesOnly, TabIndex = 5 };
            covers = new CheckBox { Text = $"C&overs {Fmt.KHz(currentKHz)}", AutoSize = true, Location = new Point(500, 46), Checked = false, TabIndex = 6 };

            var lList = new Label { Text = "&Receivers:", AutoSize = true, Location = new Point(12, 78), TabIndex = 7 };
            list = new ListBox
            {
                Bounds = new Rectangle(12, 102, 876, 430), TabIndex = 8, AccessibleName = "Receivers",
                IntegralHeight = false, HorizontalScrollbar = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            };
            status = new Label { AutoSize = false, Bounds = new Rectangle(12, 538, 876, 24), Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
            var connect = new Button { Text = "&Connect", Bounds = new Rectangle(330, 572, 96, 36), TabIndex = 9, Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
            var details = new Button { Text = "&Details", Bounds = new Rectangle(432, 572, 90, 36), TabIndex = 10, Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
            favButton = new Button { Text = "&Add to favourites", Bounds = new Rectangle(528, 572, 170, 36), TabIndex = 11, Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
            var refresh = new Button { Text = "R&eload lists", Bounds = new Rectangle(704, 572, 110, 36), TabIndex = 12, Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
            var cancel = new Button { Text = "Cancel", Bounds = new Rectangle(820, 572, 68, 36), DialogResult = DialogResult.Cancel, TabIndex = 13, Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
            AcceptButton = connect;
            CancelButton = cancel;
            Controls.AddRange(new Control[] { lSearch, search, lSort, sort, freeOnly, favOnly, covers, lList, list, status, connect, details, favButton, refresh, cancel });

            connect.Click += (s, e) => Choose();
            list.DoubleClick += (s, e) => Choose();
            details.Click += (s, e) => ShowDetails();
            favButton.Click += (s, e) => ToggleFavourite();
            refresh.Click += async (s, e) => { cache = null; await LoadList(); };
            search.TextChanged += (s, e) => Fill(false);
            freeOnly.CheckedChanged += (s, e) => { settings.FreeOnly = freeOnly.Checked; Fill(false); };
            favOnly.CheckedChanged += (s, e) => Fill(false);
            covers.CheckedChanged += (s, e) => Fill(false);
            sort.SelectedIndexChanged += (s, e) =>
            {
                if (sort.SelectedIndex == ReceiverDirectory.SortNearest && MyPosition() == null)
                {
                    var v = AskDialog.Ask(this, "Your location", "To sort by distance, type your grid locator (for example IO91wm) or latitude and longitude (for example 51.5, -0.1):", settings.MyLocation);
                    if (v != null) settings.MyLocation = v;
                    if (MyPosition() == null) { Speech.Speak("Location not understood."); }
                }
                settings.ServerSort = sort.SelectedIndex;
                Fill(false);
            };
            list.SelectedIndexChanged += (s, e) => UpdateFavButton();
            search.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Down && list.Items.Count > 0) { e.Handled = true; list.Focus(); if (list.SelectedIndex < 0) list.SelectedIndex = 0; }
            };
            list.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.F && e.Control) { e.Handled = true; ToggleFavourite(); }
                if (e.KeyCode == Keys.Space && e.Modifiers == Keys.None) { e.Handled = true; ShowDetails(); }
            };
            Shown += async (s, e) => { Activate(); list.Focus(); await LoadList(); };
            FormClosed += (s, e) => settings.Save();
        }

        (double lat, double lon)? MyPosition()
        {
            var g = ReceiverDirectory.FromGrid(settings.MyLocation);
            if (g != null) return g;
            var m = System.Text.RegularExpressions.Regex.Match(settings.MyLocation ?? "", @"^\s*(-?\d+(?:\.\d+)?)\s*[, ]\s*(-?\d+(?:\.\d+)?)\s*$");
            if (m.Success) return (double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
            return null;
        }

        async Task LoadList()
        {
            if (cache == null || (DateTime.Now - cache.Loaded).TotalMinutes > 15)
            {
                list.Items.Clear();
                list.Items.Add("Loading the receiver lists...");
                status.Text = "Loading the receiver lists from " + 4 + " directories...";
                Speech.Speak("Loading the receiver lists.");
                try { cache = await ReceiverDirectory.Load(); }
                catch (Exception ex)
                {
                    list.Items.Clear();
                    list.Items.Add("Could not load the receiver lists.");
                    status.Text = "Could not load the receiver lists: " + ex.Message;
                    Speech.Speak(status.Text);
                    return;
                }
                if (IsDisposed) return;
            }
            Fill(true);
            Speech.Speak(status.Text);
        }

        public static Task<ReceiverDirectory.Result> Cached() =>
            cache != null ? Task.FromResult(cache) : ReceiverDirectory.Load().ContinueWith(t => cache = t.Result, TaskScheduler.FromCurrentSynchronizationContext());

        public static ReceiverDirectory.Result CacheOrNull => cache;

        public static string Describe(Receiver r, (double lat, double lon)? me, bool favourite, bool countryFirst = false)
        {
            var parts = new List<string> { r.Name == "" ? Net.HostKey(r.Url) : r.Name };
            if (r.Location != "" && r.Name.IndexOf(r.Location, StringComparison.OrdinalIgnoreCase) < 0) parts.Add(r.Location);
            // the country, unless the owner's own text already says it
            bool said = (r.Name + " " + r.Location).IndexOf(r.Country, StringComparison.OrdinalIgnoreCase) >= 0;
            if (!countryFirst && r.Country != Countries.Unknown && !said) parts.Add(r.Country);
            if (r.Offline) parts.Add("offline");
            else if (r.Free >= 0) parts.Add(r.Free == 0 ? "all channels in use" : $"{r.Free} of {r.Channels} channels free");
            if (r.Antenna != "") parts.Add("antenna " + r.Antenna);
            if (r.Snr > 0) parts.Add($"SNR {r.Snr} dB");
            if (me != null && r.Lat.HasValue && r.Lon.HasValue)
                parts.Add($"{ReceiverDirectory.DistanceKm(me.Value.lat, me.Value.lon, r.Lat.Value, r.Lon.Value):N0} km");
            if (favourite) parts.Add("favourite");
            if (r.Sources.Count == 1 && r.Sources[0] == "skywavelinux") parts.Add("from an older list");
            var line = string.Join(", ", parts);
            return countryFirst ? r.Country + ": " + line : line;
        }

        void Fill(bool selectCurrent)
        {
            if (cache == null) return;
            string keep = !selectCurrent && list.SelectedIndex >= 0 && list.SelectedIndex < shown.Count ? shown[list.SelectedIndex].Key : null;
            var me = MyPosition();
            var favKeys = favOnly.Checked ? new HashSet<string>(settings.Favourites.Select(f => Net.HostKey(f.Url))) : null;
            var webOnly = new HashSet<string>(settings.WebPageOnly);
            shown = ReceiverDirectory.Filter(cache.Receivers, search.Text, freeOnly.Checked, favKeys, sort.SelectedIndex, me?.lat, me?.lon, covers.Checked ? currentKHz : (double?)null, webOnly);
            int hidden = cache.Receivers.Count(r => r.AppSlots == 0 || webOnly.Contains(r.Key));
            // favourites that no directory lists any more still show when "Favourites only" is on
            if (favOnly.Checked)
                foreach (var f in settings.Favourites)
                    if (!shown.Any(r => r.Key == Net.HostKey(f.Url)) && !cache.Receivers.Any(r => r.Key == Net.HostKey(f.Url)))
                        shown.Add(new Receiver { Name = f.Name, Url = f.Url });
            list.BeginUpdate();
            list.Items.Clear();
            bool byCountry = sort.SelectedIndex == ReceiverDirectory.SortCountry;
            foreach (var r in shown) list.Items.Add(Describe(r, me, settings.IsFavourite(r.Url), byCountry));
            if (shown.Count == 0) list.Items.Add("No receivers match.");
            list.EndUpdate();
            string want = selectCurrent ? current : keep;
            int idx = want == null ? -1 : shown.FindIndex(r => r.Key == want);
            list.SelectedIndex = idx >= 0 ? idx : (list.Items.Count > 0 ? 0 : -1);
            var filters = new List<string>();
            if (freeOnly.Checked) filters.Add("with a free channel");
            if (favOnly.Checked) filters.Add("in your favourites");
            if (covers.Checked) filters.Add("covering " + Fmt.KHz(currentKHz));
            if (search.Text.Trim() != "") filters.Add($"matching \"{search.Text.Trim()}\"");
            status.Text = $"{shown.Count} of {cache.Receivers.Count} receivers{(filters.Count > 0 ? " " + string.Join(", ", filters) : "")}. {hidden} more allow only their own web page and are left out.";
            UpdateFavButton();
        }

        Receiver Selected => list.SelectedIndex >= 0 && list.SelectedIndex < shown.Count ? shown[list.SelectedIndex] : null;

        void UpdateFavButton()
        {
            var r = Selected;
            favButton.Text = r != null && settings.IsFavourite(r.Url) ? "Remove from f&avourites" : "&Add to favourites";
        }

        void ToggleFavourite()
        {
            var r = Selected;
            if (r == null) return;
            if (settings.IsFavourite(r.Url))
            {
                settings.Favourites.RemoveAll(f => Net.HostKey(f.Url) == r.Key);
                Speech.Speak("Removed from favourites.");
            }
            else
            {
                settings.Favourites.Add(new Favourite { Url = r.Url, Name = r.Name });
                Speech.Speak("Added to favourites.");
            }
            settings.Save();
            int i = list.SelectedIndex;
            Fill(false);
            if (i >= 0 && i < list.Items.Count) list.SelectedIndex = i;
        }

        void ShowDetails()
        {
            var r = Selected;
            if (r == null) return;
            TextDialog.Show(this, "Receiver details", Details(r, MyPosition()));
        }

        public static string Details(Receiver r, (double lat, double lon)? me)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Name: " + (r.Name == "" ? "not given" : r.Name));
            sb.AppendLine("Address: " + r.Url);
            if (r.Location != "") sb.AppendLine("Location: " + r.Location);
            sb.AppendLine("Country: " + (r.Country == Countries.Unknown ? "not known" : r.Country));
            if (r.Grid != "") sb.AppendLine("Grid locator: " + r.Grid);
            if (me != null && r.Lat.HasValue && r.Lon.HasValue) sb.AppendLine($"Distance: {ReceiverDirectory.DistanceKm(me.Value.lat, me.Value.lon, r.Lat.Value, r.Lon.Value):N0} km");
            if (r.Offline) sb.AppendLine("Status: offline");
            if (r.Users >= 0) sb.AppendLine($"Listeners: {r.Users}" + (r.Channels > 0 ? $" on {r.Channels} channels" : ""));
            if (r.Antenna != "") sb.AppendLine("Antenna: " + r.Antenna);
            var range = r.Range;
            if (range != null) sb.AppendLine($"Frequency range: {Fmt.KHz(range.Value.lo)} to {Fmt.KHz(range.Value.hi)}");
            if (r.Snr > 0) sb.AppendLine($"Signal-to-noise score: {r.Snr} dB");
            if (r.AppSlots >= 0) sb.AppendLine(r.AppSlots == 0 ? "Programs other than the web page: not allowed" : $"Programs other than the web page: up to {r.AppSlots} at a time");
            if (r.Hardware != "") sb.AppendLine("Hardware: " + r.Hardware);
            if (r.Software != "") sb.AppendLine("Software: " + r.Software);
            if (r.Sources.Count > 0) sb.AppendLine("Listed by: " + string.Join(", ", r.Sources));
            return sb.ToString();
        }

        void Choose()
        {
            var r = Selected;
            if (r == null) return;
            ChosenUrl = r.Url;
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    class BookmarkDialog : Form
    {
        readonly Settings settings;
        readonly ListBox list;
        public Bookmark Chosen { get; private set; }

        public BookmarkDialog(Settings settings)
        {
            this.settings = settings;
            Text = "Bookmarks";
            Font = Ui.Font;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            ClientSize = new Size(640, 460);

            var lList = new Label { Text = "&Bookmarks:", AutoSize = true, Location = new Point(12, 12), TabIndex = 0 };
            list = new ListBox
            {
                Bounds = new Rectangle(12, 36, 616, 360), TabIndex = 1, AccessibleName = "Bookmarks", IntegralHeight = false,
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            };
            var tune = new Button { Text = "&Tune", Bounds = new Rectangle(244, 410, 90, 36), TabIndex = 2, Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
            var rename = new Button { Text = "&Rename", Bounds = new Rectangle(340, 410, 90, 36), TabIndex = 3, Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
            var delete = new Button { Text = "&Delete", Bounds = new Rectangle(436, 410, 90, 36), TabIndex = 4, Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
            var close = new Button { Text = "Close", Bounds = new Rectangle(532, 410, 96, 36), DialogResult = DialogResult.Cancel, TabIndex = 5, Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
            AcceptButton = tune;
            CancelButton = close;
            Controls.AddRange(new Control[] { lList, list, tune, rename, delete, close });

            tune.Click += (s, e) => Choose();
            list.DoubleClick += (s, e) => Choose();
            rename.Click += (s, e) => Rename();
            delete.Click += (s, e) => Delete();
            list.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Delete) { e.Handled = true; Delete(); }
                if (e.KeyCode == Keys.F2) { e.Handled = true; Rename(); }
            };
            Shown += (s, e) => { Fill(0); list.Focus(); };
        }

        public static string Describe(Bookmark b) => $"{b.Name}, {Fmt.KHz(b.KHz)}, {Modes.Name(b.Mode)}";

        void Fill(int select)
        {
            list.Items.Clear();
            foreach (var b in settings.Bookmarks) list.Items.Add(Describe(b));
            if (settings.Bookmarks.Count == 0) list.Items.Add("No bookmarks yet. Press Ctrl+D in the main window to add one.");
            list.SelectedIndex = list.Items.Count == 0 ? -1 : Math.Max(0, Math.Min(select, list.Items.Count - 1));
        }

        Bookmark Selected => list.SelectedIndex >= 0 && list.SelectedIndex < settings.Bookmarks.Count ? settings.Bookmarks[list.SelectedIndex] : null;

        void Choose()
        {
            if (Selected == null) return;
            Chosen = Selected;
            DialogResult = DialogResult.OK;
            Close();
        }

        void Rename()
        {
            var b = Selected;
            if (b == null) return;
            var v = AskDialog.Ask(this, "Rename bookmark", "Name:", b.Name);
            if (v == null) return;
            b.Name = v;
            settings.Save();
            Fill(list.SelectedIndex);
        }

        void Delete()
        {
            var b = Selected;
            if (b == null) return;
            int i = list.SelectedIndex;
            settings.Bookmarks.Remove(b);
            settings.Save();
            Speech.Speak("Deleted " + b.Name + ".");
            Fill(i);
        }
    }
}
