using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("파일 압축기")]
[assembly: AssemblyProduct("FileCompressor")]
[assembly: AssemblyCompany("slimbox-dev")]
[assembly: AssemblyCopyright("© 2026 slimbox-dev")]
[assembly: AssemblyVersion("1.0.1.0")]
[assembly: AssemblyInformationalVersion("1.0.1")] // 출시 버전은 여기서만 바꾼다
[assembly: TargetFramework(".NETFramework,Version=v4.7.2")]

namespace GameSlim
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool first;
            using (new Mutex(true, "GameSlim_SingleInstance", out first))
            {
                if (!first) { MessageBox.Show("파일 압축기가 이미 실행 중입니다.", "파일 압축기"); return; }
                Application.Run(new MainForm());
            }
        }
    }

    class MainForm : Form
    {
        [DllImport("kernel32.dll")]
        static extern uint SetThreadExecutionState(uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern int GetCurrentPackageFullName(ref int length, System.Text.StringBuilder name);

        // Store에서 설치한 앱이면 true (Store 앱은 관리자 권한으로 다시 열 수 없다)
        static bool IsStoreApp()
        {
            int n = 0;
            return GetCurrentPackageFullName(ref n, null) != 15700; // APPMODEL_ERROR_NO_PACKAGE
        }

        class Choice
        {
            public string Text; public Algo Algo;
            public override string ToString() { return Text; }
        }

        readonly ListView list = new ListView();
        readonly ComboBox mode = new ComboBox();
        readonly CheckBox verify = new CheckBox();
        readonly Button selectAll, addFile, add, remove, refresh, compress, restore, stop;
        readonly ProgressBar bar = new ProgressBar();
        readonly Label status = new Label(), summary = new Label();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();

        CancellationTokenSource job;      // 실행 중인 작업 (없으면 null)
        bool closeWhenDone, jobStoppable;
        DateTime jobStart, lastMove; long lastDone; // 경과 시간과, 큰 파일에서 오래 머무는지 표시하는 데 쓴다
        long pDone, pTotal; string pFile = "", pTitle = ""; // 작업 스레드가 갱신, 타이머가 표시

        public MainForm()
        {
            Text = "파일 압축기";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Font = new Font("맑은 고딕", 9.75f);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(920, 560);
            MinimumSize = new Size(800, 420);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.White;

            selectAll = MakeButton("전체 선택", (s, e) =>
            {
                bool on = !AllChecked();
                foreach (ListViewItem i in list.Items) i.Checked = on;
            });
            list.ItemChecked += (s, e) => UpdateSelectAll();
            addFile = MakeButton("파일 추가", (s, e) => AddFiles());
            add = MakeButton("폴더 추가", (s, e) => AddFolder());
            remove = MakeButton("목록에서 빼기", (s, e) => RemoveFolder());
            refresh = MakeButton("새로 고침", async (s, e) => await LoadGames());
            compress = MakeButton("압축하기", async (s, e) => await StartJob(true));
            restore = MakeButton("원래대로", async (s, e) => await StartJob(false));
            stop = MakeButton("중지", (s, e) => { if (job != null) { job.Cancel(); stop.Enabled = false; } });
            compress.BackColor = Color.FromArgb(0, 95, 184);
            compress.ForeColor = Color.White;
            compress.FlatStyle = FlatStyle.Flat;

            mode.DropDownStyle = ComboBoxStyle.DropDownList;
            mode.Width = 300;
            mode.Margin = new Padding(3, 6, 12, 3);
            mode.Items.Add(new Choice { Text = "빠름 (게임 성능 최우선)", Algo = Algo.Xpress4K });
            mode.Items.Add(new Choice { Text = "균형 (추천)", Algo = Algo.Xpress8K });
            mode.Items.Add(new Choice { Text = "강함 (조금 더 절약)", Algo = Algo.Xpress16K });
            mode.Items.Add(new Choice { Text = "최대 (로딩이 느려질 수 있음)", Algo = Algo.Lzx });
            mode.SelectedIndex = 1;

            verify.Text = "압축 전후 내용 비교";
            verify.Checked = true;
            verify.AutoSize = true;
            verify.Margin = new Padding(3, 9, 12, 3);

            list.Dock = DockStyle.Fill;
            list.View = View.Details;
            list.CheckBoxes = true;
            list.FullRowSelect = true;
            list.ShowItemToolTips = true;
            list.BorderStyle = BorderStyle.FixedSingle;
            list.Columns.Add("이름", 290);
            list.Columns.Add("출처", 80);
            list.Columns.Add("원래 크기", 100, HorizontalAlignment.Right);
            list.Columns.Add("현재 크기", 100, HorizontalAlignment.Right);
            list.Columns.Add("절약", 130, HorizontalAlignment.Right);
            list.Columns.Add("상태", 170);

            // 탐색기에서 파일이나 폴더를 끌어다 놓기
            AllowDrop = true;
            DragEnter += (s, e) => e.Effect = job == null && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            DragDrop += (s, e) =>
            {
                var dropped = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (dropped != null) BeginInvoke((Action)(async () => await AddPaths(dropped)));
            };

            summary.AutoSize = true;
            summary.Margin = new Padding(3, 6, 3, 8);
            summary.Font = new Font(Font.FontFamily, 12f, FontStyle.Bold);
            status.Dock = DockStyle.Fill;
            status.AutoEllipsis = true;
            status.Height = 24;
            bar.Dock = DockStyle.Fill;
            bar.Height = 14;
            bar.Maximum = 1000;

            var top = MakeRow(selectAll, addFile, add, remove, refresh);
            var modeLabel = new Label { Text = "압축 방식", AutoSize = true, Margin = new Padding(3, 10, 3, 3) };
            var bottom = MakeRow(modeLabel, mode, verify, compress, restore, stop);

            var maker = new Label { Text = "버전 " + Application.ProductVersion + "  |  만든 사람: " + Application.CompanyName, AutoSize = true, Anchor = AnchorStyles.Right, ForeColor = Color.DimGray, Margin = new Padding(3, 4, 3, 0) };

            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7, Padding = new Padding(14) };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (Control c in new Control[] { summary, top, list, bottom, bar, status, maker })
            {
                grid.RowStyles.Add(c == list ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
                grid.Controls.Add(c);
            }
            Controls.Add(grid);

            timer.Interval = 200;
            timer.Tick += (s, e) => ShowProgress();
            Shown += async (s, e) => await LoadGames();
            FormClosing += OnClosing;
            SetBusy(false);
        }

        static Button MakeButton(string text, EventHandler click)
        {
            var b = new Button { Text = text, AutoSize = true, Padding = new Padding(8, 3, 8, 3), Margin = new Padding(3, 3, 6, 3), UseVisualStyleBackColor = true };
            b.Click += click;
            return b;
        }

        static FlowLayoutPanel MakeRow(params Control[] items)
        {
            var p = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 6) };
            p.Controls.AddRange(items);
            return p;
        }

        static string Gb(long b)
        {
            return b >= 1L << 30 ? (b / (double)(1L << 30)).ToString("0.0") + " GB" : b >= 1L << 20 || b == 0 ? (b / (double)(1L << 20)).ToString("0") + " MB"
                : Math.Ceiling(b / 1024.0).ToString("0") + " KB";
        }

        void SetBusy(bool busy)
        {
            foreach (Control c in new Control[] { selectAll, addFile, add, remove, refresh, compress, restore, mode, verify }) c.Enabled = !busy;
            stop.Enabled = busy;
        }

        void OnClosing(object s, FormClosingEventArgs e)
        {
            if (job == null) return;
            e.Cancel = true;
            if (jobStoppable && !job.IsCancellationRequested &&
                MessageBox.Show(this, "작업을 멈추고 종료할까요?\n처리 중인 파일까지만 안전하게 마친 뒤 닫힙니다.", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            if (job == null) { e.Cancel = false; return; } // 묻는 동안 작업이 끝남
            closeWhenDone = true;
            job.Cancel();
        }

        // 화면을 잠그고 작업을 백그라운드에서 돌린다
        async Task RunJob(bool stoppable, Func<CancellationToken, Task> body)
        {
            if (job != null) return;
            job = new CancellationTokenSource();
            jobStoppable = stoppable;
            SetBusy(true);
            try { await body(job.Token); }
            catch (OperationCanceledException) { status.Text = "중지했습니다."; }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error); }
            finally
            {
                timer.Stop();
                job.Dispose();
                job = null;
                SetBusy(false);
                if (closeWhenDone) Close();
            }
        }

        ListViewItem AddItem(Game g)
        {
            var it = new ListViewItem(new[] { g.Name, g.Source, "", "", "", "" }) { Tag = g, ToolTipText = g.Folder };
            list.Items.Add(it);
            return it;
        }

        Task LoadGames()
        {
            return RunJob(false, async ct =>
            {
                status.Text = "설치된 게임을 찾는 중...";
                var games = await Task.Run(() => GameFinder.FindAll());
                list.Items.Clear();
                foreach (Game g in games) AddItem(g);
                UpdateSummary();
                foreach (ListViewItem it in list.Items) await Measure(it, ct);
                status.Text = games.Count > 0 ? "압축할 항목에 체크한 뒤 '압축하기'를 누르세요."
                    : "'파일 추가'나 '폴더 추가'로 압축할 것을 골라 주세요. 끌어다 놓아도 됩니다.";
            });
        }

        async Task<ScanResult> Measure(ListViewItem it, CancellationToken ct)
        {
            var g = (Game)it.Tag;
            it.SubItems[5].Text = "크기 확인 중...";
            ScanResult r;
            try { r = await Task.Run(() => Engine.Scan(g.Folder, ct)); }
            catch { it.SubItems[5].Text = ""; throw; }
            long saved = Math.Max(0, r.Size - r.OnDisk);
            double pct = r.Size > 0 ? saved * 100.0 / r.Size : 0;
            it.SubItems[2].Text = Gb(r.Size);
            it.SubItems[3].Text = Gb(r.OnDisk);
            it.SubItems[4].Text = pct >= 1 ? Gb(saved) + " (" + pct.ToString("0") + "%)" : "-";
            it.SubItems[5].Text = pct >= 1 ? "압축됨" : "압축 안 됨";
            it.SubItems[0].Tag = saved;
            UpdateSummary();
            return r;
        }

        bool AllChecked() { return list.Items.Count > 0 && list.CheckedItems.Count == list.Items.Count; }

        void UpdateSelectAll() { selectAll.Text = AllChecked() ? "전체 해제" : "전체 선택"; }

        void UpdateSummary()
        {
            UpdateSelectAll();
            // 목록에 있는 폴더 안의 파일을 따로 추가했으면 두 번 세지 않는다
            var paths = new HashSet<string>(list.Items.Cast<ListViewItem>().Select(i => Engine.Norm(((Game)i.Tag).Folder)), StringComparer.OrdinalIgnoreCase);
            Func<ListViewItem, bool> nested = i =>
            {
                for (string p = Path.GetDirectoryName(Engine.Norm(((Game)i.Tag).Folder)); p != null; p = Path.GetDirectoryName(p))
                    if (paths.Contains(p)) return true;
                return false;
            };
            long saved = list.Items.Cast<ListViewItem>().Where(i => !nested(i)).Sum(i => i.SubItems[0].Tag is long ? (long)i.SubItems[0].Tag : 0);
            summary.Text = "지금까지 절약한 공간  " + Gb(saved);
        }

        void SaveFolders()
        {
            GameFinder.Save(list.Items.Cast<ListViewItem>().Select(i => (Game)i.Tag).Where(g => g.Source == "직접 추가").Select(g => g.Folder));
        }

        async void AddFolder()
        {
            using (var d = new FolderBrowserDialog { Description = "압축할 폴더를 고르세요.", ShowNewFolderButton = false })
                if (d.ShowDialog(this) == DialogResult.OK) await AddPaths(new[] { d.SelectedPath });
        }

        async void AddFiles()
        {
            using (var d = new OpenFileDialog { Title = "압축할 파일을 고르세요 (여러 개 선택 가능)", Filter = "모든 파일|*.*", Multiselect = true, DereferenceLinks = false })
                if (d.ShowDialog(this) == DialogResult.OK) await AddPaths(d.FileNames);
        }

        async Task AddPaths(string[] chosen)
        {
            if (job != null) return;
            var known = new Dictionary<string, ListViewItem>(StringComparer.OrdinalIgnoreCase);
            foreach (ListViewItem i in list.Items) known[Engine.Norm(((Game)i.Tag).Folder)] = i;
            var added = new List<ListViewItem>();
            var refused = new List<string>();
            foreach (string c in chosen)
            {
                string why = Engine.CheckPath(c);
                if (why != null) { refused.Add(Path.GetFileName(c) + ": " + why); continue; }
                string path = Engine.Norm(c);
                ListViewItem it;
                if (!known.TryGetValue(path, out it))
                {
                    it = AddItem(new Game { Name = Path.GetFileName(path), Folder = path, Source = "직접 추가" });
                    known[path] = it;
                    added.Add(it);
                }
                it.Checked = true;
                it.EnsureVisible();
            }
            if (refused.Count > 0) MessageBox.Show(this, Shorten(refused), Text);
            if (added.Count == 0) return;
            await RunJob(false, async ct =>
            {
                SaveFolders();
                foreach (var it in added) await Measure(it, ct);
                status.Text = added.Count + "개를 추가했습니다. '압축하기'를 누르세요.";
            });
        }

        // 알림창이 화면을 넘지 않도록 앞부분만 보여 준다
        static string Shorten(List<string> lines)
        {
            const int max = 8;
            return string.Join("\n\n", lines.Take(max)) + (lines.Count > max ? "\n\n... 외 " + (lines.Count - max) + "개" : "");
        }

        void RemoveFolder()
        {
            var sel = list.CheckedItems.Cast<ListViewItem>().Where(i => ((Game)i.Tag).Source == "직접 추가").ToList();
            if (sel.Count == 0) { MessageBox.Show(this, "직접 추가한 항목에 체크한 뒤 눌러 주세요.\n(실제 파일은 지워지지 않습니다.)", Text); return; }
            foreach (var i in sel) list.Items.Remove(i);
            SaveFolders();
            UpdateSummary();
        }

        void Report(long done, long total, string file)
        {
            Interlocked.Exchange(ref pDone, done);
            Interlocked.Exchange(ref pTotal, total);
            pFile = file;
        }

        void ShowProgress()
        {
            long t = Interlocked.Read(ref pTotal), d = Interlocked.Read(ref pDone);
            bar.Value = t > 0 ? (int)Math.Min(1000, d * 1000.0 / t) : 0;
            if (d != lastDone) { lastDone = d; lastMove = DateTime.Now; }
            string elapsed = "   (" + (DateTime.Now - jobStart).ToString(@"h\:mm\:ss") + " 지남)";
            string what = (DateTime.Now - lastMove).TotalSeconds > 8
                ? "큰 파일을 처리하는 중입니다. 몇 분 걸릴 수 있으니 닫지 마세요." : Path.GetFileName(pFile);
            status.Text = (job != null && job.IsCancellationRequested ? "처리 중인 파일을 안전하게 마치는 중입니다..."
                : pTitle + "  " + Gb(d) + " / " + Gb(t) + "   " + what) + elapsed;
        }

        async Task StartJob(bool compressing)
        {
            var items = list.CheckedItems.Cast<ListViewItem>().ToList();
            if (items.Count == 0) { MessageBox.Show(this, "먼저 압축할 항목에 체크해 주세요.", Text); return; }
            Algo algo = ((Choice)mode.SelectedItem).Algo;
            bool check = verify.Checked;
            bool needAdmin = false;
            var notes = new List<string>();
            long totalSaved = 0;

            await RunJob(true, async ct =>
            {
                SetThreadExecutionState(0x80000001); // 작업 중 절전 방지
                try
                {
                    foreach (var it in items)
                    {
                        var g = (Game)it.Tag;
                        string why = Engine.CheckPath(g.Folder);
                        // 낱개 파일은 실행 파일일 때만 확인 (그 밖의 파일은 열 때 사용 중인지 알 수 있다)
                        if (why == null && (Directory.Exists(g.Folder) || g.Folder.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
                        {
                            string run = await Task.Run(() => Engine.RunningProgram(g.Folder));
                            if (run != null) why = "프로그램이 실행 중입니다(" + run + "). 끈 뒤 다시 해 주세요.";
                        }
                        if (why != null) { it.SubItems[5].Text = "건너뜀"; notes.Add(g.Name + ": " + why); continue; }

                        status.Text = g.Name + " 확인 중...";
                        var scan = await Measure(it, ct);
                        if (compressing && scan.DirectStorage && MessageBox.Show(this,
                            g.Name + "은(는) DirectStorage(고속 로딩 기술)를 쓰는 게임입니다.\n압축하면 로딩이 느려지거나 끊길 수 있어 권하지 않습니다.\n\n그래도 압축할까요?",
                            Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                        { notes.Add(g.Name + ": DirectStorage 게임이라 건너뛰었습니다."); continue; }
                        if (!compressing)
                        {
                            long need = Engine.RestoreSpace(scan) + (1L << 30);
                            long free = new DriveInfo(Path.GetPathRoot(Engine.Norm(g.Folder))).AvailableFreeSpace;
                            if (free < need) { notes.Add(g.Name + ": 되돌리려면 빈 공간이 " + Gb(need) + " 필요합니다. (현재 " + Gb(free) + ")"); continue; }
                        }

                        it.SubItems[5].Text = compressing ? "압축 중..." : "되돌리는 중...";
                        pTitle = g.Name; pFile = ""; pDone = 0; pTotal = scan.Size;
                        jobStart = lastMove = DateTime.Now; lastDone = 0;
                        timer.Start();
                        JobResult r = await Task.Run(() => compressing
                            ? Engine.Compress(scan, algo, check, Report, ct)
                            : Engine.Restore(scan, Report, ct));
                        timer.Stop();

                        long before = scan.OnDisk;
                        var after = await Measure(it, CancellationToken.None);
                        long diff = before - after.OnDisk;
                        if (compressing) totalSaved += Math.Max(0, diff);
                        string note = g.Name + ": " + (compressing
                            ? (r.Done > 0 ? Gb(Math.Max(0, diff)) + " 절약"
                                : r.DriveUnsupported ? "이 드라이브에서는 압축할 수 없습니다."
                                : r.Denied + r.InUse + r.Failed > 0 || r.DiskFull || r.Cancelled ? "압축한 파일이 없습니다." : "더 줄일 수 있는 파일이 없습니다.")
                            : r.Done + "개 파일을 되돌렸습니다.");
                        if (r.DriveUnsupported) note += "\n  - " + Path.GetPathRoot(Engine.Norm(g.Folder)) + " 드라이브가 Windows 파일 압축을 지원하지 않습니다. 파일 내용은 바뀌지 않았습니다.\n  - 게임이라면 런처에서 C: 같은 다른 드라이브로 옮긴 뒤 다시 해 보세요.";
                        if (r.Done == 0 && scan.Unsupported > 0) note += "\n  - OneDrive 동기화, 링크, 암호화 등으로 압축할 수 없는 파일 " + scan.Unsupported + "개";
                        if (r.Denied > 0) { note += "\n  - 권한이 없어 못 한 파일 " + r.Denied + "개"; needAdmin = true; }
                        if (r.InUse > 0) note += "\n  - 다른 프로그램이 쓰고 있는 파일 " + r.InUse + "개";
                        if (r.Failed > 0) note += "\n  - 실패한 파일 " + r.Failed + "개 (" + r.Errors.First() + ")";
                        if (r.DiskFull) note += "\n  - 디스크 공간이 부족해 멈췄습니다.";
                        if (r.Cancelled) note += "\n  - 중간에 중지했습니다.";
                        notes.Add(note);
                        if (r.Cancelled) break;
                    }
                }
                finally { SetThreadExecutionState(0x80000000); }
                bar.Value = 0;
                status.Text = "작업을 마쳤습니다.";
            });

            if (IsDisposed || notes.Count == 0) return;
            bool admin = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
            string msg = (compressing && items.Count > 1 ? "모두 " + Gb(totalSaved) + " 절약했습니다.\n\n" : "") + Shorten(notes);
            if (needAdmin && !admin && !IsStoreApp())
            {
                if (MessageBox.Show(this, msg + "\n\n관리자 권한으로 다시 열까요? 열린 뒤 같은 작업을 한 번 더 하면 나머지도 처리됩니다.", Text, MessageBoxButtons.YesNo) == DialogResult.Yes)
                    RestartAsAdmin();
            }
            else MessageBox.Show(this, msg, Text);
        }

        void RestartAsAdmin()
        {
            try
            {
                // 이 창이 완전히 닫힌 뒤 새 창이 뜨도록 잠깐 기다렸다 실행한다
                Process.Start(new ProcessStartInfo("cmd.exe", "/c timeout /t 1 /nobreak >nul & start \"\" \"" + Application.ExecutablePath + "\"")
                { Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden });
                Close();
            }
            catch (Win32Exception) { } // 사용자가 권한 요청을 거절함
        }
    }
}
