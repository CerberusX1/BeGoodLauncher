// Publish side of small updates (called by publish_game.ps1):
//   MakeDelta.exe <game folder> <lists folder> <pack output folder> <version> [largest pack in MB, default 1900] [linux]
//   "linux": the Linux build of that version, cut after the Windows one: list manifest_linux.txt, packs pack_<version>_linux_<n>.bin;
//   pieces that Windows (this version or an older one) stores already are shared.
// Cuts every file of the packed game into pieces (DeltaCore.cs). Pieces that an older version's list (<lists>/<version>/manifest.txt)
// already stores somewhere are only pointed at; new ones go into pack_<version>_<n>.bin (GitHub release files must stay under 2 GiB).
// Then writes <lists>/<version>/manifest.txt.
// "MakeDelta.exe --compare <folder A> <folder B>" only reports how much of B could be reused from A (no files written).
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;

static class MakeDelta
{
	static int Main(string[] A)
	{
		try
		{
			if (A.Length == 3 && A[0] == "--compare") return Compare(A[1], A[2]);
			if (A.Length < 4) { Console.WriteLine("MakeDelta.exe <game folder> <lists folder> <pack output folder> <version> [largest pack in MB]"); return 1; }
			return Publish(Path.GetFullPath(A[0]).TrimEnd('\\'), Path.GetFullPath(A[1]), Path.GetFullPath(A[2]), A[3], (A.Length > 4 ? long.Parse(A[4]) : 1900) << 20, A.Length > 5 && A[5] == "linux");
		}
		catch (Exception E) { Console.WriteLine("ERROR " + E); return 2; }
	}

