// Graphics options of the Be Good launcher.
// Reads and writes the game's own settings file, the same keys the game uses:
//   %LOCALAPPDATA%\BeGood\Saved\Config\Windows\GameUserSettings.ini
// Auto-detect starts the game with -BGAutoDetect: it runs Unreal's hardware benchmark without a window, saves and quits.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
#if !LINUX_LAUNCHER
using System.Windows.Forms;
#endif

/** A small editor for Unreal's ini file that keeps every line it does not change. */
class IniFile
{
	readonly string PathName;
	readonly List<string> Lines = new List<string>();
	public IniFile(string P)
	{
		PathName = P;
		if (File.Exists(P)) Lines.AddRange(File.ReadAllLines(P));
	}

	int SectionStart(string Sec)
	{
		for (int i = 0; i < Lines.Count; ++i) if (Lines[i].Trim() == "[" + Sec + "]") return i;
		return -1;
	}

	int Find(string Sec, string Key, out int Insert)
	{
		Insert = -1;
		int S = SectionStart(Sec);
		if (S < 0) return -1;
		int i = S + 1;
		for (; i < Lines.Count && !Lines[i].TrimStart().StartsWith("["); ++i)
		{
			string L = Lines[i]; int E = L.IndexOf('=');
			if (E > 0 && L.Substring(0, E).Trim().Equals(Key, StringComparison.OrdinalIgnoreCase)) return i;
		}
		Insert = i;
		while (Insert > S + 1 && Lines[Insert - 1].Trim() == "") --Insert;      // before the blank line that ends the section
		return -1;
	}

	public string Get(string Sec, string Key)
	{
		int Ins; int I = Find(Sec, Key, out Ins);
		return I < 0 ? null : Lines[I].Substring(Lines[I].IndexOf('=') + 1).Trim();
	}

	public int GetInt(string Sec, string Key, int Def)
	{
		string V = Get(Sec, Key); double D;
		return V != null && double.TryParse(V, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out D) ? (int)Math.Round(D) : Def;
	}

	public bool GetBool(string Sec, string Key, bool Def)
	{
		string V = Get(Sec, Key);
		return V == null ? Def : V.Equals("True", StringComparison.OrdinalIgnoreCase) || V == "1";
	}

	public void Set(string Sec, string Key, string Value)
	{
		int Ins; int I = Find(Sec, Key, out Ins);
		if (I >= 0) { Lines[I] = Key + "=" + Value; return; }
		if (Ins < 0)
		{
			if (Lines.Count > 0 && Lines[Lines.Count - 1].Trim() != "") Lines.Add("");
			Lines.Add("[" + Sec + "]");
			Lines.Add(Key + "=" + Value);
			return;
		}
		Lines.Insert(Ins, Key + "=" + Value);
	}

	public void Save()
	{
		Directory.CreateDirectory(Path.GetDirectoryName(PathName));
		File.WriteAllLines(PathName, Lines.ToArray(), new UTF8Encoding(false));
	}
}

/** The game's graphics settings. */
class GameSettings
{
#if LINUX_LAUNCHER
	/** Where the shipped game keeps saves and settings on Linux. */
	public static string SavedDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "Epic", "BeGood", "Saved"); } }
	public static string IniPath
	{
		get { string T = Environment.GetEnvironmentVariable("BEGOOD_TEST_INI"); return !string.IsNullOrEmpty(T) ? T : Path.Combine(SavedDir, "Config", "Linux", "GameUserSettings.ini"); }      // the variable: tests only
	}
