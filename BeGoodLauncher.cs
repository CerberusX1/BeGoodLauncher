// Be Good Setup / Launcher: what every player installs (one exe).
//  - Started from anywhere else (Downloads): installs itself (folder, shortcuts, Windows "Apps" entry), then carries on as the launcher.
//  - Installed: reads the version file on GitHub, updates itself, checks the game files and downloads only what changed
//    (LauncherDelta.cs), checks Windows parts, then waits for Play. "Verify game files" in Options reads and repairs everything.
//    First start: tests the PC (the game's own benchmark, no window) and sets the graphics; Options changes them (GraphicsOptions.cs).
//  - "--uninstall": removes the game (saves are kept).
// Built with build.ps1 (the C# compiler that comes with Windows, C# 5). Addresses come from Config.cs (made by build.ps1);
// a launcher.ini next to the exe overrides them (tests).
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("Be Good Launcher")]
[assembly: System.Reflection.AssemblyProduct("Be Good Launcher")]
[assembly: System.Reflection.AssemblyCompany("Arcadia")]
[assembly: System.Reflection.AssemblyDescription("Installs, updates and starts the game Be Good")]

static class Program
{
	[STAThread]
	static void Main(string[] args)
	{
		ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;      // TLS 1.2
		Application.EnableVisualStyles();
		Application.Run(new LauncherForm(args));
	}
}

partial class LauncherForm : Form
{
	public const string GameName = "Be Good", ExeFile = "BeGoodLauncher.exe", RegKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\BeGood";
	readonly string Me = Application.ExecutablePath;
	string Home = AppDomain.CurrentDomain.BaseDirectory;
	readonly string[] Args;
	string VersionUrl = LauncherConfig.VersionUrl, PackUrl = LauncherConfig.PackUrl, ExeName = "BeGood.exe", GameArgs = "";
	bool AutoStart = false;      // tests only (launcher.ini): start the game without waiting for Play

	readonly Label Status = new Label(), Info = new Label(), NewsHead = new Label();
	readonly RichTextBox News = new RichTextBox();
	Image Art;
	readonly ProgressBar Bar = new ProgressBar();
	readonly Button Play = new Button(), Retry = new Button(), Install = new Button(), Browse = new Button(), Options = new Button(), Quit = new Button();
	readonly TextBox Folder = new TextBox();
	readonly CheckBox Desktop = new CheckBox();
	volatile bool bClosing;

	static readonly Color Gold = Color.FromArgb(236, 212, 180), Dark = Color.FromArgb(14, 11, 8), Panel = Color.FromArgb(30, 24, 17), Light = Color.FromArgb(225, 215, 195);

	const int W = 440, H = 660, Band = 404, Side = 540, X0 = W + 28, Wide = Side - 56;      // poster W x H on the left; right of it "What's new" down to Band, the buttons below

