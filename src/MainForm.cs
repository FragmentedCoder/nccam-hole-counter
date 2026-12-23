using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Printing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace NccamHoleCounter
{
    public class MainForm : Form
    {
        readonly List<ProgramResult> programs = new List<ProgramResult>();
        List<JobGroup> jobs = new List<JobGroup>();
        readonly JobOptions options = new JobOptions();
        readonly Settings settings = Settings.Load();
        TextFont font = TextFont.Load();
        Report current;
        object currentTag;
        bool filling;
        Font boldFont;
        float dpi = 1f;
        int skippedFiles;
        PageSettings pageSettings;

        TreeView tree;
        DataGridView grid;
        PanelView panel;
        ListView messages;
        Label titleLabel;
        Label subtitleLabel;
        ToolStripStatusLabel statusLabel;
        ToolStripStatusLabel coordLabel;
        ToolStripButton btnNewest, btnMill, btnRout;
        ToolStripMenuItem miNewest, miDrill, miMill, miReg, miOther, miRout;
        SplitContainer splitMain, splitRight, splitTop;

        public MainForm(string[] args)
        {
            Text = "NCCAM Hole Counter";
            Font = new Font("Segoe UI", 9f);
            using (Graphics g = CreateGraphics()) dpi = g.DpiX / 96f;
            Size = new Size(S(1400), S(860));
            MinimumSize = new Size(S(900), S(560));
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }

            options.NewestRevisionOnly = settings.GetBool("NewestOnly", true);
            options.IncludeMill = settings.GetBool("IncludeMill", true);
            options.IncludeDrill = settings.GetBool("IncludeDrill", true);
            options.IncludeRegistration = settings.GetBool("IncludeRegistration", true);
            options.IncludeOther = settings.GetBool("IncludeOther", true);

            BuildLayout();
            BuildMenus();
            WireDragDrop(this);

            Load += delegate
            {
                splitMain.SplitterDistance = S(250);
                splitRight.SplitterDistance = Math.Max(S(200), splitRight.Height - S(160));
                splitTop.SplitterDistance = (int)(splitTop.Width * 0.6);
                if (settings.GetBool("Maximized", false)) WindowState = FormWindowState.Maximized;
            };
            Shown += delegate
            {
                if (args != null && args.Length > 0) LoadPaths(args);
            };
            FormClosing += delegate
            {
                settings.Set("Maximized", WindowState == FormWindowState.Maximized);
                settings.Save();
            };
            UpdateStatus();
        }

        int S(int px) { return (int)Math.Round(px * dpi); }

        // ------------------------------------------------------------------ layout

        void BuildLayout()
        {
            StatusStrip status = new StatusStrip();
            statusLabel = new ToolStripStatusLabel();
            statusLabel.Spring = true;
            statusLabel.TextAlign = ContentAlignment.MiddleLeft;
            coordLabel = new ToolStripStatusLabel();
            status.Items.Add(statusLabel);
            status.Items.Add(coordLabel);

            splitMain = new SplitContainer();
            splitMain.Dock = DockStyle.Fill;
            splitMain.FixedPanel = FixedPanel.Panel1;

            // left: job tree
            Label treeHead = Heading("Jobs and programs");
            tree = new TreeView();
            tree.Dock = DockStyle.Fill;
            tree.HideSelection = false;
            tree.BorderStyle = BorderStyle.None;
            tree.FullRowSelect = true;
            tree.ShowLines = false;
            tree.ShowNodeToolTips = true;
            tree.ItemHeight = S(22);
            tree.AfterSelect += delegate(object s, TreeViewEventArgs e) { ShowSelection(e.Node == null ? null : e.Node.Tag); };
            Label treeHint = new Label();
            treeHint.Dock = DockStyle.Bottom;
            treeHint.Height = S(40);
            treeHint.ForeColor = Palette.Ink2;
            treeHint.Padding = new Padding(S(6), 0, S(6), 0);
            treeHint.Text = "Select a job for the whole job, or a single program. Drop files or folders here.";
            splitMain.Panel1.Controls.Add(tree);
            splitMain.Panel1.Controls.Add(treeHint);
            splitMain.Panel1.Controls.Add(treeHead);

            // right: (list | picture) above messages
            splitRight = new SplitContainer();
            splitRight.Dock = DockStyle.Fill;
            splitRight.Orientation = Orientation.Horizontal;
            splitRight.FixedPanel = FixedPanel.Panel2;

            splitTop = new SplitContainer();
            splitTop.Dock = DockStyle.Fill;

            Panel head = new Panel();
            head.Dock = DockStyle.Top;
            head.Height = S(52);
            head.Padding = new Padding(S(8), S(4), S(8), S(2));
            titleLabel = new Label();
            titleLabel.Dock = DockStyle.Top;
            titleLabel.Height = S(26);
            titleLabel.Font = new Font("Segoe UI", 12.5f, FontStyle.Bold);
            titleLabel.ForeColor = Palette.Ink;
            titleLabel.Text = "No files loaded";
            subtitleLabel = new Label();
            subtitleLabel.Dock = DockStyle.Fill;
            subtitleLabel.ForeColor = Palette.Ink2;
            subtitleLabel.Text = "Use File > Open files or Open folder, or drop job files on this window.";
            head.Controls.Add(subtitleLabel);
            head.Controls.Add(titleLabel);

            grid = BuildGrid();
            splitTop.Panel1.Controls.Add(grid);
            splitTop.Panel1.Controls.Add(head);

            panel = new PanelView();
            panel.Dock = DockStyle.Fill;
            panel.ShowRout = settings.GetBool("ShowRout", true);
            panel.HoleClicked += OnHoleClicked;
            panel.PointerMoved += delegate(object s, PointerEventArgs e)
            {
                coordLabel.Text = "X " + e.X.ToString("0.00", CultureInfo.InvariantCulture) + "   Y " + e.Y.ToString("0.00", CultureInfo.InvariantCulture) + " mm";
            };
            Label picHead = Heading("Panel picture   (scroll = zoom, drag = move, double-click = fit, click a hole = find its tool)");
            splitTop.Panel2.Controls.Add(panel);
            splitTop.Panel2.Controls.Add(picHead);

            messages = new ListView();
            messages.Dock = DockStyle.Fill;
            messages.View = View.Details;
            messages.FullRowSelect = true;
            messages.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            messages.BorderStyle = BorderStyle.None;
            messages.Columns.Add("Type", S(80));
            messages.Columns.Add("Program", S(150));
            messages.Columns.Add("Line", S(55), HorizontalAlignment.Right);
            messages.Columns.Add("Message", S(900));
            Label msgHead = Heading("Messages");

            splitRight.Panel1.Controls.Add(splitTop);
            splitRight.Panel2.Controls.Add(messages);
            splitRight.Panel2.Controls.Add(msgHead);
            splitMain.Panel2.Controls.Add(splitRight);

            Controls.Add(splitMain);
            Controls.Add(status);
        }

        Label Heading(string text)
        {
            Label l = new Label();
            l.Dock = DockStyle.Top;
            l.Height = S(24);
            l.Text = text;
            l.TextAlign = ContentAlignment.MiddleLeft;
            l.Padding = new Padding(S(6), 0, 0, 0);
            l.BackColor = Palette.Band;
            l.ForeColor = Palette.Ink2;
            return l;
        }

        DataGridView BuildGrid()
        {
            DataGridView g = new DataGridView();
            g.Dock = DockStyle.Fill;
            g.ReadOnly = true;
            g.AllowUserToAddRows = false;
            g.AllowUserToDeleteRows = false;
            g.AllowUserToResizeRows = false;
            g.AllowUserToOrderColumns = false;
            g.RowHeadersVisible = false;
            g.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            g.MultiSelect = false;
            g.BackgroundColor = Palette.Surface;
            g.BorderStyle = BorderStyle.None;
            g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            g.GridColor = Palette.Grid;
            g.EnableHeadersVisualStyles = false;
            g.ColumnHeadersDefaultCellStyle.BackColor = Palette.Surface;
            g.ColumnHeadersDefaultCellStyle.ForeColor = Palette.Ink2;
            g.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
            g.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            g.ColumnHeadersHeight = S(28);
            g.RowTemplate.Height = S(24);
            g.DefaultCellStyle.ForeColor = Palette.Ink;
            g.DefaultCellStyle.SelectionBackColor = ColorTranslator.FromHtml("#cce3fd");
            g.DefaultCellStyle.SelectionForeColor = Palette.Ink;
            AddColumn(g, "Swatch", "", S(26), DataGridViewContentAlignment.MiddleCenter);
            AddColumn(g, "Tool", "Tool", S(92), DataGridViewContentAlignment.MiddleLeft);
            AddColumn(g, "Dia", "Dia (mm)", S(72), DataGridViewContentAlignment.MiddleRight);
            AddColumn(g, "Count", "Count", S(96), DataGridViewContentAlignment.MiddleRight);
            AddColumn(g, "Total", "Total hits", S(78), DataGridViewContentAlignment.MiddleRight);
            AddColumn(g, "Text", "Text holes", S(76), DataGridViewContentAlignment.MiddleRight);
            DataGridViewTextBoxColumn rem = AddColumn(g, "Remarks", "Remarks", S(200), DataGridViewContentAlignment.MiddleLeft);
            rem.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            rem.MinimumWidth = S(120);
            g.Columns["Count"].ToolTipText = "Holes + tool-check holes, written like the result sheet (e.g. 3810 + 1)";
            g.Columns["Total"].ToolTipText = "Every hit of the tool, like NC-CAM's TOTAL HITS";
            g.Columns["Text"].ToolTipText = "How many of the hits are holes in the drilled job text (the sheet's Int.nr.)";
            g.CellPainting += OnCellPainting;
            g.SelectionChanged += OnGridSelectionChanged;
            return g;
        }

        static DataGridViewTextBoxColumn AddColumn(DataGridView g, string name, string header, int width, DataGridViewContentAlignment align)
        {
            DataGridViewTextBoxColumn c = new DataGridViewTextBoxColumn();
            c.Name = name;
            c.HeaderText = header;
            c.Width = width;
            c.SortMode = DataGridViewColumnSortMode.NotSortable;
            c.DefaultCellStyle.Alignment = align;
            c.HeaderCell.Style.Alignment = align;
            g.Columns.Add(c);
            return c;
        }

        void BuildMenus()
        {
            MenuStrip menu = new MenuStrip();
            ToolStripMenuItem file = new ToolStripMenuItem("&File");
            file.DropDownItems.Add(Item("&Open files...", Keys.Control | Keys.O, delegate { OpenFiles(); }));
            file.DropDownItems.Add(Item("Open &folder...", Keys.Control | Keys.Shift | Keys.O, delegate { OpenFolder(); }));
            file.DropDownItems.Add(Item("&Reload all files", Keys.F5, delegate { ReloadAll(); }));
            file.DropDownItems.Add(Item("&Close all files", Keys.None, delegate { CloseAll(); }));
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add(Item("&Export hole list to CSV (Excel)...", Keys.Control | Keys.E, delegate { ExportCsv(); }));
            file.DropDownItems.Add(Item("&Print hole list...", Keys.Control | Keys.P, delegate { PrintList(); }));
            file.DropDownItems.Add(Item("Print panel p&icture...", Keys.Control | Keys.Shift | Keys.P, delegate { PrintPicture(); }));
            file.DropDownItems.Add(Item("Printer and page set&up...", Keys.None, delegate { PageSetup(); }));
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add(Item("E&xit", Keys.Alt | Keys.F4, delegate { Close(); }));

            ToolStripMenuItem view = new ToolStripMenuItem("&View");
            miNewest = CheckItem("&Newest revision only (in job view)", options.NewestRevisionOnly, delegate(bool v) { options.NewestRevisionOnly = v; SyncOptions(); });
            ToolStripMenuItem incl = new ToolStripMenuItem("Job view &includes");
            miDrill = CheckItem("&Drill programs (B)", options.IncludeDrill, delegate(bool v) { options.IncludeDrill = v; SyncOptions(); });
            miMill = CheckItem("&Milling programs (F)", options.IncludeMill, delegate(bool v) { options.IncludeMill = v; SyncOptions(); });
            miReg = CheckItem("&Registration programs (T)", options.IncludeRegistration, delegate(bool v) { options.IncludeRegistration = v; SyncOptions(); });
            miOther = CheckItem("&Other programs", options.IncludeOther, delegate(bool v) { options.IncludeOther = v; SyncOptions(); });
            incl.DropDownItems.AddRange(new ToolStripItem[] { miDrill, miMill, miReg, miOther });
            miRout = CheckItem("Show &rout paths in the picture", panel.ShowRout, delegate(bool v) { panel.ShowRout = v; SyncOptions(); });
            view.DropDownItems.Add(miNewest);
            view.DropDownItems.Add(incl);
            view.DropDownItems.Add(miRout);
            view.DropDownItems.Add(new ToolStripSeparator());
            view.DropDownItems.Add(Item("&Fit picture to window", Keys.Control | Keys.D0, delegate { panel.FitToWindow(); }));
            view.DropDownItems.Add(Item("C&lear highlight", Keys.Escape, delegate { grid.ClearSelection(); panel.ClearHighlight(); }));

            ToolStripMenuItem help = new ToolStripMenuItem("&Help");
            help.DropDownItems.Add(Item("&How the holes are counted", Keys.F1, delegate { ShowHowCounted(); }));
            help.DropDownItems.Add(Item("&Text font...", Keys.None, delegate { ShowFontInfo(); }));
            help.DropDownItems.Add(Item("&About", Keys.None, delegate { ShowAbout(); }));

            menu.Items.Add(file);
            menu.Items.Add(view);
            menu.Items.Add(help);

            ToolStrip bar = new ToolStrip();
            bar.GripStyle = ToolStripGripStyle.Hidden;
            bar.Padding = new Padding(S(4), S(2), S(4), S(2));
            bar.Items.Add(Button("Open files", "Open one or more job files", delegate { OpenFiles(); }));
            bar.Items.Add(Button("Open folder", "Open every job file in a folder", delegate { OpenFolder(); }));
            bar.Items.Add(Button("Reload", "Read all files again (F5)", delegate { ReloadAll(); }));
            bar.Items.Add(new ToolStripSeparator());
            bar.Items.Add(Button("Export CSV", "Save the hole list for Excel", delegate { ExportCsv(); }));
            bar.Items.Add(Button("Print list", "Print the hole list", delegate { PrintList(); }));
            bar.Items.Add(Button("Print picture", "Print the panel picture", delegate { PrintPicture(); }));
            bar.Items.Add(new ToolStripSeparator());
            btnNewest = Toggle("Newest revision only", "Job view: use only the newest revision (A2 before A1 before the original)", options.NewestRevisionOnly,
                delegate(bool v) { options.NewestRevisionOnly = v; SyncOptions(); });
            btnMill = Toggle("Include milling programs", "Job view: count the holes drilled by the milling (F) programs too", options.IncludeMill,
                delegate(bool v) { options.IncludeMill = v; SyncOptions(); });
            btnRout = Toggle("Rout paths", "Show the milling paths in the picture", panel.ShowRout,
                delegate(bool v) { panel.ShowRout = v; SyncOptions(); });
            bar.Items.Add(btnNewest);
            bar.Items.Add(btnMill);
            bar.Items.Add(btnRout);

            Controls.Add(bar);
            Controls.Add(menu);
            MainMenuStrip = menu;
        }

        static ToolStripMenuItem Item(string text, Keys keys, EventHandler click)
        {
            ToolStripMenuItem i = new ToolStripMenuItem(text);
            if (keys != Keys.None)
            {
                if (keys == Keys.Escape) i.ShortcutKeyDisplayString = "Esc";
                else i.ShortcutKeys = keys;
            }
            i.Click += click;
            return i;
        }

        static ToolStripMenuItem CheckItem(string text, bool value, Action<bool> changed)
        {
            ToolStripMenuItem i = new ToolStripMenuItem(text);
            i.CheckOnClick = true;
            i.Checked = value;
            i.CheckedChanged += delegate { changed(i.Checked); };
            return i;
        }

        static ToolStripButton Button(string text, string tip, EventHandler click)
        {
            ToolStripButton b = new ToolStripButton(text);
            b.DisplayStyle = ToolStripItemDisplayStyle.Text;
            b.ToolTipText = tip;
            b.Click += click;
            return b;
        }

        static ToolStripButton Toggle(string text, string tip, bool value, Action<bool> changed)
        {
            ToolStripButton b = new ToolStripButton(text);
            b.DisplayStyle = ToolStripItemDisplayStyle.Text;
            b.ToolTipText = tip;
            b.CheckOnClick = true;
            b.Checked = value;
            b.CheckedChanged += delegate { changed(b.Checked); };
            return b;
        }

        bool syncing;

        /// <summary>Keeps menu items and toolbar toggles in step and refreshes the view.</summary>
        void SyncOptions()
        {
            if (syncing) return;
            syncing = true;
            try
            {
                miNewest.Checked = btnNewest.Checked = options.NewestRevisionOnly;
                miMill.Checked = btnMill.Checked = options.IncludeMill;
                miDrill.Checked = options.IncludeDrill;
                miReg.Checked = options.IncludeRegistration;
                miOther.Checked = options.IncludeOther;
                miRout.Checked = btnRout.Checked = panel.ShowRout;
            }
            finally
            {
                syncing = false;
            }
            settings.Set("NewestOnly", options.NewestRevisionOnly);
            settings.Set("IncludeMill", options.IncludeMill);
            settings.Set("IncludeDrill", options.IncludeDrill);
            settings.Set("IncludeRegistration", options.IncludeRegistration);
            settings.Set("IncludeOther", options.IncludeOther);
            settings.Set("ShowRout", panel.ShowRout);
            if (currentTag is JobGroup) ShowSelection(currentTag);
            else panel.Invalidate();
        }

        void WireDragDrop(Control c)
        {
            c.AllowDrop = true;
            c.DragEnter += delegate(object s, DragEventArgs e)
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
            };
            c.DragDrop += delegate(object s, DragEventArgs e)
            {
                string[] paths = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (paths != null) LoadPaths(paths);
            };
            foreach (Control child in c.Controls) WireDragDrop(child);
        }

        // ------------------------------------------------------------------ loading

        void OpenFiles()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Title = "Open job files (NC drill and mill programs)";
                d.Filter = "All files (*.*)|*.*";
                d.Multiselect = true;
                string last = settings.Get("LastFolder", "");
                if (Directory.Exists(last)) d.InitialDirectory = last;
                if (d.ShowDialog(this) != DialogResult.OK) return;
                settings.Set("LastFolder", Path.GetDirectoryName(d.FileNames[0]));
                LoadPaths(d.FileNames);
            }
        }

        void OpenFolder()
        {
            using (FolderBrowserDialog d = new FolderBrowserDialog())
            {
                d.Description = "Choose the folder with the job files. Every NC program in the folder is opened.";
                d.ShowNewFolderButton = false;
                string last = settings.Get("LastFolder", "");
                if (Directory.Exists(last)) d.SelectedPath = last;
                if (d.ShowDialog(this) != DialogResult.OK) return;
                settings.Set("LastFolder", d.SelectedPath);
                LoadPaths(new[] { d.SelectedPath });
            }
        }

        public void LoadPaths(IEnumerable<string> paths)
        {
            Cursor = Cursors.WaitCursor;
            List<string> errors = new List<string>();
            ProgramResult firstAdded = null;
            int added = 0;
            try
            {
                List<string> files = new List<string>();
                foreach (string p in paths)
                {
                    if (Directory.Exists(p)) files.AddRange(Directory.GetFiles(p).OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
                    else if (File.Exists(p)) files.Add(p);
                }
                foreach (string f in files)
                {
                    string full = Path.GetFullPath(f);
                    int existing = programs.FindIndex(q => string.Equals(q.FilePath, full, StringComparison.OrdinalIgnoreCase));
                    try
                    {
                        FileInfo fi = new FileInfo(full);
                        if (fi.Length > 50L * 1024 * 1024) { skippedFiles++; continue; }
                        ProgramResult r = ExcellonParser.ParseFile(full, font);
                        if (!r.LooksLikeExcellon) { skippedFiles++; continue; }
                        if (existing >= 0) programs[existing] = r;
                        else programs.Add(r);
                        if (firstAdded == null) firstAdded = r;
                        added++;
                    }
                    catch (Exception ex)
                    {
                        errors.Add(Path.GetFileName(f) + ": " + ex.Message);
                    }
                }
            }
            finally
            {
                Cursor = Cursors.Default;
            }
            Rebuild(firstAdded);
            if (errors.Count > 0)
                MessageBox.Show(this, "Some files could not be read:\n\n" + string.Join("\n", errors.Take(20).ToArray()),
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            else if (added == 0)
                MessageBox.Show(this, "No NC programs were found in what you opened.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        void ReloadAll()
        {
            font = TextFont.Load();
            List<string> paths = programs.Select(p => p.FilePath).ToList();
            object keep = currentTag;
            string keepName = keep is ProgramResult ? ((ProgramResult)keep).FilePath : (keep is JobGroup ? ((JobGroup)keep).Key : null);
            programs.Clear();
            skippedFiles = 0;
            LoadPaths(paths.Where(File.Exists));
            if (keepName != null) SelectByName(keepName);
        }

        void CloseAll()
        {
            programs.Clear();
            skippedFiles = 0;
            Rebuild(null);
        }

        void Rebuild(ProgramResult select)
        {
            jobs = JobGroup.Group(programs);
            tree.BeginUpdate();
            tree.Nodes.Clear();
            TreeNode selectNode = null;
            foreach (JobGroup g in jobs)
            {
                int hits = g.Selected(options).Sum(p => p.TotalHits);
                TreeNode jn = new TreeNode(g.Name + "    " + g.Programs.Count + " file(s)");
                jn.Tag = g;
                jn.NodeFont = new Font(tree.Font, FontStyle.Bold);
                foreach (ProgramResult p in g.Ordered())
                {
                    string label = p.Name.Recognized
                        ? (p.Name.TypeLetter + p.Name.Layer + "-" + p.Name.Revision).ToUpperInvariant() + "   " + p.Name.KindName
                        : p.FileName;
                    label += "   " + p.TotalHits + " hits";
                    TreeNode pn = new TreeNode(label);
                    pn.Tag = p;
                    pn.ToolTipText = p.FilePath;
                    if (!g.IsNewest(p))
                    {
                        pn.Text += "   (older)";
                        pn.ToolTipText = p.FilePath + "\nOlder revision: not used in the job view while 'Newest revision only' is on.";
                        pn.ForeColor = Palette.Ink2;
                    }
                    if (p.WarningCount > 0) pn.Text += "   (" + p.WarningCount + " warning" + (p.WarningCount > 1 ? "s" : "") + ")";
                    jn.Nodes.Add(pn);
                    if (p == select) selectNode = jn;
                }
                tree.Nodes.Add(jn);
            }
            tree.EndUpdate();
            foreach (TreeNode jn in tree.Nodes)
                if (jobs.Count <= 12 || jn == selectNode) jn.Expand();
            if (selectNode == null && tree.Nodes.Count > 0) selectNode = tree.Nodes[0];
            if (selectNode != null)
            {
                tree.SelectedNode = selectNode;
                selectNode.EnsureVisible();
            }
            else
            {
                ShowSelection(null);
            }
            UpdateStatus();
        }

        void SelectByName(string key)
        {
            foreach (TreeNode jn in tree.Nodes)
            {
                JobGroup g = jn.Tag as JobGroup;
                if (g != null && g.Key == key) { tree.SelectedNode = jn; return; }
                foreach (TreeNode pn in jn.Nodes)
                {
                    ProgramResult p = pn.Tag as ProgramResult;
                    if (p != null && string.Equals(p.FilePath, key, StringComparison.OrdinalIgnoreCase)) { tree.SelectedNode = pn; return; }
                }
            }
        }

        void UpdateStatus()
        {
            if (programs.Count == 0)
                statusLabel.Text = "No files loaded. Open job files or a folder, or drop them on the window.";
            else
                statusLabel.Text = programs.Count + " program file(s) in " + jobs.Count + " job(s)" +
                                   (skippedFiles > 0 ? "   -   " + skippedFiles + " other file(s) skipped (not NC programs)" : "") +
                                   "   -   text font: " + (font.Source == "built-in" ? "built-in" : font.Source);
        }

        // ------------------------------------------------------------------ showing results

        void ShowSelection(object tag)
        {
            currentTag = tag;
            JobGroup g = tag as JobGroup;
            ProgramResult p = tag as ProgramResult;
            if (g != null) current = Report.ForJob(g, options);
            else if (p != null) current = Report.ForProgram(p);
            else current = null;

            if (current == null)
            {
                titleLabel.Text = programs.Count == 0 ? "No files loaded" : "Select a job or a program";
                subtitleLabel.Text = programs.Count == 0 ? "Use File > Open files or Open folder, or drop job files on this window." : "";
                panel.SetPrograms(new ProgramResult[0]);
                FillGrid(null);
                FillMessages(new ProgramResult[0]);
                return;
            }
            titleLabel.Text = current.Title;
            subtitleLabel.Text = current.Subtitle;
            panel.ClearHighlight();
            panel.SetPrograms(current.Programs);
            FillGrid(current);
            FillMessages(current.Programs);
        }

        void FillGrid(Report r)
        {
            filling = true;
            try
            {
                grid.Rows.Clear();
                if (r == null) return;
                if (boldFont == null) boldFont = new Font(grid.Font, FontStyle.Bold);
                foreach (ReportRow row in r.Rows)
                {
                    int i = grid.Rows.Add("", row.ToolText, row.DiaText, row.CountText, row.TotalText, row.TextHolesText, row.Remarks);
                    DataGridViewRow gr = grid.Rows[i];
                    gr.Tag = row;
                    if (row.IsBand)
                    {
                        gr.DefaultCellStyle.BackColor = Palette.Band;
                        gr.DefaultCellStyle.SelectionBackColor = Palette.Band;
                        gr.DefaultCellStyle.Font = boldFont;
                        gr.Height = S(28);
                    }
                    else if (row.IsTotal)
                    {
                        gr.DefaultCellStyle.Font = boldFont;
                    }
                    else if (row.Kind == RowKind.RoutTool)
                    {
                        gr.DefaultCellStyle.ForeColor = Palette.Ink2;
                    }
                    if (row.Remarks.Length > 0) gr.Cells["Remarks"].ToolTipText = row.Remarks;
                }
                grid.ClearSelection();
            }
            finally
            {
                filling = false;
            }
        }

        void OnCellPainting(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0) return;
            ReportRow row = grid.Rows[e.RowIndex].Tag as ReportRow;
            if (row == null) return;
            if (row.IsBand)
            {
                e.PaintBackground(e.CellBounds, false);
                Rectangle rowRect = grid.GetRowDisplayRectangle(e.RowIndex, false);
                e.Graphics.SetClip(e.CellBounds);
                TextRenderer.DrawText(e.Graphics, row.Title, e.CellStyle.Font,
                    new Rectangle(rowRect.Left + S(6), rowRect.Top, rowRect.Width - S(8), rowRect.Height),
                    Palette.Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                e.Graphics.ResetClip();
                e.Handled = true;
                return;
            }
            if (e.ColumnIndex == 0 && row.HasSwatch)
            {
                e.PaintBackground(e.CellBounds, (e.State & DataGridViewElementStates.Selected) != 0);
                Color c;
                if (!panel.Colors.TryGetValue(Palette.Key(row.SwatchDiameter), out c)) c = Palette.Ink2;
                int d = S(11);
                Rectangle r = new Rectangle(e.CellBounds.Left + (e.CellBounds.Width - d) / 2, e.CellBounds.Top + (e.CellBounds.Height - d) / 2, d, d);
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (Brush b = new SolidBrush(c)) e.Graphics.FillEllipse(b, r);
                e.Handled = true;
            }
        }

        void OnGridSelectionChanged(object sender, EventArgs e)
        {
            if (filling) return;
            if (grid.SelectedRows.Count == 0)
            {
                panel.ClearHighlight();
                return;
            }
            ReportRow row = grid.SelectedRows[0].Tag as ReportRow;
            panel.HighlightProgram = null;
            panel.HighlightTool = -1;
            panel.HighlightDiameter = double.NaN;
            if (row != null)
            {
                switch (row.Kind)
                {
                    case RowKind.Tool:
                        panel.HighlightProgram = row.Program;
                        panel.HighlightTool = row.Tool.Tool;
                        break;
                    case RowKind.Diameter:
                        if (row.Dia.HasDiameter) panel.HighlightDiameter = row.Dia.Diameter;
                        break;
                    case RowKind.ProgramHeader:
                    case RowKind.ProgramTotal:
                        if (current != null && current.Programs.Count > 1) panel.HighlightProgram = row.Program;
                        break;
                }
            }
            panel.Invalidate();
        }

        void OnHoleClicked(object sender, HoleEventArgs e)
        {
            if (e.Hole == null)
            {
                grid.ClearSelection();
                panel.ClearHighlight();
                return;
            }
            foreach (DataGridViewRow gr in grid.Rows)
            {
                ReportRow row = gr.Tag as ReportRow;
                if (row != null && row.Kind == RowKind.Tool && row.Program == e.Hole.Program && row.Tool.Tool == e.Hole.Hit.Tool)
                {
                    gr.Selected = true;
                    if (!gr.Displayed) grid.FirstDisplayedScrollingRowIndex = gr.Index;
                    statusLabel.Text = PanelView.Describe(e.Hole).Replace("\n", "   ");
                    return;
                }
            }
        }

        void FillMessages(IEnumerable<ProgramResult> progs)
        {
            messages.BeginUpdate();
            messages.Items.Clear();
            List<ProgramResult> list = progs.ToList();
            foreach (MessageLevel level in new[] { MessageLevel.Warning, MessageLevel.Note, MessageLevel.Info })
            {
                foreach (ProgramResult p in list)
                {
                    foreach (ProgramMessage m in p.Messages.Where(x => x.Level == level))
                    {
                        ListViewItem it = new ListViewItem(level == MessageLevel.Warning ? "Warning" : level == MessageLevel.Note ? "Note" : "Info");
                        it.SubItems.Add(p.DisplayName);
                        it.SubItems.Add(m.Line > 0 ? m.Line.ToString() : "");
                        it.SubItems.Add(m.Text);
                        if (level == MessageLevel.Warning) it.ForeColor = ColorTranslator.FromHtml("#b3400a");
                        else if (level == MessageLevel.Info) it.ForeColor = Palette.Ink2;
                        messages.Items.Add(it);
                    }
                }
            }
            if (messages.Items.Count == 0 && list.Count > 0)
            {
                ListViewItem it = new ListViewItem("Info");
                it.SubItems.Add("");
                it.SubItems.Add("");
                it.SubItems.Add("Nothing to report.");
                it.ForeColor = Palette.Ink2;
                messages.Items.Add(it);
            }
            messages.EndUpdate();
        }

        // ------------------------------------------------------------------ export and print

        bool HaveReport()
        {
            if (current != null) return true;
            MessageBox.Show(this, "Open job files and select a job or a program first.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }

        void ExportCsv()
        {
            if (!HaveReport()) return;
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Title = "Export hole list";
                d.Filter = "CSV for Excel (*.csv)|*.csv";
                d.FileName = SafeName(current.Title) + " hole list.csv";
                string last = settings.Get("LastExportFolder", "");
                if (Directory.Exists(last)) d.InitialDirectory = last;
                if (d.ShowDialog(this) != DialogResult.OK) return;
                File.WriteAllText(d.FileName, current.ToCsv(), new UTF8Encoding(true));
                settings.Set("LastExportFolder", Path.GetDirectoryName(d.FileName));
                statusLabel.Text = "Saved " + d.FileName;
            }
        }

        static string SafeName(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s;
        }

        void PrintList()
        {
            if (!HaveReport()) return;
            Preview(new ReportPrinter(current));
        }

        void PrintPicture()
        {
            if (!HaveReport()) return;
            Preview(new PicturePrinter(panel, current));
        }

        void Preview(PrintDocument doc)
        {
            if (pageSettings != null)
            {
                doc.PrinterSettings = pageSettings.PrinterSettings;
                doc.DefaultPageSettings = (PageSettings)pageSettings.Clone();
            }
            else
            {
                doc.DefaultPageSettings.Margins = new Margins(50, 50, 50, 50);
            }
            using (PrintPreviewDialog d = new PrintPreviewDialog())
            {
                d.Document = doc;
                d.Text = "Print preview - " + doc.DocumentName;
                d.Width = S(900);
                d.Height = S(1000);
                d.StartPosition = FormStartPosition.CenterParent;
                d.ShowIcon = false;
                try
                {
                    d.ShowDialog(this);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Printing is not possible: " + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            doc.Dispose();
        }

        void PageSetup()
        {
            using (PageSetupDialog d = new PageSetupDialog())
            {
                if (pageSettings == null)
                {
                    pageSettings = new PageSettings();
                    pageSettings.Margins = new Margins(50, 50, 50, 50);
                }
                d.PageSettings = pageSettings;
                d.PrinterSettings = pageSettings.PrinterSettings;
                d.AllowPrinter = true;
                d.EnableMetric = true;
                try
                {
                    d.ShowDialog(this);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "No printer is available: " + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        // ------------------------------------------------------------------ help

        void ShowHowCounted()
        {
            MessageBox.Show(this,
                "Every program is read the way the drilling machine reads it:\n\n" +
                "-  Each X/Y position is one hit with the current tool.\n" +
                "-  Step and repeat (M25 ... M01, M02, M08) is expanded: the pattern counts once for the original " +
                "and once more for every M02 offset (with M70 swap and M80/M90 mirror).\n" +
                "-  The drilled job text (M97/M98, e.g. 123X04562601) is turned into holes with NC-CAM's dot-matrix " +
                "font and counted with its tool. The comma and * drill nothing.\n" +
                "-  Rout moves (G00-G03) are milling, not holes. They are drawn as thin lines in the picture.\n\n" +
                "Columns\n" +
                "Count = holes + tool-check holes, written like the result sheet (3810 + 1).\n" +
                "Total hits = every hit of the tool, the same as NC-CAM's TOTAL HITS.\n" +
                "Text holes = how many of the hits are the drilled text (the sheet's Int.nr.).\n" +
                "Remarks show stops (M06/M09) that split a tool, and the depth (M18Z).\n\n" +
                "Job view adds up every program of the job, newest revision only (A2 before A1 before the original) " +
                "unless you turn that off. 'Include milling programs' adds the holes drilled by the F programs.\n\n" +
                "Checked against four of the customer's result sheets: " +
                "all 58 numbers match.",
                "How the holes are counted", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        void ShowFontInfo()
        {
            List<string> unverified = font.Glyphs.Values.Where(gl => !gl.Verified && gl.Holes.Count > 0).Select(gl => "'" + gl.Character + "'").ToList();
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            string path = Path.Combine(dir, TextFont.FileName);
            string msg = "Drilled text is counted with NC-CAM's 5 x 7 dot-matrix font.\n\n" +
                         "Font in use: " + (font.Source == "built-in" ? "built-in" : font.Source) + "\n" +
                         "Characters: " + string.Join(" ", font.Glyphs.Keys.Where(c => c != ' ').Select(c => c.ToString()).ToArray()) + "\n" +
                         (unverified.Count > 0 ? "Not yet verified against NC-CAM: " + string.Join(", ", unverified.ToArray()) + "\n" : "") +
                         "\nThe digits, X, '-', ',' and '*' were read from NC-CAM's own plots and match the result sheets.\n\n";
            if (File.Exists(path))
            {
                msg += "To change the font, edit " + path + " and press F5 (Reload).\n\nOpen the folder now?";
                if (MessageBox.Show(this, msg, "Text font", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                    Process.Start("explorer.exe", "/select,\"" + path + "\"");
                return;
            }
            msg += "Create an editable copy (TextFont.txt next to the program)? Then edit it and press F5 (Reload).";
            if (MessageBox.Show(this, msg, "Text font", MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes) return;
            try
            {
                File.WriteAllText(path, TextFont.DefaultDefinition, Encoding.UTF8);
                Process.Start("explorer.exe", "/select,\"" + path + "\"");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not write " + path + ":\n" + ex.Message + "\n\nCopy the program to a folder you can write to.",
                    "Text font", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void ShowAbout()
        {
            MessageBox.Show(this,
                "NCCAM Hole Counter " + Application.ProductVersion + "\n\n" +
                "Counts the holes in NC drill and mill programs written by NC-CAM 6 (FASTechnologies) " +
                "and lists them per tool and hole size, like NC-CAM's hole count.\n\n" +
                "Reads Excellon programs (M48 header, step and repeat, drilled text, rout).",
                "About", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                grid.ClearSelection();
                panel.ClearHighlight();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }

    /// <summary>Small key=value settings file in %APPDATA%\NCCAM Hole Counter.</summary>
    public class Settings
    {
        readonly Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string path;

        public static Settings Load()
        {
            Settings s = new Settings();
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NCCAM Hole Counter");
                s.path = Path.Combine(dir, "settings.txt");
                if (File.Exists(s.path))
                    foreach (string line in File.ReadAllLines(s.path))
                    {
                        int i = line.IndexOf('=');
                        if (i > 0) s.values[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
                    }
            }
            catch (Exception) { }
            return s;
        }

        public string Get(string key, string def)
        {
            string v;
            return values.TryGetValue(key, out v) ? v : def;
        }

        public bool GetBool(string key, bool def)
        {
            string v = Get(key, null);
            return v == null ? def : v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase);
        }

        public void Set(string key, string value) { values[key] = value ?? ""; }
        public void Set(string key, bool value) { values[key] = value ? "1" : "0"; }

        public void Save()
        {
            try
            {
                if (path == null) return;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllLines(path, values.Select(kv => kv.Key + "=" + kv.Value).ToArray());
            }
            catch (Exception) { }
        }
    }
}
