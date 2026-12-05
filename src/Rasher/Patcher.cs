using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Rasher
{
	/// <summary>
	/// Makes a Linux-ready copy of the player's own game binaries. The originals are never modified.
	///  - clears the "32-bit required" flag so the IL runs in a 64-bit process
	///  - redirects raw System.IO path calls to <see cref="CaseIO"/> for case-insensitive lookups
	/// </summary>
	static class Patcher
	{
		// Bump whenever patch logic changes so existing installs re-patch.
		const int Revision = 5;

		static readonly string[] Targets = { "BloodandBacon.exe", "SkinnedModel.dll" };

		public static string EnsurePatched(string gameDir, string outDir)
		{
			Directory.CreateDirectory(outDir);
			string stampPath = Path.Combine(outDir, "patch.stamp");
			string stamp = "rev" + Revision + ";" + string.Join(";", Targets.Select(t => t + "=" + Hash(Path.Combine(gameDir, t))));
			bool fresh = File.Exists(stampPath) && File.ReadAllText(stampPath) == stamp
				&& Targets.All(t => File.Exists(Path.Combine(outDir, t)));
			if (!fresh)
			{
				foreach (string t in Targets)
					PatchOne(Path.Combine(gameDir, t), Path.Combine(outDir, t));
				File.WriteAllText(stampPath, stamp);
			}
			return Path.Combine(outDir, Targets[0]);
		}

		// Change detection only, so a dependency-free FNV-1a is enough (and avoids needing OpenSSL).
		static string Hash(string path)
		{
			ulong h = 14695981039346656037UL;
			foreach (byte b in File.ReadAllBytes(path))
			{
				h ^= b;
				h *= 1099511628211UL;
			}
			return h.ToString("x16");
		}

		static void PatchOne(string src, string dst)
		{
			Hooks.Log("patching " + Path.GetFileName(src));
			using var module = ModuleDefinition.ReadModule(src, new ReaderParameters { ReadSymbols = false });
			module.Attributes &= ~(ModuleAttributes.Required32Bit | ModuleAttributes.Preferred32Bit);

			int redirected = RedirectFileIO(module);
			Hooks.Log($"  {redirected} file IO call(s) redirected through CaseIO");

			int video = RetargetVideo(module);
			if (video > 0)
				Hooks.Log($"  video: types retargeted, {video} Load<Video> call(s) redirected (native WMV)");

			string tmp = dst + ".tmp";
			module.Write(tmp);
			File.Move(tmp, dst, true);
		}

		// ---- Case-insensitive IO redirection ----

		static readonly HashSet<string> IoTypes = new HashSet<string>
		{
			"System.IO.StreamReader", "System.IO.StreamWriter", "System.IO.FileStream",
			"System.IO.FileInfo", "System.IO.DirectoryInfo", "System.IO.File", "System.IO.Directory",
		};

		static int RedirectFileIO(ModuleDefinition module)
		{
			var caseIO = typeof(CaseIO).GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
			int count = 0;
			foreach (var type in module.GetTypes())
			foreach (var method in type.Methods)
			{
				if (!method.HasBody)
					continue;
				foreach (var ins in method.Body.Instructions)
				{
					if (ins.OpCode != OpCodes.Call && ins.OpCode != OpCodes.Newobj)
						continue;
					if (!(ins.Operand is MethodReference mr) || !IoTypes.Contains(mr.DeclaringType.FullName))
						continue;
					if (mr.Parameters.Count == 0 || mr.Parameters[0].ParameterType.FullName != "System.String")
						continue;
					bool ctor = ins.OpCode == OpCodes.Newobj;
					if (!ctor && mr.HasThis)
						continue;
					string name = ctor ? "New" + mr.DeclaringType.Name : mr.DeclaringType.Name + "_" + mr.Name;
					var target = caseIO.FirstOrDefault(m => m.Name == name && SameParams(m, mr));
					if (target == null)
					{
						if (Hooks.Verbose)
							Hooks.Log("  no CaseIO mapping for " + mr.FullName);
						continue;
					}
					ins.OpCode = OpCodes.Call;
					ins.Operand = module.ImportReference(target);
					count++;
				}
			}
			return count;
		}

		// ---- Native WMV playback ----

		/// <summary>
		/// FNA only plays Ogg Theora. Point the game's Video/VideoPlayer at Rasher.Media's
		/// FFmpeg-backed versions (same API), and route Content.Load&lt;Video&gt; to Video.Load,
		/// which opens the original .wmv instead of going through FNA's VideoReader.
		/// </summary>
		static int RetargetVideo(ModuleDefinition module)
		{
			var mine = module.ImportReference(typeof(Rasher.Media.Video));
			bool any = false;
			foreach (var tr in module.GetTypeReferences())
			{
				if (tr.Namespace == "Microsoft.Xna.Framework.Media" && (tr.Name == "Video" || tr.Name == "VideoPlayer"))
				{
					tr.Namespace = "Rasher.Media";
					tr.Scope = mine.Scope;
					any = true;
				}
			}
			if (!any)
				return 0;

			var load = module.ImportReference(typeof(Rasher.Media.Video).GetMethod(nameof(Rasher.Media.Video.Load)));
			int count = 0;
			foreach (var type in module.GetTypes())
			foreach (var method in type.Methods)
			{
				if (!method.HasBody)
					continue;
				foreach (var ins in method.Body.Instructions)
				{
					if ((ins.OpCode == OpCodes.Callvirt || ins.OpCode == OpCodes.Call)
						&& ins.Operand is GenericInstanceMethod gim
						&& gim.ElementMethod.Name == "Load"
						&& gim.ElementMethod.DeclaringType.FullName == "Microsoft.Xna.Framework.Content.ContentManager"
						&& gim.GenericArguments.Count == 1
						&& gim.GenericArguments[0].FullName == "Rasher.Media.Video")
					{
						// instance Load<Video>(string) on the stack == static Load(ContentManager, string)
						ins.OpCode = OpCodes.Call;
						ins.Operand = load;
						count++;
					}
				}
			}
			return count;
		}

		static bool SameParams(System.Reflection.MethodInfo a, MethodReference b)
		{
			var ps = a.GetParameters();
			if (ps.Length != b.Parameters.Count)
				return false;
			for (int i = 0; i < ps.Length; i++)
				if (ps[i].ParameterType.FullName != b.Parameters[i].ParameterType.FullName)
					return false;
			return true;
		}
	}
}
