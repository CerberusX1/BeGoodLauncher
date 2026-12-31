// Small updates for the Be Good launcher (2026-12-17): every game file is cut into pieces (about 1 MB) at points chosen by the
// content itself (content-defined chunking, FastCDC-style gear hash). A change inside a file only changes the pieces around it,
// even when everything after it moves, so an update downloads only the pieces a tester does not already have.
// Shared by the publish tool (MakeDelta.cs) and the launcher; both MUST cut the same way, so never change the numbers below
// without publishing a full new set.
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

static class Delta
{
	public const int MinSize = 256 * 1024, AvgSize = 1024 * 1024, MaxSize = 4 * 1024 * 1024;
	static readonly ulong[] Gear = MakeGear();

	static ulong[] MakeGear()
	{
		var G = new ulong[256];
		ulong X = 0x4152434144494155UL;      // fixed seed: the same table everywhere
		for (int i = 0; i < 256; ++i)
		{
			X += 0x9E3779B97F4A7C15UL;
			ulong Z = X; Z = (Z ^ (Z >> 30)) * 0xBF58476D1CE4E5B9UL; Z = (Z ^ (Z >> 27)) * 0x94D049BB133111EBUL;
			G[i] = Z ^ (Z >> 31);
		}
		return G;
	}

	/** Windows' own SHA256 (uses the processor's hash instructions; .NET's managed one is several times slower). */
#if LINUX_LAUNCHER
	public static SHA256 NewSha() { return SHA256.Create(); }      // OpenSSL
#else
	public static SHA256 NewSha() { return new SHA256Cng(); }
#endif

	/** Length of the next piece in Buf[Start, Start+Avail). */
	static int Cut(byte[] Buf, int Start, int Avail)
	{
		if (Avail <= MinSize) return Avail;
		int End = Math.Min(Avail, MaxSize), Mid = Math.Min(End, AvgSize);
		ulong H = 0;
		int i = MinSize;
		// before the average size a cut is harder (22 top bits zero), after it easier (18): sizes stay near 1 MB
		for (; i < Mid; ++i) { H = (H << 1) + Gear[Buf[Start + i]]; if ((H >> 42) == 0) return i + 1; }
		for (; i < End; ++i) { H = (H << 1) + Gear[Buf[Start + i]]; if ((H >> 46) == 0) return i + 1; }
		return End;
	}

	/** Cuts a stream into pieces: OnPiece(buffer, offset, length, position in the file). Progress gets the bytes read so far. */
	public static void Split(Stream S, Action<byte[], int, int, long> OnPiece, Action<long> Progress)
	{
		byte[] Buf = new byte[MaxSize * 2];
		int Start = 0, End = 0; long Pos = 0; bool Eof = false;
		while (true)
		{
			if (!Eof && End - Start < MaxSize)
			{
				if (Start > 0) { Buffer.BlockCopy(Buf, Start, Buf, 0, End - Start); End -= Start; Start = 0; }
				while (End < Buf.Length) { int N = S.Read(Buf, End, Buf.Length - End); if (N <= 0) { Eof = true; break; } End += N; }
			}
			int Avail = End - Start;
			if (Avail == 0) break;
			int Len = (Eof && Avail <= MaxSize) ? Math.Min(Avail, Cut(Buf, Start, Avail)) : Cut(Buf, Start, Avail);
			OnPiece(Buf, Start, Len, Pos);
			Start += Len; Pos += Len;
			if (Progress != null) Progress(Pos);
		}
	}

	public static string Id(SHA256 H, byte[] B, int Off, int Len)
	{
		byte[] D = H.ComputeHash(B, Off, Len);
		var Sb = new StringBuilder(32);
		for (int i = 0; i < 16; ++i) Sb.Append(D[i].ToString("x2"));
		return Sb.ToString();
	}

	public static string Hex(byte[] D) { var Sb = new StringBuilder(); foreach (byte b in D) Sb.Append(b.ToString("x2")); return Sb.ToString(); }

	public static string FileHash(string Path, Action<long> Progress)
	{
		using (var H = NewSha())
		using (var F = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
		{
			byte[] B = new byte[1 << 20]; int N; long Done = 0;
			while ((N = F.Read(B, 0, B.Length)) > 0) { H.TransformBlock(B, 0, N, null, 0); Done += N; if (Progress != null) Progress(Done); }
			H.TransformFinalBlock(B, 0, 0);
			return Hex(H.Hash);
		}
	}
}

/** The list of game files of one version: every file with its size, full hash and pieces, and where each piece is stored.
 *  Many pieces lie one after the other in a few big pack files (GitHub release files, each under 2 GiB). Text, tab separated:
 *  BEGOOD-MANIFEST 2 / VERSION v / K number release/file size / F size hash path / P id length z|r pack offset stored-length
 *  (z = deflated, r = as it is). A version's list may point into the packs of older versions, so packs are never deleted. */
class Manifest
{
	public class Pack { public string Name; public long Size; }
	public class Piece { public string Id; public int Len, Stored; public bool Zipped; public string Pack; public long Off; }
	public class Entry { public string Path; public long Size; public string Hash; public List<Piece> Pieces = new List<Piece>(); }
	const string Head = "BEGOOD-MANIFEST 2";
	public string Version = "";
	public readonly List<Pack> Packs = new List<Pack>();
	public readonly List<Entry> Files = new List<Entry>();

	public static Manifest Parse(string Text)
	{
		if (!Text.StartsWith(Head)) throw new Exception("not a file list");
		var M = new Manifest(); Entry Cur = null; bool bEnd = false;
		foreach (string Raw in Text.Replace("\r", "").Split('\n'))
		{
			string[] P = Raw.Split('\t');
			if (P[0] == "VERSION") M.Version = P[1];
			else if (P[0] == "K") M.Packs.Add(new Pack { Name = P[2], Size = long.Parse(P[3]) });
			else if (P[0] == "F")
			{
				Cur = new Entry { Size = long.Parse(P[1]), Hash = P[2], Path = P[3] };
				if (Cur.Path.Contains("..") || Cur.Path.Contains(":") || Cur.Path.StartsWith("/") || Cur.Path.Contains("\\")) throw new Exception("bad path in the file list");
				M.Files.Add(Cur);
			}
			else if (P[0] == "P") Cur.Pieces.Add(new Piece { Id = P[1], Len = int.Parse(P[2]), Zipped = P[3] == "z", Pack = M.Packs[int.Parse(P[4])].Name, Off = long.Parse(P[5]), Stored = int.Parse(P[6]) });
			else if (P[0] == "END") bEnd = true;
		}
		if (!bEnd || M.Files.Count == 0) throw new Exception("the file list is not complete");
		return M;
	}

	public string Write()
	{
		var Sb = new StringBuilder(Head + "\nVERSION\t" + Version + "\n");
		var Num = new Dictionary<string, int>();
		foreach (var K in Packs) { Num[K.Name] = Num.Count; Sb.Append("K\t").Append(Num[K.Name]).Append('\t').Append(K.Name).Append('\t').Append(K.Size).Append('\n'); }
		foreach (var E in Files)
		{
			Sb.Append("F\t").Append(E.Size).Append('\t').Append(E.Hash).Append('\t').Append(E.Path).Append('\n');
			foreach (var P in E.Pieces) Sb.Append("P\t").Append(P.Id).Append('\t').Append(P.Len).Append('\t').Append(P.Zipped ? "z" : "r").Append('\t').Append(Num[P.Pack]).Append('\t').Append(P.Off).Append('\t').Append(P.Stored).Append('\n');
		}
		return Sb.Append("END\n").ToString();
	}
}
