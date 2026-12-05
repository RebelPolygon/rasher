using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Rasher
{
	/// <summary>
	/// Debug aid: RASHER_SCREENSHOT="5,15,30" saves the back buffer at those seconds
	/// into RASHER_SCREENSHOT_DIR (default: current directory).
	/// </summary>
	sealed class DebugCapture : GameComponent
	{
		readonly Queue<double> times;
		readonly string dir;
		readonly DateTime start = DateTime.UtcNow;

		DebugCapture(Game game, IEnumerable<double> times, string dir) : base(game)
		{
			this.times = new Queue<double>(times.OrderBy(t => t));
			this.dir = dir;
		}

		public static void Attach(Game game)
		{
			string spec = Environment.GetEnvironmentVariable("RASHER_SCREENSHOT");
			if (string.IsNullOrEmpty(spec))
				return;
			var times = spec.Split(',').Select(s => double.Parse(s.Trim(), System.Globalization.CultureInfo.InvariantCulture));
			string dir = Environment.GetEnvironmentVariable("RASHER_SCREENSHOT_DIR") ?? ".";
			game.Components.Add(new DebugCapture(game, times, dir));
		}

		public override void Update(GameTime gameTime)
		{
			double t = (DateTime.UtcNow - start).TotalSeconds;
			while (times.Count > 0 && t >= times.Peek())
				Capture(times.Dequeue());
		}

		void Capture(double at)
		{
			try
			{
				var gd = Game.GraphicsDevice;
				int w = gd.PresentationParameters.BackBufferWidth, h = gd.PresentationParameters.BackBufferHeight;
				var data = new Color[w * h];
				gd.GetBackBufferData(data);
				for (int i = 0; i < data.Length; i++)
					data[i].A = 255;
				using var tex = new Texture2D(gd, w, h);
				tex.SetData(data);
				string path = Path.Combine(dir, $"rasher-shot-{at:000}s.png");
				using var fs = File.Create(path);
				tex.SaveAsPng(fs, w, h);
				Hooks.Log("screenshot " + path);
			}
			catch (Exception ex)
			{
				Hooks.Log("screenshot failed: " + ex.Message);
			}
		}
	}
}
