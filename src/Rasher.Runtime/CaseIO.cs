using System;
using System.Collections.Generic;
using System.IO;

namespace Rasher
{
	/// <summary>
	/// The game was written on Windows (case-insensitive paths). The patcher redirects the game's
	/// raw file IO calls here so paths like "content/astro/parts/hall.txt" find "Content/astro/...".
	/// Every method mirrors the BCL member it replaces, with the path argument fixed up first.
	/// </summary>
	public static class CaseIO
	{
		static readonly Dictionary<string, string> cache = new Dictionary<string, string>();

		/// <summary>
		/// Returns an existing path that matches <paramref name="path"/> case-insensitively.
		/// If the final component doesn't exist (e.g. a file about to be created), only the
		/// directories are fixed.
		/// </summary>
		public static string Fix(string path)
		{
			if (string.IsNullOrEmpty(path))
				return path;
			path = path.Replace('\\', '/');
			if (File.Exists(path) || Directory.Exists(path))
				return path;
			lock (cache)
			{
				if (cache.TryGetValue(path, out string hit))
					return hit;
			}

			bool rooted = Path.IsPathRooted(path);
			string[] parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
			string cur = rooted ? "/" : ".";
			bool lost = false;
			for (int i = 0; i < parts.Length; i++)
			{
				if (!lost && parts[i] != "." && parts[i] != "..")
				{
					string candidate = Path.Combine(cur, parts[i]);
					if (!File.Exists(candidate) && !Directory.Exists(candidate))
					{
						string match = FindEntry(cur, parts[i]);
						if (match != null)
							parts[i] = match;
						else
							lost = true;
					}
				}
				cur = Path.Combine(cur, parts[i]);
			}
			string result = (rooted ? "/" : "") + string.Join("/", parts);
			if (Hooks.Verbose && result != path)
				Hooks.Log("case fix: " + path + " -> " + result);
			if (!lost)
			{
				lock (cache)
					cache[path] = result;
			}
			return result;
		}

		static string FindEntry(string dir, string name)
		{
			if (!Directory.Exists(dir))
				return null;
			foreach (string entry in Directory.EnumerateFileSystemEntries(dir))
			{
				string n = Path.GetFileName(entry);
				if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase))
					return n;
			}
			return null;
		}

		// ---- Redirect targets. Signatures mirror the replaced BCL members. ----

		public static StreamReader NewStreamReader(string path) => new StreamReader(Fix(path));
		public static StreamWriter NewStreamWriter(string path) => new StreamWriter(Fix(path));
		public static StreamWriter NewStreamWriter(string path, bool append) => new StreamWriter(Fix(path), append);
		public static FileStream NewFileStream(string path, FileMode mode) => new FileStream(Fix(path), mode);
		public static FileStream NewFileStream(string path, FileMode mode, FileAccess access) => new FileStream(Fix(path), mode, access);
		public static FileStream NewFileStream(string path, FileMode mode, FileAccess access, FileShare share) => new FileStream(Fix(path), mode, access, share);
		public static FileInfo NewFileInfo(string path) => new FileInfo(Fix(path));
		public static DirectoryInfo NewDirectoryInfo(string path) => new DirectoryInfo(Fix(path));

		public static bool File_Exists(string path) => File.Exists(Fix(path));
		public static FileStream File_Open(string path, FileMode mode) => File.Open(Fix(path), mode);
		public static FileStream File_Open(string path, FileMode mode, FileAccess access) => File.Open(Fix(path), mode, access);
		public static FileStream File_Open(string path, FileMode mode, FileAccess access, FileShare share) => File.Open(Fix(path), mode, access, share);
		public static FileStream File_OpenRead(string path) => File.OpenRead(Fix(path));
		public static FileStream File_OpenWrite(string path) => File.OpenWrite(Fix(path));
		public static FileStream File_Create(string path) => File.Create(Fix(path));
		public static void File_Delete(string path) => File.Delete(Fix(path));
		public static string File_ReadAllText(string path) => File.ReadAllText(Fix(path));
		public static string[] File_ReadAllLines(string path) => File.ReadAllLines(Fix(path));
		public static byte[] File_ReadAllBytes(string path) => File.ReadAllBytes(Fix(path));

		public static bool Directory_Exists(string path) => Directory.Exists(Fix(path));
		public static DirectoryInfo Directory_CreateDirectory(string path) => Directory.CreateDirectory(Fix(path));
		public static string[] Directory_GetDirectories(string path) => Directory.GetDirectories(Fix(path));
		public static string[] Directory_GetFiles(string path) => Directory.GetFiles(Fix(path));
		public static IEnumerable<string> Directory_EnumerateFiles(string path) => Directory.EnumerateFiles(Fix(path));
		public static IEnumerable<string> Directory_EnumerateFiles(string path, string pattern) => Directory.EnumerateFiles(Fix(path), pattern);
		public static IEnumerable<string> Directory_EnumerateFiles(string path, string pattern, SearchOption option) => Directory.EnumerateFiles(Fix(path), pattern, option);
	}
}
