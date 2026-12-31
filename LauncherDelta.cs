// Launcher side of small updates: brings the game folder to the file list (manifest) of a version.
// Files that already match are kept; a changed file is rebuilt from the pieces the old copy still has plus downloaded ones.
// Also "Verify game files" (Options): every file is read, checked against the list and repaired.
// Shared with the Linux launcher (Tools/LinuxLauncher, built with LINUX_LAUNCHER).
// The pieces lie in a few big pack files (GitHub release files); only the needed parts of them are requested.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Threading;

partial class LauncherForm
{
	string StatePath { get { return Path.Combine(GameDir, "launcher_files.txt"); } }       // size, time, hash of every checked file
	string ListPath { get { return Path.Combine(GameDir, "launcher_manifest.txt"); } }      // the list of the installed version
	string VersionPath { get { return Path.Combine(GameDir, "launcher_version.txt"); } }
	string PieceDir { get { return Path.Combine(Home, "_pieces"); } }                       // downloaded pieces until their file is built
	const string NewExt = ".bgnew";                                                        // a rebuilt file waiting next to the old one
	long Downloaded;                                                                        // bytes of the last update, for the texts

	class FileState { public long Size; public long Time; public string Hash; }

	Dictionary<string, FileState> LoadState()
	{
		var D = new Dictionary<string, FileState>(StringComparer.OrdinalIgnoreCase);
		if (!File.Exists(StatePath)) return D;
		foreach (string L in File.ReadAllLines(StatePath))
		{
			string[] P = L.Split('\t'); long Size, Time;
			if (P.Length == 4 && long.TryParse(P[0], out Size) && long.TryParse(P[1], out Time)) D[P[3]] = new FileState { Size = Size, Time = Time, Hash = P[2] };
		}
		return D;
	}

	void SaveState(Dictionary<string, FileState> D)
	{
		File.WriteAllLines(StatePath, D.Select(K => K.Value.Size + "\t" + K.Value.Time + "\t" + K.Value.Hash + "\t" + K.Key).ToArray());
	}

	string Local(string Rel) { return Path.Combine(GameDir, Rel.Replace('/', Path.DirectorySeparatorChar)); }

	/** The list saved with the installed game, or null. */
	Manifest SavedList(out string Text)
	{
		Text = "";
		try { if (File.Exists(ListPath)) { Text = File.ReadAllText(ListPath); return Manifest.Parse(Text); } } catch (Exception E) { Log("saved list: " + E.Message); }
		return null;
	}

	/** Files in the game folder that are not part of this version and may go: rebuilt files of an interrupted update, files an older version
	 *  brought, everything else of a game installed without a list (the old zip way), and stray game data. A player's own files stay. */
	List<string> OldFiles(Manifest M, Manifest Before)
	{
		var Wanted = new HashSet<string>(M.Files.Select(F => F.Path), StringComparer.OrdinalIgnoreCase);
		var Known = Before == null ? null : new HashSet<string>(Before.Files.Select(F => F.Path), StringComparer.OrdinalIgnoreCase);
		return Directory.GetFiles(GameDir, "*", SearchOption.AllDirectories).Select(F => F.Substring(GameDir.Length + 1).Replace('\\', '/')).Where(R =>
		{
			if (R.EndsWith(NewExt, StringComparison.OrdinalIgnoreCase)) return true;
			if (Wanted.Contains(R) || R.StartsWith("launcher_", StringComparison.OrdinalIgnoreCase) || R.StartsWith("BeGood/Saved/", StringComparison.OrdinalIgnoreCase)) return false;
			return Known == null || Known.Contains(R) || R.StartsWith("BeGood/Content/Paks/", StringComparison.OrdinalIgnoreCase);
		}).ToList();
	}

	void Progress(string T, long Done, long Total)
	{
		int V = (int)Math.Max(0, Math.Min(1000, Done * 1000 / Math.Max(1, Total)));
#if LINUX_LAUNCHER
		Ui(delegate { Bar.IsIndeterminate = false; Bar.Value = V; Status.Text = T; });
#else
		Ui(delegate { Bar.Style = System.Windows.Forms.ProgressBarStyle.Continuous; Bar.Value = V; Status.Text = T; });
#endif
	}

