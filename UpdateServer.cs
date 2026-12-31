// Tiny read-only download server for trying the launcher on this PC (test_local.ps1). Players never use it.
// Serves one folder on 127.0.0.1, with Range. Usage: UpdateServer.exe <folder> [port]
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

static class UpdateServer
{
	static string Root;

	static void Main(string[] a)
	{
		Root = Path.GetFullPath(a.Length > 0 ? a[0] : ".");
		int Port = a.Length > 1 ? int.Parse(a[1]) : 8765;
		var L = new TcpListener(IPAddress.Loopback, Port);      // this PC only: the tunnel is the way in
		L.Start();
		Console.WriteLine("Serving " + Root + " on http://127.0.0.1:" + Port + "/  (Ctrl+C stops)");
		while (true)
		{
			var C = L.AcceptTcpClient();
			new Thread(delegate () { try { Handle(C); } catch (Exception E) { Log("error " + E.Message); } finally { C.Close(); } }) { IsBackground = true }.Start();
		}
	}

	static void Log(string T) { Console.WriteLine(DateTime.Now.ToString("HH:mm:ss ") + T); }

	static void Handle(TcpClient C)
	{
		C.ReceiveTimeout = 30000; C.SendTimeout = 120000;
		var S = C.GetStream();
		var Head = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		string First = ReadLine(S);
		if (First == null) return;
		string L;
		while (!string.IsNullOrEmpty(L = ReadLine(S))) { int I = L.IndexOf(':'); if (I > 0) Head[L.Substring(0, I).Trim()] = L.Substring(I + 1).Trim(); }
		string[] P = First.Split(' ');
		if (P.Length < 2 || (P[0] != "GET" && P[0] != "HEAD")) { Reply(S, 405, "Method Not Allowed", null); return; }
		string Name = Uri.UnescapeDataString(P[1].Split('?')[0].TrimStart('/'));
		// only files inside the folder: no way up, no drives
		if (Name == "" || Name.IndexOfAny(new[] { '\\', ':' }) >= 0 || Name.StartsWith(".") || Name.Contains("..")) { Reply(S, 404, "Not Found", null); return; }
		string F = Path.Combine(Root, Name);
		if (!File.Exists(F)) { Reply(S, 404, "Not Found", null); return; }
		using (var Fs = new FileStream(F, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
		{
			long Len = Fs.Length, From = 0, To = Len - 1;
			bool Part = false;
			string R;
			if (Head.TryGetValue("Range", out R) && R.StartsWith("bytes="))
			{
				string[] Rg = R.Substring(6).Split(',')[0].Split('-');
				long X;
				if (Rg[0] != "" && long.TryParse(Rg[0], out X)) { From = X; if (Rg.Length > 1 && Rg[1] != "" && long.TryParse(Rg[1], out X)) To = Math.Min(X, Len - 1); Part = true; }
				else if (Rg.Length > 1 && long.TryParse(Rg[1], out X)) { From = Math.Max(0, Len - X); Part = true; }
				if (From >= Len) { Reply(S, 416, "Range Not Satisfiable", "Content-Range: bytes */" + Len + "\r\n"); return; }
			}
			long Count = To - From + 1;
			string Type = Name.EndsWith(".zip") ? "application/zip" : Name.EndsWith(".exe") ? "application/octet-stream" : "text/plain; charset=utf-8";
			var H = new StringBuilder();
			H.Append(Part ? "HTTP/1.1 206 Partial Content\r\n" : "HTTP/1.1 200 OK\r\n");
			H.Append("Content-Type: " + Type + "\r\nContent-Length: " + Count + "\r\nAccept-Ranges: bytes\r\nCache-Control: no-store\r\nConnection: close\r\n");
			if (Part) H.Append("Content-Range: bytes " + From + "-" + To + "/" + Len + "\r\n");
			if (!Type.StartsWith("text")) H.Append("Content-Disposition: attachment; filename=\"" + Name + "\"\r\n");
			H.Append("\r\n");
			byte[] Hb = Encoding.ASCII.GetBytes(H.ToString());
			S.Write(Hb, 0, Hb.Length);
			if (P[0] == "HEAD") return;
			if (Count > 1000000) Log("sending " + Name + (Part ? " from " + (From >> 20) + " MB" : "") + " (" + (Count >> 20) + " MB)");
			Fs.Seek(From, SeekOrigin.Begin);
			byte[] Buf = new byte[1 << 20];
			long Left = Count;
			while (Left > 0)
			{
				int N = Fs.Read(Buf, 0, (int)Math.Min(Buf.Length, Left));
				if (N <= 0) break;
				S.Write(Buf, 0, N); Left -= N;
			}
			if (Count > 1000000) Log("done " + Name);
		}
	}

	static void Reply(Stream S, int Code, string Text, string Extra)
	{
		byte[] B = Encoding.ASCII.GetBytes("HTTP/1.1 " + Code + " " + Text + "\r\nContent-Length: 0\r\nConnection: close\r\n" + (Extra ?? "") + "\r\n");
		S.Write(B, 0, B.Length);
	}

	static string ReadLine(Stream S)
	{
		var B = new StringBuilder();
		int C;
		while ((C = S.ReadByte()) >= 0) { if (C == '\n') return B.ToString().TrimEnd('\r'); B.Append((char)C); if (B.Length > 8192) return null; }
		return B.Length > 0 ? B.ToString() : null;
	}
}
