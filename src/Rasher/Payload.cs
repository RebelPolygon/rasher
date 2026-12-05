using System;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Rasher
{
	/// <summary>
	/// The native libraries (SDL3, FNA3D, FAudio, Theorafile, the video decoder, Steamworks)
	/// and license files travel inside the rasher executable as embedded resources named
	/// "payload/...". On first run, and whenever a different build of rasher starts, they are
	/// unpacked into rasher-data/. Later starts skip straight to the game.
	/// </summary>
	static class Payload
	{
		const string Prefix = "payload/";

		static Assembly Self => typeof(Payload).Assembly;

		public static string Version =>
			Self.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0]
			?? Self.GetName().Version?.ToString() ?? "dev";

		public static bool IsEmbedded => Self.GetManifestResourceNames().Any(n => n.StartsWith(Prefix));

		/// <summary>Unpacks the payload into <paramref name="dataDir"/> if it isn't there already.</summary>
		public static void EnsureUnpacked(string dataDir)
		{
			string[] names = Self.GetManifestResourceNames().Where(n => n.StartsWith(Prefix)).OrderBy(n => n).ToArray();
			if (names.Length == 0)
				return; // development build without embedded natives: rasher-data/lib is provided by hand

			// The module version id changes with every build, so a new rasher always re-unpacks.
			string stamp = Version + " " + Self.ManifestModule.ModuleVersionId;
			string stampPath = Path.Combine(dataDir, "payload.stamp");
			if (File.Exists(stampPath) && File.ReadAllText(stampPath) == stamp
				&& names.All(n => File.Exists(Path.Combine(dataDir, n.Substring(Prefix.Length)))))
				return;

			Hooks.Log($"unpacking {names.Length} files into {dataDir}");
			foreach (string name in names)
			{
				string rel = name.Substring(Prefix.Length);
				string dest = Path.Combine(dataDir, rel);
				Directory.CreateDirectory(Path.GetDirectoryName(dest));
				string tmp = dest + ".tmp";
				using (Stream src = Self.GetManifestResourceStream(name))
				using (FileStream dst = File.Create(tmp))
					src.CopyTo(dst);
				bool executable = rel.StartsWith("lib/");
				File.SetUnixFileMode(tmp, executable
					? UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
					  UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute
					: UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
				File.Move(tmp, dest, true);
			}
			// Libraries ship under their soname (libSDL3.so.0, what the C libraries link against);
			// .NET asks for the plain name (libSDL3.so), so link that to the same file.
			string libDir = Path.Combine(dataDir, "lib");
			if (Directory.Exists(libDir))
			{
				foreach (string file in Directory.GetFiles(libDir, "*.so.*"))
				{
					string name = Path.GetFileName(file);
					string plain = Path.Combine(libDir, name.Substring(0, name.IndexOf(".so.") + 3));
					if (File.Exists(plain) || Directory.Exists(plain))
						File.Delete(plain);
					File.CreateSymbolicLink(plain, name);
				}
			}
			File.WriteAllText(stampPath, stamp);
		}
	}
}