	public LauncherForm(string[] args)
	{
		Args = args;
		Text = GameName;
		FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; DoubleBuffered = true;
		ClientSize = new Size(W + Side, H); StartPosition = FormStartPosition.CenterScreen; BackColor = Dark;
		try { Icon = Icon.ExtractAssociatedIcon(Me); } catch { }
		LoadArt();
		NewsHead.Text = "WHAT'S NEW"; NewsHead.ForeColor = Gold; NewsHead.BackColor = Dark; NewsHead.Font = new Font("Segoe UI Semibold", 15f); NewsHead.SetBounds(X0, 20, Wide, 30);
		News.ReadOnly = true; News.BorderStyle = BorderStyle.None; News.BackColor = Dark; News.ForeColor = Light; News.Font = new Font("Segoe UI", 10f);
		News.ScrollBars = RichTextBoxScrollBars.Vertical; News.SetBounds(X0, 58, Wide + 14, Band - 72); News.TabStop = false; News.DetectUrls = false;
		News.Text = "Be good.\n\nThe changes of each update show here.";

		Status.ForeColor = Light; Status.BackColor = Color.Transparent; Status.Font = new Font("Segoe UI", 11f);
		Status.TextAlign = ContentAlignment.MiddleLeft; Status.SetBounds(X0, Band + 10, Wide, 64);
		Info.ForeColor = Color.FromArgb(185, 170, 140); Info.BackColor = Color.Transparent; Info.Font = new Font("Segoe UI", 9f);
		Info.SetBounds(X0, H - 26, Wide, 20);
		Bar.SetBounds(X0, Band + 84, Wide, 12); Bar.Maximum = 1000;
		Style(Play, "PLAY", X0, Band + 112, Wide, 60, 18f); Play.Click += delegate { StartGame(); }; Play.BackColor = Color.FromArgb(120, 16, 14); Play.FlatAppearance.MouseOverBackColor = Color.FromArgb(165, 24, 20);
		Style(Retry, "Try again", X0, Band + 112, Wide, 60, 13f); Retry.Click += delegate { Begin(bVerifying); };
		Style(Install, "Install", X0, Band + 112, Wide, 60, 15f); Install.Click += delegate { DoInstall(); }; Install.BackColor = Play.BackColor; Install.FlatAppearance.MouseOverBackColor = Play.FlatAppearance.MouseOverBackColor;
		Style(Options, "Options", X0, Band + 180, Wide / 2 - 5, 40, 11f); Options.Click += delegate { ShowOptions(); };
		Style(Quit, "Quit", X0 + Wide / 2 + 5, Band + 180, Wide / 2 - 5, 40, 11f); Quit.Click += delegate { Close(); }; Quit.Visible = true;
		Folder.SetBounds(X0, Band + 78, Wide - 110, 26); Folder.BackColor = Panel; Folder.ForeColor = Light; Folder.BorderStyle = BorderStyle.FixedSingle; Folder.Font = new Font("Segoe UI", 10f); Folder.Visible = false;
		Browse.Text = "Change..."; Browse.SetBounds(X0 + Wide - 102, Band + 77, 102, 28); Browse.FlatStyle = FlatStyle.Flat; Browse.ForeColor = Gold; Browse.BackColor = Panel; Browse.Visible = false;
		Browse.Click += delegate { using (var D = new FolderBrowserDialog()) { D.Description = "Where should " + GameName + " go? A folder named \"" + GameName + "\" is made inside it."; if (D.ShowDialog(this) == DialogResult.OK) Folder.Text = Path.Combine(D.SelectedPath, GameName); } };
		Desktop.Text = "Shortcut on the desktop"; Desktop.Checked = true; Desktop.ForeColor = Light; Desktop.BackColor = Color.Transparent; Desktop.SetBounds(X0, Band + 190, Wide / 2 - 5, 22); Desktop.Visible = false;
		Controls.AddRange(new Control[] { Status, Info, Bar, Play, Retry, Install, Options, Quit, Folder, Browse, Desktop, NewsHead, News });
		FormClosing += delegate { bClosing = true; };
		Shown += delegate { Start(); };
		// test only: --snap=file.png takes a picture of the window (and of Options with --snap-options) and closes
		foreach (string A in args) if (A.StartsWith("--snap=")) { string F = A.Substring(7); var T = new System.Windows.Forms.Timer(); T.Interval = 2500; T.Tick += delegate { if (!Play.Visible && !Retry.Visible && !Install.Visible) return; T.Stop(); Snap(this, F); if (Array.IndexOf(args, "--snap-options") >= 0 && Options.Visible) { var O = new OptionsForm(new GameSettings().Build(), delegate { return false; }); O.Shown += delegate { Application.DoEvents(); Snap(O, F.Replace(".png", "_options.png")); O.Close(); }; O.ShowDialog(this); } Close(); }; T.Start(); }
	}

	static void Snap(Form F, string File)
	{
		F.TopMost = true; F.Activate(); Application.DoEvents(); System.Threading.Thread.Sleep(400); Application.DoEvents();
		using (var B = new Bitmap(F.Width, F.Height)) { using (var G = Graphics.FromImage(B)) G.CopyFromScreen(F.Location, Point.Empty, F.Size); B.Save(File); }      // a screen copy: DrawToBitmap leaves rich text boxes empty
	}

