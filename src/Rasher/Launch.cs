using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Rasher
{
	/// <summary>Command-line options. Anything after the first non-option is Steam's
	/// <c>%command%</c> (its Proton command line) and is ignored.</summary>
	sealed class Options
	{
		public bool X11;
		public bool Wayland;
		public bool Verify;
		public bool Help;
		public bool Version;
		public string VideoTest;
		public double VideoTestSeconds = 10;
		public int IgnoredArgs;
		public string FirstIgnored;

		public static Options Parse(string[] args)
		{
			var o = new Options();
			for (int i = 0; i < args.Length; i++)
			{
				string a = args[i];
				switch (a)
				{
					case "--x11": o.X11 = true; break;
					case "--wayland": o.Wayland = true; break;
					case "--verify-patch": o.Verify = true; break;
					case "--help": case "-h": o.Help = true; break;
					case "--version": o.Version = true; break;
					case "--video-test":
						if (i + 1 < args.Length)
							o.VideoTest = args[++i];
						if (i + 1 < args.Length && double.TryParse(args[i + 1],
							System.Globalization.NumberStyles.Float,
							System.Globalization.CultureInfo.InvariantCulture, out double s))
						{
							o.VideoTestSeconds = s;
							i++;
						}
						break;
					default:
						if (a.StartsWith("-"))
						{
							Hooks.Log("ignoring unknown option " + a);
							break;
						}
						// Steam's %command%: everything from here on.
						o.IgnoredArgs = args.Length - i;
						o.FirstIgnored = a;
						return o;
				}
			}
			return o;
		}

		public const string Usage =
@"Rasher: runs Blood and Bacon natively on Linux.

Put this file in the game folder (next to BloodandBacon.exe) and run it, or set the
game's Steam launch options to:   ./rasher %command%

Options:
  --wayland                Run as a native Wayland window. The default is X11 (XWayland
                           on Wayland desktops), which the Steam overlay's Shift+Tab needs
  --x11                    Run under X11 (the default; kept for older launch options)
  --verify-patch           Patch if needed, then check everything the game uses resolves
  --video-test FILE [SEC]  Play a .wmv with Rasher's video player
  --version, --help

Files go in rasher-data/ next to this program: native libraries and licenses (unpacked
on first run), the patched game copy, launch.log and crash.txt.";
	}

	/// <summary>
	/// Process setup that has to happen before SDL, Vulkan or Steam initialise. .NET's
	/// Environment.SetEnvironmentVariable doesn't touch the native environment on Linux,
	/// so variables those libraries read go through libc's setenv.
	/// </summary>
	static class Launch
	{
		[DllImport("libc.so.6", SetLastError = true)]
		static extern int setenv(string name, string value, int overwrite);

		[DllImport("libc.so.6")]
		static extern int isatty(int fd);

		[DllImport("libc.so.6", SetLastError = true)]
		static extern int open(string path, int flags, int mode);

		[DllImport("libc.so.6", SetLastError = true)]
		static extern int dup2(int oldfd, int newfd);

		[DllImport("libc.so.6")]
		static extern int close(int fd);

		[DllImport("libc.so.6", SetLastError = true)]
		static extern int execv(string path, string[] argv);

		/// <summary>
		/// Puts rasher-data/lib first on the library search path. The dynamic loader reads
		/// LD_LIBRARY_PATH only when a process starts, so if it isn't set yet, rasher re-executes
		/// itself once (same process ID, so Steam keeps tracking it). Without this, .NET would load
		/// an SDL3 installed on the system before the bundled one.
		/// </summary>
		public static void EnsureLibraryPath(string libDir, string exePath, string[] args)
		{
			string current = Env("LD_LIBRARY_PATH") ?? "";
			if (current.Split(':').Contains(libDir) || Env("RASHER_REEXEC") == "1")
				return;
			setenv("LD_LIBRARY_PATH", current.Length > 0 ? libDir + ":" + current : libDir, 1);
			setenv("RASHER_REEXEC", "1", 1);
			var argv = new string[args.Length + 2];
			argv[0] = exePath;
			Array.Copy(args, 0, argv, 1, args.Length);
			argv[argv.Length - 1] = null;
			execv(exePath, argv);
			// Only reached if exec failed; carry on with the system search path.
			Hooks.Log("could not restart with the bundled library path (errno " + Marshal.GetLastPInvokeError() + ")");
		}

		public static void SetEnv(string name, string value)
		{
			setenv(name, value, 1);
			Environment.SetEnvironmentVariable(name, value);
		}

		static string Env(string name) => Environment.GetEnvironmentVariable(name);

		public static bool HasTerminal => isatty(2) == 1;

		/// <summary>Sends this process's stdout and stderr (native libraries included) to a file.</summary>
		public static void RedirectOutput(string path)
		{
			const int O_WRONLY = 0x1, O_CREAT = 0x40, O_TRUNC = 0x200;
			int fd = open(path, O_WRONLY | O_CREAT | O_TRUNC, Convert.ToInt32("644", 8));
			if (fd < 0)
				return;
			dup2(fd, 1);
			dup2(fd, 2);
			close(fd);
		}

		[DllImport("SDL3")]
		static extern IntPtr SDL_GetCurrentVideoDriver();

		/// <summary>"X11" or "Wayland": the video driver SDL is using, once a window exists.</summary>
		public static string WindowSystemName()
		{
			string driver = null;
			try { driver = Marshal.PtrToStringUTF8(SDL_GetCurrentVideoDriver()); }
			catch (Exception) { }
			Hooks.Log("window system: " + (driver ?? "unknown"));
			return driver switch
			{
				"x11" => "X11",
				"wayland" => "Wayland",
				_ => "Linux",
			};
		}

		public static bool OverlayInjected => (Env("LD_PRELOAD") ?? "").Contains("gameoverlayrenderer");

		public static void ConfigureEnvironment(string gameDir, Options o)
		{
			// Blood and Bacon's Steam App ID: absent when started from a shell, and 0 for
			// non-Steam shortcuts. Fall back to the game's steam_appid.txt.
			string appId = Env("SteamAppId");
			if (string.IsNullOrEmpty(appId) || appId == "0")
			{
				try
				{
					string fromFile = File.ReadAllText(Path.Combine(gameDir, "steam_appid.txt")).Trim();
					if (fromFile.Length > 0)
						SetEnv("SteamAppId", fromFile);
				}
				catch (IOException) { }
			}

			// A stable Wayland app id / X11 window class for the game window.
			if (string.IsNullOrEmpty(Env("SDL_APP_ID")))
				SetEnv("SDL_APP_ID", "rasher-bloodandbacon");

			// Steam injects its overlay renderer; the overlay draws through this Vulkan layer.
			if (OverlayInjected && string.IsNullOrEmpty(Env("ENABLE_VK_LAYER_VALVE_steam_overlay_1")))
				SetEnv("ENABLE_VK_LAYER_VALVE_steam_overlay_1", "1");

			// Run under X11 by default (XWayland on Wayland desktops): Steam only picks up the
			// overlay's Shift+Tab hotkey through X11. --wayland keeps a native Wayland window.
			// Without an X display (no XWayland) SDL's own choice stands, so a window always opens.
			bool wayland = (o.Wayland || Env("RASHER_WAYLAND") == "1") && !o.X11 && Env("RASHER_X11") != "1";
			if (!wayland && string.IsNullOrEmpty(Env("SDL_VIDEO_DRIVER")) && !string.IsNullOrEmpty(Env("DISPLAY")))
				SetEnv("SDL_VIDEO_DRIVER", "x11");
		}

		public static void LogStartup(string gameDir, Options o)
		{
			string by = string.IsNullOrEmpty(Env("SteamGameId")) ? "a shell or launcher" : "Steam (game ID " + Env("SteamGameId") + ")";
			Hooks.Log($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} Rasher {Payload.Version} started by {by}");
			Hooks.Log("game folder: " + gameDir);
			if (o.IgnoredArgs > 0)
				Hooks.Log($"ignoring {o.IgnoredArgs} argument(s) from Steam, starting with {o.FirstIgnored}");
			Hooks.Log($"overlay: {(OverlayInjected ? "yes" : "no")}, SteamAppId: {Env("SteamAppId") ?? "unset"}, " +
				$"video driver: {Env("SDL_VIDEO_DRIVER") ?? "SDL default (Wayland when available)"}");
		}
	}
}