#else
	public static string IniPath
	{
		get { string T = Environment.GetEnvironmentVariable("BEGOOD_TEST_INI"); return !string.IsNullOrEmpty(T) ? T : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BeGood", "Saved", "Config", "Windows", "GameUserSettings.ini"); }      // the variable: tests only
	}
#endif

#if LINUX_LAUNCHER
	/** Set by the window: the size of the screen. */
	public static Size ScreenSize = new Size(1920, 1080);
#else
	/** The screen's real pixels, also when Windows shows everything enlarged. */
	static Size ScreenSize
	{
		get
		{
			var M = new DEVMODE(); M.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
			return EnumDisplaySettings(null, -1, ref M) && M.dmPelsWidth > 0 ? new Size(M.dmPelsWidth, M.dmPelsHeight) : Screen.PrimaryScreen.Bounds.Size;
		}
	}
	static void SetResolution(IniFile I, Size S)
	{
		foreach (string K in new[] { "ResolutionSizeX", "LastUserConfirmedResolutionSizeX", "DesiredScreenWidth", "LastUserConfirmedDesiredScreenWidth" }) I.Set(GUS, K, S.Width.ToString());
		foreach (string K in new[] { "ResolutionSizeY", "LastUserConfirmedResolutionSizeY", "DesiredScreenHeight", "LastUserConfirmedDesiredScreenHeight" }) I.Set(GUS, K, S.Height.ToString());
	}
#endif

	const string GUS = "/Script/Engine.GameUserSettings", SG = "ScalabilityGroups", LAUNCH = "/Script/BeGood.Launcher";
	public IniFile Ini;
	public GameSettings() { Reload(); }
	public void Reload() { Ini = new IniFile(IniPath); }
	public void Save() { Ini.Save(); }

	public bool Detected { get { return Ini.GetBool(LAUNCH, "bAutoDetected", false); } }

	public class Row
	{
		public string Section, Name, Tip;
		public Func<string> Value;
		public Action<int> Step;
#if LINUX_LAUNCHER
		public Avalonia.Controls.TextBlock ValueLabel;
#else
		public Label ValueLabel;
#endif
	}
	public readonly List<Row> Rows = new List<Row>();

	static readonly string[] Quality = { "Low", "Medium", "High", "Epic", "Cinematic" };
	static readonly string[] GroupKeys = { "sg.ViewDistanceQuality", "sg.AntiAliasingQuality", "sg.ShadowQuality", "sg.GlobalIlluminationQuality", "sg.ReflectionQuality", "sg.PostProcessQuality", "sg.TextureQuality", "sg.EffectsQuality", "sg.FoliageQuality", "sg.ShadingQuality" };
	static readonly string[] GroupNames = { "View distance", "Anti-aliasing", "Shadows", "Global illumination", "Reflections", "Post-processing", "Textures", "Effects", "Foliage", "Shading" };
	static readonly string[] GroupTips = {
		"How far away objects keep their detail.", "Smooths jagged edges .", "Shadow sharpness and distance. One of the most demanding settings.",
		"Bounced light quality (Lumen at High and above).", "Reflections in glass and polished floors.", "Bloom, depth of field, motion blur and other screen effects.",
		"Texture resolution. Lower this if your graphics card has little memory.", "Particles, dust and broken pieces.", "Density of small plants.", "Material and lighting detail on surfaces." };
	static readonly int[] FrameLimits = { 30, 60, 75, 90, 120, 144, 165, 240, 0 };

	static readonly int[] Scales = { 0, 50, 58, 67, 75, 87, 100 };

	static int Wrap(int V, int N) { return ((V % N) + N) % N; }
	static int Clamp(int V, int Lo, int Hi) { return Math.Max(Lo, Math.Min(Hi, V)); }
	static string Inv(double D) { return D.ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture); }

	int Group(int I) { return Clamp(Ini.GetInt(SG, GroupKeys[I], 3), 0, 4); }

	public int Overall
	{
		get { int L = Group(0); for (int i = 1; i < GroupKeys.Length; ++i) if (Group(i) != L) return -1; return L; }
	}

	void SetOverall(int L)
	{
		foreach (string K in GroupKeys) Ini.Set(SG, K, L.ToString());
		Ini.Set(SG, "sg.LandscapeQuality", L.ToString());
		Ini.Set(SG, "sg.ResolutionQuality", Inv(new[] { 58, 67, 75, 100, 100 }[L]));
	}

	public static List<Size> Resolutions()
	{
		var All = new List<Size>();
#if LINUX_LAUNCHER
		foreach (var S in new[] { new Size(1024, 768), new Size(1280, 720), new Size(1280, 800), new Size(1366, 768), new Size(1600, 900), new Size(1680, 1050), new Size(1920, 1080), new Size(1920, 1200), new Size(2560, 1080), new Size(2560, 1440), new Size(3440, 1440), new Size(3840, 2160) })
			if (S.Width <= ScreenSize.Width && S.Height <= ScreenSize.Height) All.Add(S);
		if (!All.Contains(ScreenSize)) All.Add(ScreenSize);
#else
		var M = new DEVMODE(); M.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
		for (int i = 0; EnumDisplaySettings(null, i, ref M); ++i)
		{
			var S = new Size(M.dmPelsWidth, M.dmPelsHeight);
			if (S.Width >= 1024 && S.Height >= 720 && !All.Contains(S)) All.Add(S);
		}
#endif
		All.Sort(delegate (Size A, Size B) { return (A.Width * A.Height).CompareTo(B.Width * B.Height); });
		if (All.Count == 0) All.Add(ScreenSize);
		return All;
	}

	public GameSettings Build()
	{
		Rows.Clear();
		string Sec = "DISPLAY";
		Add(Sec, "Display mode", "Windowed, borderless (fills the screen, quick to alt-tab) or exclusive fullscreen.",
			delegate { int M = Ini.GetInt(GUS, "FullscreenMode", 1); return M == 0 ? "Fullscreen" : M == 1 ? "Borderless" : "Windowed"; },
			delegate (int D)
			{
				int[] Order = { 2, 1, 0 };      // Windowed, Borderless, Fullscreen
				int Cur = Array.IndexOf(Order, Ini.GetInt(GUS, "FullscreenMode", 1)); if (Cur < 0) Cur = 1;
				string V = Order[Wrap(Cur + D, 3)].ToString();
				Ini.Set(GUS, "FullscreenMode", V); Ini.Set(GUS, "LastConfirmedFullscreenMode", V); Ini.Set(GUS, "PreferredFullscreenMode", V);
			});
		Add(Sec, "Resolution", "Screen resolution (borderless always uses the whole screen).",
			delegate { return Ini.GetInt(GUS, "ResolutionSizeX", ScreenSize.Width) + " x " + Ini.GetInt(GUS, "ResolutionSizeY", ScreenSize.Height); },
			delegate (int D)
			{
				var All = Resolutions();
				int W = Ini.GetInt(GUS, "ResolutionSizeX", ScreenSize.Width), H = Ini.GetInt(GUS, "ResolutionSizeY", ScreenSize.Height);
				int I = 0;
				for (int k = 0; k < All.Count; ++k) if (All[k].Width * All[k].Height <= W * H) I = k;
				bool Exact = All[I].Width == W && All[I].Height == H;
				I = Clamp(D > 0 ? I + 1 : (Exact ? I - 1 : I), 0, All.Count - 1);
				SetResolution(Ini, All[I]);
			});
		Add(Sec, "V-Sync", "Syncs frames to the monitor to stop tearing.",
			delegate { return Ini.GetBool(GUS, "bUseVSync", false) ? "On" : "Off"; },
			delegate (int D) { Ini.Set(GUS, "bUseVSync", Ini.GetBool(GUS, "bUseVSync", false) ? "False" : "True"); });
		Add(Sec, "Frame limit", "Caps the frame rate to save power and heat.",
			delegate { int F = Ini.GetInt(GUS, "FrameRateLimit", 0); return F <= 0 ? "Unlimited" : F + " FPS"; },
			delegate (int D)
			{
				int Cur = Array.IndexOf(FrameLimits, Ini.GetInt(GUS, "FrameRateLimit", 0)); if (Cur < 0) Cur = FrameLimits.Length - 1;
				Ini.Set(GUS, "FrameRateLimit", Inv(FrameLimits[Clamp(Cur + D, 0, FrameLimits.Length - 1)]));
			});

		Sec = "QUALITY";
		Add(Sec, "Overall quality", "Sets every quality group below at once, plus the render scale. Changing any group makes this Custom.",
			delegate { int L = Overall; return L < 0 ? "Custom" : Quality[L]; },
			delegate (int D) { int L = Overall; SetOverall(L < 0 ? (D > 0 ? 0 : 4) : Clamp(L + D, 0, 4)); });
		for (int g = 0; g < GroupKeys.Length; ++g)
		{
			int G = g;
			Add(Sec, GroupNames[G], GroupTips[G], delegate { return Quality[Group(G)]; }, delegate (int D) { Ini.Set(SG, GroupKeys[G], Clamp(Group(G) + D, 0, 4).ToString()); });
		}
		Add(Sec, "Render scale", "Lower values draw fewer pixels and rebuild a sharp picture from them: faster, a little softer.",
			delegate { int V = Ini.GetInt(SG, "sg.ResolutionQuality", 0); return V <= 0 ? "Auto" : V + "%"; },
			delegate (int D)
			{
				int V = Ini.GetInt(SG, "sg.ResolutionQuality", 0), I = 0;
				for (int k = 0; k < Scales.Length; ++k) if (Scales[k] <= V) I = k;
				Ini.Set(SG, "sg.ResolutionQuality", Inv(Scales[Clamp(I + D, 0, Scales.Length - 1)]));
			});
		return this;
	}

	void Add(string Sec, string Name, string Tip, Func<string> Value, Action<int> Step)
	{
		Rows.Add(new Row { Section = Sec, Name = Name, Tip = Tip, Value = Value, Step = Step });
	}

	public string Summary()
	{
		int L = Overall;
		return (L < 0 ? "Custom" : Quality[L]) + " quality, " + Rows[1].Value() + ", " + Rows[0].Value().ToLowerInvariant();
	}

	/** Runs the game's own PC test (no window). True when it saved settings. */
	public static bool AutoDetect(string GameExe, string GameDir, Action<string> Log)
	{
		try
		{
			var Ini = new IniFile(IniPath);
			Ini.Set(LAUNCH, "bAutoDetected", "False");
			Ini.Save();
			var P = Process.Start(new ProcessStartInfo(GameExe, "-BGAutoDetect -RenderOffscreen -nosound -nosplash") { WorkingDirectory = GameDir, UseShellExecute = false, CreateNoWindow = true });
			if (!P.WaitForExit(240000)) { Log("auto-detect: no answer after 4 minutes"); try { P.Kill(); } catch { } }
			// the game's exe starts the real one (Binaries\Win64): wait for that too
			for (int i = 0; i < 240; ++i)
			{
#if LINUX_LAUNCHER
				if (Process.GetProcessesByName("BeGood-Linux-Shipping").Length == 0) break;
#else
				if (Process.GetProcessesByName("BeGood-Win64-Shipping").Length == 0) break;
#endif
				System.Threading.Thread.Sleep(1000);
			}
			// the test ran without a window, so the size it saved is not the screen's
			var After = new IniFile(IniPath);
			bool Ok = After.GetBool(LAUNCH, "bAutoDetected", false);
			if (Ok) { SetResolution(After, ScreenSize); After.Save(); }
			Log("auto-detect: " + (Ok ? "done" : "no result"));
			return Ok;
		}
		catch (Exception E) { Log("auto-detect: " + E.Message); return false; }
	}