	/** The poster belongs to the game, not to this program: it comes from the game's release files and is kept next to the launcher. */
	void LoadArt()
	{
		string Cache = Path.Combine(Home, "background.jpg");
		try { if (File.Exists(Cache)) { Art = Image.FromStream(new MemoryStream(File.ReadAllBytes(Cache))); return; } } catch { }
		var T = new Thread(delegate()
		{
			try
			{
				byte[] Raw;
				using (var Rs = Request(new Uri(new Uri(VersionUrl), "background.jpg").AbsoluteUri).GetResponse()) using (var In = Rs.GetResponseStream()) using (var M = new MemoryStream()) { In.CopyTo(M); Raw = M.ToArray(); }
				Image I = Image.FromStream(new MemoryStream(Raw));
				if (IsInstalledCopy) File.WriteAllBytes(Cache, Raw);
				Ui(delegate { Art = I; Invalidate(); });
			}
			catch (Exception E) { if (IsInstalledCopy) Log("picture: " + E.Message); }
		});
		T.IsBackground = true; T.Start();
	}

	/** The poster on the left, a thin line above the buttons. */
	protected override void OnPaintBackground(PaintEventArgs E)
	{
		E.Graphics.Clear(Dark);
		if (Art != null) { E.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic; E.Graphics.DrawImage(Art, 0, 0, W, H); }
		else using (var F = new Font("Georgia", 44f)) using (var B = new SolidBrush(Gold)) using (var Red = new SolidBrush(Color.FromArgb(120, 16, 14))) using (var C = new StringFormat { Alignment = StringAlignment.Center })
			{ E.Graphics.DrawString(GameName, F, B, new RectangleF(0, H * 0.36f, W, 90), C); E.Graphics.FillRectangle(Red, W * 0.2f, H * 0.36f + 92, W * 0.6f, 4); }
		using (var P = new Pen(Color.FromArgb(90, Gold))) E.Graphics.DrawLine(P, X0, Band, X0 + Wide, Band);
	}

	void Style(Button B, string T, int X, int Y, int Wd, int Ht, float Size)
	{
		B.Text = T; B.SetBounds(X, Y, Wd, Ht); B.FlatStyle = FlatStyle.Flat; B.BackColor = Panel; B.ForeColor = Gold; B.Cursor = Cursors.Hand;
		B.FlatAppearance.BorderColor = Gold; B.FlatAppearance.MouseOverBackColor = Color.FromArgb(70, 50, 24); B.Font = new Font("Segoe UI Semibold", Size); B.Visible = false;
	}

	void Ui(Action A) { if (bClosing) return; try { BeginInvoke(A); } catch { } }
	/** The small line at the bottom: which game and which launcher this is (the two have their own version numbers). */
	void ShowInfo() { string V = Installed; Info.Text = (V != "" ? "Game: Alpha V" + V + "     " : "") + "Launcher: V" + LauncherConfig.Version; }
	void Say(string T) { Ui(delegate { Status.Text = T; }); }

	// ------------------------------------------------------------------ install / uninstall

	static string InstalledAt()
	{
		using (var K = Registry.CurrentUser.OpenSubKey(RegKey))
		{
			string P = K == null ? null : K.GetValue("InstallLocation") as string;
			return P != null && File.Exists(Path.Combine(P, ExeFile)) ? P : null;
		}
	}

	bool IsInstalledCopy { get { return File.Exists(Path.Combine(Home, "installed.txt")) || File.Exists(Path.Combine(Home, "launcher.ini")); } }

	void Start()
	{
		foreach (string A in Args)
		{
			if (A == "--uninstall") { Uninstall(); return; }
			if (A.StartsWith("--install-to=")) { Folder.Text = A.Substring(13); Desktop.Checked = Array.IndexOf(Args, "--no-desktop") < 0; DoInstall(); return; }      // quiet install (tests)
		}
		if (IsInstalledCopy)
		{
			try { string Old = Path.Combine(Home, ExeFile + ".old"); if (File.Exists(Old)) File.Delete(Old); } catch { }      // left by a launcher update
			Begin(Array.IndexOf(Args, "--verify") >= 0); return;
		}
		string At = InstalledAt();
		if (At != null)
		{
			// installed already: this is the download again, so use the installed one
			Process.Start(new ProcessStartInfo(Path.Combine(At, ExeFile)) { WorkingDirectory = At, UseShellExecute = false });
			Close(); return;
		}
		Status.Text = "This installs the Be Good launcher. It then downloads the game (about 350 MB; 1.5 GB of free space needed) and keeps it up to date.";
		News.Clear(); News.SelectionFont = new Font("Segoe UI Semibold", 11.5f); News.SelectionColor = Gold; News.AppendText("What this changes on your PC\n\n");
		foreach (string L in new[] { "Puts the launcher and the game into the folder you choose below.", "Adds a shortcut to the Start menu and, if you want, to the desktop.", "Adds Be Good to the list of apps in Windows, where you can remove it again. Your saves are kept.", "If your PC does not have it, installs Microsoft's Visual C++ runtime. Windows asks you first.", "Downloads the game and its updates from GitHub. Nothing about you or your PC is sent." })
			{ News.SelectionFont = News.Font; News.SelectionColor = Light; News.SelectionBullet = true; News.SelectionIndent = 4; News.BulletIndent = 12; News.AppendText(L + "\n"); News.SelectionBullet = false; }
		NewsHead.Text = "BEFORE YOU INSTALL";
		ShowInfo();
		Folder.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", GameName);
		Folder.Visible = Browse.Visible = Desktop.Visible = Install.Visible = true;
		Bar.Visible = false;
	}

