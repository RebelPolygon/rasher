using Microsoft.Xna.Framework;

namespace Rasher
{
	/// <summary>Shared state between the launcher and the compatibility shims.</summary>
	public static class Hooks
	{
		/// <summary>The running game instance, set by the launcher right after construction.</summary>
		public static Game Game { get; set; }

		public static bool Verbose =
			System.Environment.GetEnvironmentVariable("RASHER_VERBOSE") == "1";

		public static void Log(string msg)
		{
			System.Console.Error.WriteLine("[rasher] " + msg);
		}
	}
}