#if !LINUX_LAUNCHER
	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	struct DEVMODE
	{
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
		public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
		public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
		public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
		public short dmLogPixels;
		public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency, dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
	}
	[DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string Device, int Mode, ref DEVMODE Dm);
#endif
}

#if !LINUX_LAUNCHER

/** The Options window: every setting as "name   < value >". Changes are saved at once. */
class OptionsForm : Form
{
	readonly GameSettings S;
	readonly Func<bool> RunDetect;
	public bool bVerify;      // closed with "Verify game files": the launcher does it
	readonly Label Note = new Label();
	readonly ToolTip Tips = new ToolTip();
	static readonly Color Gold = Color.FromArgb(236, 212, 180), Dark = Color.FromArgb(16, 13, 10), Panel = Color.FromArgb(32, 26, 19), Light = Color.FromArgb(225, 215, 195);

	public OptionsForm(GameSettings Settings, Func<bool> Detect)
	{
		S = Settings; RunDetect = Detect;
		Text = "Be Good - Options"; BackColor = Dark; ForeColor = Light;
		FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
		ClientSize = new Size(700, 640); StartPosition = FormStartPosition.CenterParent; Font = new Font("Segoe UI", 10f);
		try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
		Tips.AutoPopDelay = 15000;

		var Head = new Label { Text = "GRAPHICS", ForeColor = Gold, Font = new Font("Segoe UI Semibold", 18f), Bounds = new Rectangle(24, 12, 400, 36) };
		var List = new Panel { Bounds = new Rectangle(14, 54, 672, 492), AutoScroll = true, BackColor = Dark };
		int Y = 4; string Sec = null;
		foreach (var R in S.Rows)
		{
			if (R.Section != Sec)
			{
				Sec = R.Section;
				List.Controls.Add(new Label { Text = Sec, ForeColor = Gold, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), Bounds = new Rectangle(10, Y + (Y > 4 ? 10 : 0), 400, 22) });
				Y += Y > 4 ? 34 : 24;
				List.Controls.Add(new Label { BackColor = Color.FromArgb(110, 90, 55), Bounds = new Rectangle(10, Y - 2, 620, 1) });
			}
			var N = new Label { Text = R.Name, Bounds = new Rectangle(14, Y + 4, 290, 24), ForeColor = Light };
			var L = Arrow("<", 330, Y); var Rt = Arrow(">", 590, Y);
			R.ValueLabel = new Label { Bounds = new Rectangle(368, Y + 1, 218, 28), TextAlign = ContentAlignment.MiddleCenter, BackColor = Panel, ForeColor = Light, BorderStyle = BorderStyle.FixedSingle };
			var Row = R;
			L.Click += delegate { Change(Row, -1); }; Rt.Click += delegate { Change(Row, 1); };
			foreach (Control C in new Control[] { N, L, R.ValueLabel, Rt }) { Tips.SetToolTip(C, R.Tip); List.Controls.Add(C); }
			Y += 34;
		}
		List.Controls.Add(new Label { Bounds = new Rectangle(0, Y, 10, 8) });

