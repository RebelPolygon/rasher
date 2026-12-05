using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Rasher.Media;

namespace Rasher
{
	/// <summary>
	/// Debug aid: <c>rasher --video-test file.wmv [seconds]</c> plays a video with Rasher's
	/// native WMV player in a bare FNA window, outside the game. Combine with RASHER_SCREENSHOT.
	/// </summary>
	sealed class VideoTest : Game
	{
		readonly string path;
		readonly double seconds;
		SpriteBatch batch;
		VideoPlayer player;

		public VideoTest(string path, double seconds)
		{
			this.path = path;
			this.seconds = seconds;
			new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 1280, PreferredBackBufferHeight = 720 };
			Window.Title = "Rasher video test";
		}

		protected override void LoadContent()
		{
			batch = new SpriteBatch(GraphicsDevice);
			var video = Video.FromFile(path);
			Hooks.Log($"video-test: {video.Width}x{video.Height} @ {video.FramesPerSecond} fps, {video.Duration.TotalSeconds:0.0}s");
			player = new VideoPlayer { IsLooped = true, Volume = 0.5f };
			player.Play(video);
		}

		protected override void Update(GameTime gameTime)
		{
			if (gameTime.TotalGameTime.TotalSeconds >= seconds)
			{
				Hooks.Log($"video-test: {player.FramesShown} frames shown in {player.PlayPosition.TotalSeconds:0.00}s of playback, state {player.State}");
				Exit();
			}
			base.Update(gameTime);
		}

		protected override void Draw(GameTime gameTime)
		{
			GraphicsDevice.Clear(Color.Black);
			var tex = player.GetTexture();
			if (tex != null)
			{
				batch.Begin();
				batch.Draw(tex, new Rectangle(0, 0, 1280, 720), Color.White);
				batch.End();
			}
			base.Draw(gameTime);
		}

		protected override void UnloadContent()
		{
			player?.Dispose();
		}
	}
}