	/** Brings the game to the file list of Version. Full: check every file by its content (Verify). Url null: no internet, only check.
	 *  Returns a short report for the player ("" when there was nothing to do). */
	string ApplyManifest(string Url, string Version, bool Full)
	{
		Downloaded = 0;
		string OldText, Text; Manifest Before = SavedList(out OldText), M = null;
		Text = OldText;
		if (Before != null && Before.Version == Version && !Full) M = Before;      // a version's list never changes
		else if (Url != null)
		{
			Say("Getting the list of game files...");
			try { Text = Fetch(Url); M = Manifest.Parse(Text); }
			catch (Exception E)
			{
				Log("file list: " + E.Message);
				if (Before == null || Before.Version != Version) throw new Exception("Could not get the list of game files (" + E.Message + ").");
				M = Before; Text = OldText;
			}
			if (M.Version != Version) throw new Exception("the list of game files is for another version (" + M.Version + ")");
		}
		else if (Before != null) M = Before;
		else throw new Exception("Checking the game files needs the internet this time.");
		Directory.CreateDirectory(GameDir);
		var State = LoadState();

		// 1. which files are not right
		var Bad = new List<Manifest.Entry>();
		long CheckTotal = M.Files.Sum(F => F.Size), CheckDone = 0;
		var Clock = Stopwatch.StartNew();
		foreach (var E in M.Files)
		{
			var Fi = new FileInfo(Local(E.Path));
			FileState S; bool Ok = false;
			if (Fi.Exists && Fi.Length == E.Size)
			{
				if (!Full && State.TryGetValue(E.Path, out S) && S.Size == Fi.Length && S.Time == Fi.LastWriteTimeUtc.Ticks) Ok = S.Hash == E.Hash;
				else
				{
					long Base = CheckDone;
					string H = Delta.FileHash(Fi.FullName, D =>
					{
						if (bClosing) throw new Exception("closed");
						if (Clock.ElapsedMilliseconds < 250) return;
						Clock.Restart();
						Progress("Checking the game files... " + (Base + D) * 100 / Math.Max(1, CheckTotal) + "%", Base + D, CheckTotal);
					});
					State[E.Path] = new FileState { Size = Fi.Length, Time = Fi.LastWriteTimeUtc.Ticks, Hash = H };
					Ok = H == E.Hash;
				}
			}
			if (!Ok) Bad.Add(E);
			CheckDone += E.Size;
		}
		SaveState(State);
		var Extra = OldFiles(M, Before);
		Log((Full ? "verify " : "check ") + M.Version + ": " + Bad.Count + " of " + M.Files.Count + " files to fix, " + Extra.Count + " old ones");
		foreach (var E in Bad) Log("  to fix: " + E.Path);
		if (Url == null && Bad.Count > 0) return "Damaged or missing game files: " + Bad.Count + ". Connect to the internet and verify again to repair them.";
		if (Bad.Count > 0)
		{
			NotRunning(Bad);

			// 2. which pieces are missing: the old copies still hold most of them
			var Have = new Dictionary<string, KeyValuePair<string, long>>();      // piece -> (file, position)
			using (var H = Delta.NewSha())
				foreach (string Rel in Bad.Select(E => E.Path).Concat(Extra.Where(R => !R.EndsWith(".pdb"))))
				{
					string P = Local(Rel);
					if (!File.Exists(P)) continue;
					long Size = new FileInfo(P).Length;
					using (var F = new FileStream(P, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
						Delta.Split(F, (B, O, L, Pos) =>
						{
							if (bClosing) throw new Exception("closed");
							string Id = Delta.Id(H, B, O, L);
							if (!Have.ContainsKey(Id)) Have[Id] = new KeyValuePair<string, long>(P, Pos);
							if (Clock.ElapsedMilliseconds > 250) { Clock.Restart(); Progress("Looking for what changed... " + Path.GetFileName(P), Pos, Size); }
						}, null);
				}
			Directory.CreateDirectory(PieceDir);
			var Need = new Dictionary<string, Manifest.Piece>();
			foreach (var E in Bad) foreach (var Pc in E.Pieces) if (!Have.ContainsKey(Pc.Id) && !File.Exists(Path.Combine(PieceDir, Pc.Id)) && !Need.ContainsKey(Pc.Id)) Need[Pc.Id] = Pc;
			CheckSpace(Need.Values.Sum(P => (long)P.Len) + Bad.Sum(E => E.Size) + (64L << 20));      // pieces, plus every new file next to its old copy until the end

			// 3. download the missing pieces
			if (Need.Count > 0) GetPieces(Need.Values.ToList());
			if (bClosing) return "";

			// 4. build each file from old and downloaded pieces and check it; the old copies stay until all are built
			BuildFiles(Bad, Have);
			if (bClosing) return "";
			Say("Putting the new files in place...");
			NotRunning(Bad);
			if (File.Exists(VersionPath)) File.Delete(VersionPath);      // half old, half new must not be played: the next start finishes it
			foreach (var E in Bad)
			{
				string P = Local(E.Path);
				Patient(delegate { if (File.Exists(P)) { File.SetAttributes(P, FileAttributes.Normal); File.Delete(P); } File.Move(P + NewExt, P); });
				var Fi = new FileInfo(P);
				State[E.Path] = new FileState { Size = Fi.Length, Time = Fi.LastWriteTimeUtc.Ticks, Hash = E.Hash };
			}
		}
		foreach (string R in Extra) { State.Remove(R); try { if (File.Exists(Local(R))) File.Delete(Local(R)); } catch (Exception X) { Log("old file " + R + ": " + X.Message); } }
		SaveState(State);
#if LINUX_LAUNCHER
		MakeRunnable(M);
#endif
		try { if (Directory.Exists(PieceDir)) Directory.Delete(PieceDir, true); } catch { }
		File.WriteAllText(ListPath, Text);
		File.WriteAllText(VersionPath, M.Version);
		if (Bad.Count > 0 || Before == null) Log("files now match " + M.Version + ", downloaded " + (Downloaded >> 10) + " KB");
		if (Bad.Count > 0) return "Repaired " + Bad.Count + (Bad.Count == 1 ? " game file" : " game files") + " (" + Mb(Downloaded) + " downloaded).";
		return Full ? "All " + M.Files.Count + " game files are fine." : "";
	}

	static string Mb(long B) { return B >= 1L << 30 ? (B / 1073741824.0).ToString("0.00") + " GB" : B >= 10L << 20 ? (B >> 20) + " MB" : (B / 1048576.0).ToString("0.0") + " MB"; }

	/** Files of a running game can't be replaced. */
	void NotRunning(List<Manifest.Entry> Files)
	{
		foreach (var E in Files)
		{
			string P = Local(E.Path);
			if (!File.Exists(P)) continue;
			try { Patient(delegate { File.SetAttributes(P, FileAttributes.Normal); using (new FileStream(P, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } }); }
			catch (Exception X) { Log("in use: " + E.Path + ": " + X.Message); throw new Exception("the game is still running (" + Path.GetFileName(P) + " is in use). Close it and press Try again."); }
		}
	}

	/** A virus scanner may hold a file for a moment: a few tries. */
	static void Patient(Action A)
	{
		for (int i = 0; ; ++i) try { A(); return; } catch (Exception E) { if (i >= 8 || !(E is IOException || E is UnauthorizedAccessException)) throw; Thread.Sleep(400); }
	}

	void BuildFiles(List<Manifest.Entry> Bad, Dictionary<string, KeyValuePair<string, long>> Have)
	{
		long Total = Bad.Sum(E => E.Size), Done = 0;
		var Clock = Stopwatch.StartNew();
		byte[] B = new byte[Delta.MaxSize];
		using (var H = Delta.NewSha())
			foreach (var E in Bad)
			{
				string P = Local(E.Path);
				Directory.CreateDirectory(Path.GetDirectoryName(P));
				var Open = new Dictionary<string, FileStream>();
				try
				{
					using (var Whole = Delta.NewSha())
					using (var Out = new FileStream(P + NewExt, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
					{
						foreach (var Pc in E.Pieces)
						{
							if (bClosing) return;
							KeyValuePair<string, long> Src;
							string Cached = Path.Combine(PieceDir, Pc.Id);
							bool bOld = Have.TryGetValue(Pc.Id, out Src);
							if (bOld)
							{
								FileStream In;
								if (!Open.TryGetValue(Src.Key, out In)) Open[Src.Key] = In = new FileStream(Src.Key, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
								In.Position = Src.Value; ReadAll(In, B, Pc.Len);
							}
							else using (var In = File.OpenRead(Cached)) if (In.Length == Pc.Len) ReadAll(In, B, Pc.Len);
							if (Delta.Id(H, B, 0, Pc.Len) != Pc.Id)
							{
								if (!bOld) File.Delete(Cached);      // so that Try again gets it anew
								throw new Exception("a piece of " + Path.GetFileName(P) + " was damaged on the disk. Press Try again.");
							}
							Out.Write(B, 0, Pc.Len); Whole.TransformBlock(B, 0, Pc.Len, null, 0);
							Done += Pc.Len;
							if (Clock.ElapsedMilliseconds > 250) { Clock.Restart(); Progress("Installing... " + Done * 100 / Math.Max(1, Total) + "%", Done, Total); }
						}
						Whole.TransformFinalBlock(B, 0, 0);
						if (Delta.Hex(Whole.Hash) != E.Hash) throw new Exception(Path.GetFileName(P) + " came out wrong. Press Try again.");
					}
				}
				finally { foreach (var F in Open.Values) F.Dispose(); }
			}
	}

	static void ReadAll(Stream S, byte[] B, int Len)
	{
		int Got = 0, N;
		while (Got < Len && (N = S.Read(B, Got, Len - Got)) > 0) Got += N;
		if (Got < Len) throw new IOException("the data ended early");
	}

	// ------------------------------------------------------------------ downloading

	readonly Dictionary<string, string> PackAt = new Dictionary<string, string>();      // pack -> where it really is right now

	/** GitHub answers a release file's address with a signed one that works for about an hour. Asked once per pack, not once per piece. */
	string PackAddress(string Pack, bool bAgain)
	{
		lock (PackAt)
		{
			string U;
			if (!bAgain && PackAt.TryGetValue(Pack, out U)) return U;
			var R = Request(PackUrl + Pack);
			R.AllowAutoRedirect = false; R.Method = "HEAD";
			using (var Rs = (HttpWebResponse)R.GetResponse())
			{
				int C = (int)Rs.StatusCode;
				U = C >= 300 && C < 400 ? new Uri(new Uri(PackUrl + Pack), Rs.Headers["Location"]).AbsoluteUri : PackUrl + Pack;
			}
			return PackAt[Pack] = U;
		}
	}

	/** Downloads pieces into PieceDir over a few connections; neighbouring pieces come in one request. Each piece is checked before it is kept. */
	void GetPieces(List<Manifest.Piece> Need)
	{
		const long MaxGap = 128 << 10, MaxJob = 24 << 20;      // skip small gaps rather than ask again; jobs stay small enough to share out
		ServicePointManager.DefaultConnectionLimit = 16;
		var Jobs = new List<List<Manifest.Piece>>();
		Manifest.Piece Last = null;
		foreach (var P in Need.OrderBy(X => X.Pack, StringComparer.Ordinal).ThenBy(X => X.Off))
		{
			if (Last == null || Last.Pack != P.Pack || P.Off - (Last.Off + Last.Stored) > MaxGap || P.Off + P.Stored - Jobs[Jobs.Count - 1][0].Off > MaxJob) Jobs.Add(new List<Manifest.Piece>());
			Jobs[Jobs.Count - 1].Add(P); Last = P;
		}
		long Total = Need.Sum(P => (long)P.Stored), Done = 0; int Next = -1; string Error = null;
		Log("download: " + Need.Count + " pieces in " + Jobs.Count + " requests, " + (Total >> 10) + " KB");
		ThreadStart Worker = delegate
		{
			byte[] Buf = new byte[Delta.MaxSize + 65536];
			using (var H = Delta.NewSha())
				while (Error == null && !bClosing)
				{
					int I = Interlocked.Increment(ref Next);
					if (I >= Jobs.Count) return;
					var J = Jobs[I]; int At = 0, Fails = 0;
					while (At < J.Count && Error == null && !bClosing)
					{
						int Begin = At;
						try
						{
							long From = J[At].Off, To = J[J.Count - 1].Off + J[J.Count - 1].Stored - 1;
							var R = Request(PackAddress(J[At].Pack, false));
							R.CookieContainer = null; R.AddRange(From, To);
							using (var Rs = (HttpWebResponse)R.GetResponse())
							using (var In = Rs.GetResponseStream())
							try
							{
								if (Rs.StatusCode != HttpStatusCode.PartialContent) throw new WebException("the server sent " + (int)Rs.StatusCode + " instead of a part");
								long Pos = From;
								for (; At < J.Count; ++At)
								{
									var P = J[At];
									while (Pos < P.Off) { int G = (int)Math.Min(Buf.Length, P.Off - Pos); ReadAll(In, Buf, G); Pos += G; }
									int Got = 0;
									while (Got < P.Stored)
									{
										if (bClosing || Error != null) { R.Abort(); return; }
										int N = In.Read(Buf, Got, Math.Min(65536, P.Stored - Got));
										if (N <= 0) throw new WebException("the connection ended early");
										Got += N; Interlocked.Add(ref Done, N);
									}
									Pos += P.Stored;
									try { Keep(H, P, Buf); } catch { Interlocked.Add(ref Done, -P.Stored); throw; }
								}
							}
							catch { R.Abort(); throw; }      // never wait for the rest
						}
						catch (Exception E)
						{
							if (bClosing) return;
							if (At > Begin) Fails = 0;      // it got further: not the same problem again
							Log("download " + J[Math.Min(At, J.Count - 1)].Pack + ": " + E.Message);
							if (++Fails > 7) { Error = E.Message; return; }
							var We = E as WebException;
							var Hr = We == null ? null : We.Response as HttpWebResponse;
							if (Fails > 1 || Hr == null || Hr.StatusCode != HttpStatusCode.Forbidden) Thread.Sleep(Math.Min(15000, 1000 * Fails * Fails));
							if (Hr != null) try { PackAddress(J[At].Pack, true); } catch (Exception X) { Log("address: " + X.Message); }      // the signed address ran out
						}
					}
				}
		};
		var Clock = Stopwatch.StartNew();
		var Threads = Enumerable.Range(0, Math.Min(6, Jobs.Count)).Select(i => new Thread(Worker) { IsBackground = true }).ToList();
		Threads.ForEach(T => T.Start());
		// speed over the last ten seconds or so: the time left follows the connection
		var Marks = new Queue<KeyValuePair<double, long>>();
		while (Threads.Any(T => T.IsAlive))
		{
			Thread.Sleep(250);
			long D = Math.Min(Total, Interlocked.Read(ref Done)); double Now = Clock.Elapsed.TotalSeconds;
			Marks.Enqueue(new KeyValuePair<double, long>(Now, D));
			while (Marks.Count > 40) Marks.Dequeue();
			var First = Marks.Peek();
			double Speed = Now > First.Key ? Math.Max(0, D - First.Value) / (Now - First.Key) : 0;
			string Left = Speed > 1000 ? string.Format(", about {0} min left", (int)Math.Ceiling((Total - D) / Speed / 60.0)) : "";
			Progress(string.Format("Downloading... {0} of {1} ({2:0.0} MB/s{3})", Mb(D), Mb(Total), Speed / 1048576.0, Left), D, Total);
		}
		if (bClosing) return;
		if (Error != null) throw new Exception("The download stopped (" + Error + "). Press Try again: what is downloaded is kept.");
		Downloaded += Total;
	}

	/** Unpacks one downloaded piece, checks it and puts it into PieceDir. */
	void Keep(System.Security.Cryptography.SHA256 H, Manifest.Piece P, byte[] Buf)
	{
		byte[] Data = Buf; int Len = P.Stored;
		if (P.Zipped) using (var D = new DeflateStream(new MemoryStream(Buf, 0, P.Stored), CompressionMode.Decompress)) using (var Ms = new MemoryStream(P.Len)) { D.CopyTo(Ms); Data = Ms.ToArray(); Len = Data.Length; }
		if (Len != P.Len || Delta.Id(H, Data, 0, Len) != P.Id) throw new IOException("a piece arrived damaged");
		string F = Path.Combine(PieceDir, P.Id);
		using (var O = new FileStream(F + ".part", FileMode.Create)) O.Write(Data, 0, Len);
		if (File.Exists(F)) File.Delete(F);
		File.Move(F + ".part", F);
	}
}