		Note.Bounds = new Rectangle(24, 550, 650, 36); Note.ForeColor = Light; Note.Font = new Font("Segoe UI", 9f, FontStyle.Italic);
		Note.Text = "Changes are saved at once and used the next time the game starts. Hover over a setting for what it does.";
		var Auto = Big("Auto-detect", 24); Auto.Click += delegate { DoDetect(); };
		Auto.Width = 136;
		var Verify = Big("Verify game files", 172); Verify.Click += delegate { bVerify = true; Close(); };
		Tips.SetToolTip(Verify, "Checks every file of the game and downloads again only what is damaged or missing. Saves and settings are not touched.");
		var Done = Big("Done", 536); Done.Width = 140; Done.Click += delegate { Close(); };
		Tips.SetToolTip(Auto, "Tests this PC (about one to two minutes, no window) and picks the best settings for it.");
		Controls.AddRange(new Control[] { Head, List, Note, Auto, Verify, Done });
		Refresh();
	}

	Button Arrow(string T, int X, int Y)
	{
		var B = new Button { Text = T, Bounds = new Rectangle(X, Y, 34, 30), FlatStyle = FlatStyle.Flat, BackColor = Panel, ForeColor = Gold, Font = new Font("Segoe UI", 10f, FontStyle.Bold), TabStop = false };
		B.FlatAppearance.BorderColor = Color.FromArgb(120, 95, 55);
		return B;
	}

	Button Big(string T, int X)
	{
		var B = new Button { Text = T, Bounds = new Rectangle(X, 592, 176, 38), FlatStyle = FlatStyle.Flat, BackColor = Panel, ForeColor = Gold, Font = new Font("Segoe UI", 10.5f, FontStyle.Bold) };
		B.FlatAppearance.BorderColor = Gold;
		return B;
	}

	void Change(GameSettings.Row R, int D)
	{
		R.Step(D); S.Save(); Refresh();
	}

	public new void Refresh()
	{
		foreach (var R in S.Rows) if (R.ValueLabel != null) R.ValueLabel.Text = R.Value();
	}

	void DoDetect()
	{
		Note.Text = "Testing your PC... this takes about one to two minutes.";
		UseWaitCursor = true; Enabled = false;
		bool Ok = false;
		var T = new System.Threading.Thread(delegate () { Ok = RunDetect(); }); T.IsBackground = true; T.Start();
		while (T.IsAlive) { Application.DoEvents(); System.Threading.Thread.Sleep(40); }
		Enabled = true; UseWaitCursor = false;
		S.Reload(); Refresh();
		Note.Text = Ok ? "Done: settings picked for your PC (" + S.Summary() + "). You can still change anything." : "The test did not finish. Your settings were not changed.";
	}
}
#endif
