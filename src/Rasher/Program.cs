using System;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.Xna.Framework;

namespace Rasher
{
	/// <summary>
	/// Rasher: runs the player's own copy of Blood and Bacon natively on Linux via FNA.
	/// Layout, all inside the game folder:
	///   rasher               this single executable
	///   rasher-data/lib/     native libraries, unpacked from rasher on first run
	///   rasher-data/patched/ the Linux-ready copy of the game binaries
	///   rasher-data/licenses/, launch.log, crash.txt
	/// </summary>
	static class Program
	{
		static string gameDir;
		static string dataDir;
		static string libDir;
		static string patchedDir;
		static GameIcon.Image icon;


		static int Main(string[] args)
		{
			var opts = Options.Parse(args);
			if (opts.Help)
			{
				Console.WriteLine(Options.Usage);
				return 0;
			}
			if (opts.Version)
			{
				Console.WriteLine("Rasher " + Payload.Version);
				return 0;
			}

			string exePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "rasher");
			gameDir = Path.GetFullPath(
				Environment.GetEnvironmentVariable("RASHER_GAME_DIR")
				?? Path.GetDirectoryName(exePath));
			dataDir = Path.Combine(gameDir, "rasher-data");
			libDir = Path.Combine(dataDir, "lib");
			patchedDir = Path.Combine(dataDir, "patched");
			Directory.CreateDirectory(dataDir);
			Launch.EnsureLibraryPath(libDir, exePath, args);

			// Started by Steam (no terminal): keep everything, native libraries included, in launch.log.
			if (!Launch.HasTerminal)
				Launch.RedirectOutput(Path.Combine(dataDir, "launch.log"));

			if (!File.Exists(Path.Combine(gameDir, "BloodandBacon.exe")))
			{
				Hooks.Log("BloodandBacon.exe isn't in " + gameDir + ". Put rasher in the Blood and Bacon game folder.");
				return 1;
			}

			Payload.EnsureUnpacked(dataDir);
			Launch.ConfigureEnvironment(gameDir, opts);
			Launch.LogStartup(gameDir, opts);

			// The game uses relative paths (ABCDE1/, Content/, SAVES/) and FNA's TitleContainer
			// is rooted at the base directory, so both must point at the game folder.
			Directory.SetCurrentDirectory(gameDir);
			AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY", gameDir + Path.DirectorySeparatorChar);

			AssemblyLoadContext.Default.Resolving += Resolve;
			AssemblyLoadContext.Default.ResolvingUnmanagedDll += ResolveNative;

			if (opts.VideoTest != null)
			{
				using var test = new VideoTest(Path.GetFullPath(opts.VideoTest), opts.VideoTestSeconds);
				Hooks.Game = test;
				DebugCapture.Attach(test);
				test.Run();
				return 0;
			}

			string exe = Patcher.EnsurePatched(gameDir, patchedDir);
			icon = LoadIcon();

			Assembly game = AssemblyLoadContext.Default.LoadFromAssemblyPath(exe);
			if (opts.Verify)
				return VerifyReferences(game);
			return RunGame(game);
		}

		// Mirrors the game's own Program.Main, minus the Windows-only process self-kill at exit.
		static int RunGame(Assembly asm)
		{
			Type gameType = asm.GetType("Blood.myGame", true);
			Steamworks.SteamAPI.Init();
			int code = 0;
			try
			{
				using (var g = (Game)Activator.CreateInstance(gameType, true))
				{
					Hooks.Game = g;
					// The game sets its title once in its constructor; add the windowing system
					// SDL actually picked, e.g. "Blood and Bacon (X11)".
					g.Window.Title = (g.Window.Title ?? "Blood and Bacon") + " (" + Launch.WindowSystemName() + ")";
					GameIcon.ApplyToWindow(g, icon);
					DebugCapture.Attach(g);
					g.Run();
				}
			}
			catch (Exception ex)
			{
				code = 1;
				Hooks.Log("the game crashed:\n" + ex);
				WriteCrashLog(ex);
			}
			try { Steamworks.SteamAPI.Shutdown(); } catch { }
			// The game kills its own process on exit to stop lingering threads; do the equivalent.
			Environment.Exit(code);
			return code;
		}

		// Native libraries (SDL3, FNA3D, FAudio, Theorafile, video, Steamworks) live in rasher-data/lib/.
		static IntPtr ResolveNative(Assembly asm, string name)
		{
			foreach (string candidate in new[] { name, "lib" + name + ".so", "lib" + name + ".so.0", name + ".so", "lib" + name })
			{
				string path = Path.Combine(libDir, candidate);
				if (File.Exists(path) && System.Runtime.InteropServices.NativeLibrary.TryLoad(path, out IntPtr handle))
					return handle;
			}
			return IntPtr.Zero;
		}

		/// <summary>
		/// Resolves every type and member the game references (XNA via FNA, Steamworks.NET,
		/// the WinForms shim, Rasher's redirects) without running it. A game update that
		/// needs something Rasher doesn't provide shows up here.
		/// </summary>
		static int VerifyReferences(Assembly game)
		{
			Module m = game.ManifestModule;
			int ok = 0, bad = 0;
			void Check(int table, Func<int, MemberInfo> resolve)
			{
				for (int rid = 1; ; rid++)
				{
					int token = (table << 24) | rid;
					try
					{
						if (resolve(token) == null)
							break;
						ok++;
					}
					catch (ArgumentOutOfRangeException) { break; }
					catch (ArgumentException) { break; }
					catch (Exception ex)
					{
						bad++;
						Hooks.Log($"  unresolved 0x{token:x8}: {ex.GetType().Name}: {ex.Message}");
					}
				}
			}
			Check(0x01, t => m.ResolveType(t));    // TypeRef
			Check(0x0A, t => m.ResolveMember(t));  // MemberRef
			Hooks.Log($"verify-patch: {ok} references resolved, {bad} failed");
			return bad == 0 ? 0 : 1;
		}

		static Assembly Resolve(AssemblyLoadContext alc, AssemblyName name)
		{
			// Everything Rasher needs is bundled in the executable; this only finds the patched
			// game and its own SkinnedModel.dll. Never the game folder's *Windows* Steamworks.NET.dll.
			foreach (string dir in new[] { patchedDir, gameDir })
			{
				foreach (string ext in new[] { ".dll", ".exe" })
				{
					string path = Path.Combine(dir, name.Name + ext);
					if (File.Exists(path))
					{
						if (dir == gameDir && name.Name == "Steamworks.NET")
							continue;
						return alc.LoadFromAssemblyPath(path);
					}
				}
			}
			if (Hooks.Verbose)
				Hooks.Log("unresolved assembly: " + name);
			return null;
		}

		// The window icon comes from the player's own exe.
		static GameIcon.Image LoadIcon()
		{
			try
			{
				return GameIcon.Extract(Path.Combine(gameDir, "BloodandBacon.exe"));
			}
			catch (Exception ex)
			{
				Hooks.Log("could not extract game icon: " + ex.Message);
				return null;
			}
		}

		static void WriteCrashLog(Exception ex)
		{
			try
			{
				File.WriteAllText(Path.Combine(dataDir, "crash.txt"), DateTime.Now + "\n" + ex + "\n");
			}
			catch { }
		}
	}
}