	/** Everything players get. Not the .pdb (names for crash reports: kept in Builds, the report's "file + number" is looked up there),
	 *  not Unreal's own lists, and never anything a test run left behind. */
	static List<string> GameFiles(string Root)
	{
		var L = Directory.GetFiles(Root, "*", SearchOption.AllDirectories).Select(F => F.Substring(Root.Length + 1).Replace('\\', '/'))
			.Where(F => !F.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase) && !F.EndsWith(".debug") && !F.EndsWith(".sym") && !F.EndsWith(".log", StringComparison.OrdinalIgnoreCase) && !(F.StartsWith("Manifest_") && F.EndsWith(".txt"))
				&& F.IndexOf("/Saved/", StringComparison.OrdinalIgnoreCase) < 0 && !F.StartsWith("launcher_")).ToList();
		L.Sort(StringComparer.Ordinal);
		return L;
	}

	static int Publish(string Root, string Lists, string Out, string Ver, long MaxPack, bool bLinux)
	{
		Directory.CreateDirectory(Out);
		string Stem = "pack_" + Ver + (bLinux ? "_linux_" : "_"), ListName = bLinux ? "manifest_linux.txt" : "manifest.txt";
		foreach (string Old in Directory.GetFiles(Out, Stem + "*")) File.Delete(Old);      // Windows is cut first: its packs go, then the Linux ones that point into them
		// what older versions already store
		var Known = new Dictionary<string, Manifest.Piece>(); var PackSize = new Dictionary<string, long>();
		if (Directory.Exists(Lists)) foreach (string D in Directory.GetDirectories(Lists).OrderBy(X => X, StringComparer.Ordinal))
		foreach (string ListFile in new[] { "manifest.txt", "manifest_linux.txt" })
		{
			string F = Path.Combine(D, ListFile);
			if (Path.GetFileName(D) == Ver && !(bLinux && ListFile == "manifest.txt") || !File.Exists(F)) continue;
			var Old = Manifest.Parse(File.ReadAllText(F));
			foreach (var K in Old.Packs) PackSize[K.Name] = K.Size;
			foreach (var E in Old.Files) foreach (var P in E.Pieces) if (!Known.ContainsKey(P.Id)) Known[P.Id] = P;
			Console.WriteLine("  knows " + Old.Version + (ListFile == "manifest.txt" ? "" : " Linux"));
		}
		var M = new Manifest { Version = Ver };
		long Total = 0, New = 0, Stored = 0; int Pieces = 0, NewPieces = 0, PackNo = 0;
		FileStream Pack = null; string PackName = "";
		foreach (string Rel in GameFiles(Root))
		{
			var E = new Manifest.Entry { Path = Rel, Size = new FileInfo(Path.Combine(Root, Rel)).Length };
			using (var Whole = Delta.NewSha())
			using (var F = new FileStream(Path.Combine(Root, Rel), FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
			{
				// pieces are hashed and deflated on all cores, a batch at a time, and written in their order
				var Batch = new List<byte[]>(); long BatchSize = 0;
				Action Flush = delegate
				{
					var Ids = new string[Batch.Count]; var Packed = new byte[Batch.Count][];
					Parallel.For(0, Batch.Count, i =>
					{
						using (var H = Delta.NewSha()) Ids[i] = Delta.Id(H, Batch[i], 0, Batch[i].Length);
						if (Known.ContainsKey(Ids[i])) return;      // only read in here
						using (var Ms = new MemoryStream()) { using (var D = new DeflateStream(Ms, CompressionLevel.Optimal, true)) D.Write(Batch[i], 0, Batch[i].Length); Packed[i] = Ms.ToArray(); }
					});
					for (int i = 0; i < Batch.Count; ++i)
					{
						byte[] B = Batch[i]; Manifest.Piece P;
						if (!Known.TryGetValue(Ids[i], out P))
						{
							bool Zipped = Packed[i].Length < B.Length * 0.95;
							byte[] Data = Zipped ? Packed[i] : B;
							if (Pack == null || Pack.Position + Data.Length > MaxPack)
							{
								if (Pack != null) Pack.Dispose();
								string N = Stem + (++PackNo) + ".bin";
								PackName = "v" + Ver + "/" + N;
								Pack = new FileStream(Path.Combine(Out, N), FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 20);
							}
							P = new Manifest.Piece { Id = Ids[i], Len = B.Length, Stored = Data.Length, Zipped = Zipped, Pack = PackName, Off = Pack.Position };
							Pack.Write(Data, 0, Data.Length);
							PackSize[PackName] = Pack.Position;
							Known[P.Id] = P;
							New += B.Length; ++NewPieces; Stored += Data.Length;
						}
						E.Pieces.Add(P);
						Total += B.Length; ++Pieces;
					}
					Batch.Clear(); BatchSize = 0;
				};
				Delta.Split(F, (B, Off, Len, Pos) =>
				{
					Whole.TransformBlock(B, Off, Len, null, 0);
					var Copy = new byte[Len]; Buffer.BlockCopy(B, Off, Copy, 0, Len);
					Batch.Add(Copy); BatchSize += Len;
					if (BatchSize > 96 << 20) Flush();
				}, null);
				Flush();
				Whole.TransformFinalBlock(new byte[0], 0, 0);
				E.Hash = Delta.Hex(Whole.Hash);
			}
			M.Files.Add(E);
			Console.WriteLine("  " + Rel + "  " + E.Pieces.Count + " pieces");
		}
		if (Pack != null) Pack.Dispose();
		string Exe = bLinux ? "BeGood.sh" : "BeGood.exe";
		if (!M.Files.Any(F => F.Path == Exe)) throw new Exception("no " + Exe + " in " + Root);
		foreach (string K in M.Files.SelectMany(F => F.Pieces).Select(P => P.Pack).Distinct()) M.Packs.Add(new Manifest.Pack { Name = K, Size = PackSize[K] });
		string Text = M.Write();
		Manifest.Parse(Text);
		Directory.CreateDirectory(Path.Combine(Lists, Ver));
		File.WriteAllText(Path.Combine(Lists, Ver, ListName), Text);
		Console.WriteLine(string.Format("RESULT {0} files, {1} pieces, {2:0.00} GB; new: {3} pieces, {4:0.000} GB, {5:0.000} GB to upload in {6} pack(s)",
			M.Files.Count, Pieces, Total / 1073741824.0, NewPieces, New / 1073741824.0, Stored / 1073741824.0, PackNo));
		return 0;
	}

	static int Compare(string RootA, string RootB)
	{
		RootA = Path.GetFullPath(RootA); RootB = Path.GetFullPath(RootB);
		var Have = new HashSet<string>();
		using (var H = Delta.NewSha())
		{
			foreach (string Rel in GameFiles(RootA))
				using (var F = File.OpenRead(Path.Combine(RootA, Rel))) Delta.Split(F, (B, O, L, P) => Have.Add(Delta.Id(H, B, O, L)), null);
			long Total = 0, Need = 0; int N = 0, NN = 0;
			foreach (string Rel in GameFiles(RootB))
			{
				long FT = 0, FN = 0;
				using (var F = File.OpenRead(Path.Combine(RootB, Rel)))
					Delta.Split(F, (B, O, L, P) => { ++N; Total += L; FT += L; if (!Have.Contains(Delta.Id(H, B, O, L))) { ++NN; Need += L; FN += L; } }, null);
				if (FN > 0) Console.WriteLine(string.Format("  {0}: {1:0.0} of {2:0.0} MB new", Rel, FN / 1048576.0, FT / 1048576.0));
			}
			Console.WriteLine(string.Format("RESULT {0} pieces, {1:0.00} GB; to download {2} pieces, {3:0.000} GB ({4:0.0}%)", N, Total / 1073741824.0, NN, Need / 1073741824.0, 100.0 * Need / Math.Max(1, Total)));
		}
		return 0;
	}
}