	void DoInstall()
	{
		string To = Folder.Text.Trim();
		try
		{
			if (To == "" || !Path.IsPathRooted(To)) throw new Exception("Please choose a full folder path.");
			Directory.CreateDirectory(To);
			string Exe = Path.Combine(To, ExeFile);
			File.Copy(Me, Exe, true);
			File.WriteAllText(Path.Combine(To, "installed.txt"), DateTime.Now.ToString("yyyy-MM-dd"));
			string Start = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), GameName + ".lnk");
			Shortcut(Start, Exe, To);
			if (Desktop.Checked) Shortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), GameName + ".lnk"), Exe, To);
			using (var K = Registry.CurrentUser.CreateSubKey(RegKey))
			{
				K.SetValue("DisplayName", GameName + " (alpha)");
				K.SetValue("Publisher", "Arcadia");
				K.SetValue("DisplayIcon", Exe);
				K.SetValue("InstallLocation", To);
				K.SetValue("UninstallString", "\"" + Exe + "\" --uninstall");
				K.SetValue("NoModify", 1, RegistryValueKind.DWord);
				K.SetValue("NoRepair", 1, RegistryValueKind.DWord);
				K.SetValue("EstimatedSize", 530000, RegistryValueKind.DWord);
			}
			Process.Start(new ProcessStartInfo(Exe) { WorkingDirectory = To, UseShellExecute = false });
			Close();
		}
		catch (Exception E) { Status.Text = "Could not install there: " + E.Message; }
	}

	static void Shortcut(string Lnk, string Target, string Dir)
	{
		Type T = Type.GetTypeFromProgID("WScript.Shell");
		object Sh = Activator.CreateInstance(T);
		object L = T.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, Sh, new object[] { Lnk });
		Type LT = L.GetType();
		LT.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, L, new object[] { Target });
		LT.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, L, new object[] { Dir });
		LT.InvokeMember("Description", System.Reflection.BindingFlags.SetProperty, null, L, new object[] { "Play " + GameName });
		LT.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, L, null);
	}

	void Uninstall()
	{
		if (Array.IndexOf(Args, "--quiet") < 0 && MessageBox.Show(this, "Remove " + GameName + " from this PC?\n\nYour saves and settings stay on this PC (" + SavesDir + "), so a new install finds them again.", GameName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) { Close(); return; }
		try
		{
			string Dir = Home.TrimEnd('\\');
			foreach (string L in new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), GameName + ".lnk"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), GameName + ".lnk") })
				if (File.Exists(L)) File.Delete(L);
			Registry.CurrentUser.DeleteSubKeyTree(RegKey, false);
			string Game = Path.Combine(Dir, GameName);
			Log("uninstall " + Game + " exists " + Directory.Exists(Game));
			if (Directory.Exists(Game))
			{
				foreach (string D in Directory.GetDirectories(Game)) if (!D.EndsWith("BeGood")) Directory.Delete(D, true);
				foreach (string F in Directory.GetFiles(Game)) File.Delete(F);
				string Proj = Path.Combine(Game, "BeGood");
				if (Directory.Exists(Proj)) foreach (string D in Directory.GetDirectories(Proj)) if (!D.EndsWith("Saved")) Directory.Delete(D, true);
			}
			foreach (string F in Directory.GetFiles(Dir)) if (!F.EndsWith(ExeFile, StringComparison.OrdinalIgnoreCase)) try { File.Delete(F); } catch { }
			// A running program cannot delete itself, but it can be moved: into the temporary folder, which Windows cleans up.
			string Left = "";
			try { File.Move(Me, Path.Combine(Path.GetTempPath(), "BeGoodLauncher_removed_" + DateTime.Now.Ticks + ".exe")); } catch (Exception E) { Log("uninstall: " + E.Message); }
			if (File.Exists(Me)) Left = "\n\nOne file is left, please delete it yourself:\n" + Me;
			else if (Directory.Exists(Dir) && Directory.GetFileSystemEntries(Dir).Length == 0) { Directory.SetCurrentDirectory(Path.GetTempPath()); try { Directory.Delete(Dir); } catch { } }
			if (Array.IndexOf(Args, "--quiet") < 0) MessageBox.Show(this, GameName + " was removed. Your saves are still in:\n" + SavesDir + Left, GameName);
		}
		catch (Exception E) { Log("uninstall: " + E); if (Array.IndexOf(Args, "--quiet") < 0) MessageBox.Show(this, "Could not remove everything: " + E.Message, GameName); }
		Close();
	}

	static string SavesDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BeGood", "Saved"); } }

	// ------------------------------------------------------------------ launcher

	bool bVerifying;      // the running check was asked for with "Verify game files"

	void Begin(bool bVerify)
	{
		bVerifying = bVerify;
		Play.Visible = Retry.Visible = Options.Visible = false; Bar.Visible = true; Bar.Value = 0;
		ShowNews();
		ShowInfo();
		Say(bVerify ? "Checking the game files..." : "Looking for updates...");
		var T = new Thread(Work); T.IsBackground = true; T.Start();
	}

	/** "What's new": fetched with the version file, kept for starts without internet. */
	void GetNews(string U)
	{
		string Cache = Path.Combine(Home, "changelog.txt");
		try { File.WriteAllText(Cache, Fetch(U)); } catch (Exception E) { Log("changelog: " + E.Message); }
		ShowNews();
	}

	void ShowNews()
	{
		string Cache = Path.Combine(Home, "changelog.txt");
		if (!File.Exists(Cache)) return;
		string[] L = File.ReadAllText(Cache).Replace("\r", "").Trim().Split('\n');
		Ui(delegate
		{
			News.Clear();
			foreach (string Raw in L)
			{
				string T = Raw.Replace("**", "").TrimEnd();
				if (T.StartsWith("## ")) { News.SelectionFont = new Font("Segoe UI Semibold", 11.5f); News.SelectionColor = Gold; News.AppendText(T.Substring(3) + "\n\n"); continue; }
				News.SelectionFont = News.Font; News.SelectionColor = Light;
				if (T.StartsWith("- ")) { News.SelectionBullet = true; News.SelectionIndent = 4; News.BulletIndent = 12; News.AppendText(T.Substring(2) + "\n"); News.SelectionBullet = false; }
				else if (T != "") News.AppendText(T + "\n");
			}
			News.SelectionStart = 0; News.ScrollToCaret();
		});
	}

	void ReadIni()
	{
		string P = Path.Combine(Home, "launcher.ini");
		if (!File.Exists(P)) return;
		foreach (string L in File.ReadAllLines(P))
		{
			int I = L.IndexOf('=');
			if (I < 1 || L.TrimStart().StartsWith(";")) continue;
			string K = L.Substring(0, I).Trim().ToLowerInvariant(), V = L.Substring(I + 1).Trim();
			if (K == "versionurl") VersionUrl = V;
			else if (K == "packurl") PackUrl = V;
			else if (K == "exe") ExeName = V;
			else if (K == "gameargs") GameArgs = V;
			else if (K == "autostart") AutoStart = V != "0" && V.ToLowerInvariant() != "false";
		}
	}

	string GameDir { get { return Path.Combine(Home, GameName); } }
	string Installed
	{
		get { string P = Path.Combine(GameDir, "launcher_version.txt"); return File.Exists(P) && File.Exists(Path.Combine(GameDir, ExeName)) ? File.ReadAllText(P).Trim() : ""; }
	}

	/** Downloads a newer launcher, puts it in place of this one and starts it. True when this copy is closing. */
	bool SelfUpdate(string Line)
	{
		string[] P = Line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
		long Want;
		if (P.Length < 2 || !long.TryParse(P[0], out Want) || Want <= LauncherConfig.Build) return false;
		if (Array.IndexOf(Args, "--updated=" + Want) >= 0) { Log("launcher update: still older after an update, skipped"); return false; }
		string Exe = Path.Combine(Home, ExeFile), New = Exe + ".new", Old = Exe + ".old";
		try
		{
			Say("Updating the launcher" + (P.Length > 3 ? " to V" + P[3] : "") + "...");
			if (File.Exists(New)) File.Delete(New);
			var R = Request(P[1] + (P[1].Contains("?") ? "&" : "?") + "t=" + DateTime.UtcNow.Ticks);
			using (var Rs = R.GetResponse()) using (var In = Rs.GetResponseStream()) using (var Out = File.Create(New)) In.CopyTo(Out);
			using (var Fs = File.OpenRead(New)) if (Fs.Length < 100000 || Fs.ReadByte() != 'M' || Fs.ReadByte() != 'Z') throw new Exception("the download is not a program");
			if (P.Length > 2 && Delta.FileHash(New, null) != P[2].ToLowerInvariant()) throw new Exception("the download is damaged");
			if (File.Exists(Old)) File.Delete(Old);
			File.Move(Me, Old);            // a running program can be renamed, not overwritten
			File.Move(New, Exe);
			Log("launcher update: V" + LauncherConfig.Version + " (" + LauncherConfig.Build + ") -> " + (P.Length > 3 ? "V" + P[3] : "") + " (" + Want + ")");
			string A = "--updated=" + Want; foreach (string X in Args) if (!X.StartsWith("--updated")) A += " \"" + X + "\"";
			Process.Start(new ProcessStartInfo(Exe, A) { WorkingDirectory = Home, UseShellExecute = false });
			Ui(delegate { Close(); });
			return true;
		}
		catch (Exception E)
		{
			Log("launcher update: " + E.Message);
			try { if (!File.Exists(Exe) && File.Exists(Old)) File.Move(Old, Exe); } catch { }
			return false;
		}
	}

	/** "0.0.0.6b" as something that can be compared: a letter comes after the version without one. */
	static bool Older(string A, string B)
	{
		string[] X = A.Split('.'), Y = B.Split('.');
		for (int i = 0; i < Math.Max(X.Length, Y.Length); ++i)
		{
			Match P = Regex.Match(i < X.Length ? X[i] : "0", "^([0-9]*)(.*)$"), Q = Regex.Match(i < Y.Length ? Y[i] : "0", "^([0-9]*)(.*)$");
			int N, M; int.TryParse(P.Groups[1].Value, out N); int.TryParse(Q.Groups[1].Value, out M);
			if (N != M) return N < M;
			int C = string.CompareOrdinal(P.Groups[2].Value, Q.Groups[2].Value);
			if (C != 0) return C < 0;
		}
		return false;
	}

	void Work()
	{
		try
		{
			ReadIni();
			string Have = Installed, Want = "", List = null;
			try
			{
				// version file: the version / its file list / its "What's new" / "<launcher build> <address> <SHA256> <launcher version>" (addresses may be relative)
				string[] Lines = Fetch(VersionUrl).Replace("\r", "").Split('\n');
				Uri Base = new Uri(VersionUrl);
				string V = Regex.Match(Lines[0], @"^[0-9][0-9A-Za-z.\-]*$").Value;
				if (V == "" || Lines.Length < 4) throw new Exception("the version file is not right");
				GetNews(new Uri(Base, Lines[2].Trim()).AbsoluteUri);
				if (SelfUpdate(Lines[3].Trim())) return;
				Want = V; List = new Uri(Base, Lines[1].Trim()).AbsoluteUri;
			}
			catch (Exception E) { Log("version check: " + E.Message); }

			// right after an update GitHub may still show the version before for a few minutes: never go back
			if (Want != "" && Have != "" && Older(Want, Have)) { Log("version file still says " + Want); Want = Have; List = null; }
			bool bOffline = Want == "";
			if (bOffline)
			{
				if (Have == "") { Fail("Could not reach the download. Check the internet connection and try again."); return; }
				Want = Have;
			}
			else
			{
				// left by launchers that downloaded the whole game as a zip
				foreach (string Old in Directory.GetFiles(Home, "download_*")) try { File.Delete(Old); } catch { }
				if (Directory.Exists(Path.Combine(Home, "_unpacking"))) try { Directory.Delete(Path.Combine(Home, "_unpacking"), true); } catch { }
				if (Have != Want) Say(Have == "" ? "Getting Be Good " + Want + "..." : "Update found: " + Have + " -> " + Want + "...");
			}
			string Report = "";
			if (bVerifying || List != null) Report = ApplyManifest(List, Want, bVerifying);
			if (bClosing || !Deps()) return;
			FirstSettings();
			string Msg = bVerifying && Report != "" ? Report
				: bOffline ? "Could not check for updates (no internet?). Version " + Have + " is installed."
				: Have == "" ? "Be Good " + Want + " is installed."
				: Have != Want ? "Updated from " + Have + " to " + Want + " (" + Mb(Downloaded) + " downloaded)."
				: Report != "" ? Report : "Version " + Have + " is the newest.";
			bVerifying = false;
			Log("ready: " + Msg);
			Ready(Msg, bOffline);
		}
		catch (Exception E)
		{
			if (bClosing) return;
			Log(E.ToString());
			Fail("Something went wrong: " + E.Message + (Installed != "" ? "\nYou can still play the installed version." : ""));
		}
	}

	// ------------------------------------------------------------------ what the game needs from Windows

	/** True when the game can start. The game brings DirectX 12 and DirectML itself; Windows 10/11 brings XInput.
	 *  The Microsoft Visual C++ runtime is installed from the copy inside the game (Microsoft's own installer). */
	bool Deps()
	{
		string Sys = Environment.GetFolderPath(Environment.SpecialFolder.System);
		if (!Environment.Is64BitOperatingSystem) { Fail("Be Good needs 64-bit Windows 10 or 11."); return false; }
		if (!File.Exists(Path.Combine(Sys, "d3d12.dll")) || !File.Exists(Path.Combine(Sys, "XInput1_4.dll"))) { Fail("Be Good needs Windows 10 or 11 with DirectX 12. Please run Windows Update."); return false; }
		string Redist = Path.Combine(GameDir, "Engine", "Extras", "Redist", "en-us", "vc_redist.x64.exe");
		Version Need = new Version(14, 0);
		if (File.Exists(Redist)) { var V = FileVersionInfo.GetVersionInfo(Redist); Need = new Version(V.FileMajorPart, V.FileMinorPart, V.FileBuildPart); }
		Version Have = VcRuntime();
		Log("Visual C++ runtime: have " + Have + ", game brings " + Need);
		if (Have != null && Have >= Need) return true;
		if (!File.Exists(Redist))
		{
			if (Have != null) return true;      // older is still fine for most; nothing to install from
			Fail("The Microsoft Visual C++ runtime is missing and the game has no copy of it. Please install \"Visual C++ Redistributable x64\" from Microsoft."); return false;
		}
		Say("Installing the Microsoft Visual C++ runtime the game needs...\nWindows will ask for permission: please press Yes.");
		try
		{
			var P = Process.Start(new ProcessStartInfo(Redist, "/install /passive /norestart") { UseShellExecute = true, Verb = "runas" });
			P.WaitForExit();
			Log("vc_redist exit " + P.ExitCode);
			// 0 done, 1638 a newer one is there, 3010 done but wants a restart
			if (P.ExitCode != 0 && P.ExitCode != 1638 && P.ExitCode != 3010 && VcRuntime() == null) { Fail("The Visual C++ runtime did not install (code " + P.ExitCode + "). Press Try again."); return false; }
			if (P.ExitCode == 3010) Say("Installed. Windows may want a restart later; the game can start now.");
			return true;
		}
		catch (System.ComponentModel.Win32Exception)      // permission refused
		{
			if (Have != null) return true;
			Fail("The game needs the Microsoft Visual C++ runtime. Press Try again and answer Yes when Windows asks.");
			return false;
		}
	}

	static Version VcRuntime()
	{
		try
		{
			using (var B = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
			using (var K = B.OpenSubKey(@"SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\X64"))
			{
				if (K == null || Convert.ToInt32(K.GetValue("Installed", 0)) != 1) return null;
				return new Version(Convert.ToInt32(K.GetValue("Major", 14)), Convert.ToInt32(K.GetValue("Minor", 0)), Convert.ToInt32(K.GetValue("Bld", 0)));
			}
		}
		catch { return null; }
	}

	/** First start (or after the settings were lost): the game tests the PC and picks the graphics settings. */
	void FirstSettings()
	{
		if (new GameSettings().Detected) return;
		Say("First start: testing your PC to pick the best graphics settings...\nThis takes about one to two minutes.");
		Ui(delegate { Bar.Style = ProgressBarStyle.Marquee; });
		GameSettings.AutoDetect(Path.Combine(GameDir, ExeName), GameDir, Log);
	}

	void Ready(string Msg, bool bWarn)
	{
		string Gfx = "";
		try { var G = new GameSettings().Build(); if (G.Detected) Gfx = "\nGraphics: " + G.Summary() + ". Change them under Options."; } catch (Exception E) { Log("settings: " + E.Message); }
		Ui(delegate
		{
			Status.Text = Msg + Gfx; Bar.Style = ProgressBarStyle.Continuous; Bar.Value = Bar.Maximum;
			Play.Visible = Options.Visible = true; Retry.Visible = false;
			ShowInfo();
			Play.Focus();
			if (AutoStart && !bWarn) StartGame();
		});
	}

	void Fail(string Msg)
	{
		Ui(delegate
		{
			Status.Text = Msg; Bar.Style = ProgressBarStyle.Continuous;
			bool Have = Installed != "";
			Play.Visible = Options.Visible = Have; Retry.Visible = true;
			// with a game installed: Play stays big, Try again takes the place of Options
			if (Have) { Retry.SetBounds(X0, Band + 180, Wide / 2 - 5, 40); Retry.Font = new Font("Segoe UI Semibold", 11f); Options.Visible = false; }
			else { Retry.SetBounds(X0, Band + 112, Wide, 60); Retry.Font = new Font("Segoe UI Semibold", 13f); }
		});
	}

	void ShowOptions()
	{
		string Exe = Path.Combine(GameDir, ExeName);
		using (var F = new OptionsForm(new GameSettings().Build(), delegate { return GameSettings.AutoDetect(Exe, GameDir, Log); }))
			{ F.ShowDialog(this); if (F.bVerify) { Begin(true); return; } }
		try { var G = new GameSettings().Build(); Status.Text = "Ready to play.\nGraphics: " + G.Summary() + "."; } catch { }
	}

	void StartGame()
	{
		string Exe = Path.Combine(GameDir, ExeName);
		if (!File.Exists(Exe)) { Status.Text = "The game is not installed yet."; Retry.Visible = true; return; }
		string A = GameArgs;
		foreach (string X in Args) if (!X.StartsWith("--updated") && X != "--verify") A += " \"" + X + "\"";
		Process.Start(new ProcessStartInfo(Exe, A.Trim()) { WorkingDirectory = GameDir, UseShellExecute = false });
		Close();
	}

	// ------------------------------------------------------------------ internet and disk

	static readonly CookieContainer Cookies = new CookieContainer();
	static HttpWebRequest Request(string U)
	{
		var R = (HttpWebRequest)WebRequest.Create(U);
		R.UserAgent = "BeGoodLauncher/" + LauncherConfig.Version; R.AllowAutoRedirect = true; R.Timeout = 30000; R.ReadWriteTimeout = 60000;
		R.CookieContainer = Cookies;
		return R;
	}

	static string Fetch(string U)
	{
		var R = Request(U + (U.Contains("?") ? "&" : "?") + "t=" + DateTime.UtcNow.Ticks);      // never an old copy
		using (var Rs = R.GetResponse())
		using (var Sr = new StreamReader(Rs.GetResponseStream())) return Sr.ReadToEnd();
	}

	void CheckSpace(long Need)
	{
		if (Need <= 0) return;
		var Dr = new DriveInfo(Path.GetPathRoot(Home));
		if (Dr.AvailableFreeSpace < Need) throw new Exception(string.Format("Not enough disk space: {0:0.0} GB needed, {1:0.0} GB free.", Need / 1073741824.0, Dr.AvailableFreeSpace / 1073741824.0));
	}

	void Log(string T)
	{
		lock (Args) try { File.AppendAllText(Path.Combine(Home, "launcher_log.txt"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + T + Environment.NewLine); } catch { }
	}
}
