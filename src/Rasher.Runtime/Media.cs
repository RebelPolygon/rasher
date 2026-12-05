using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Media;

namespace Rasher.Media
{
	/// <summary>
	/// Stand-in for XNA's Video that points at the game's original .wmv file.
	/// The patcher retargets the game's Video type here and redirects
	/// ContentManager.Load&lt;Video&gt; to <see cref="Load"/>.
	/// </summary>
	public sealed class Video
	{
		public string FileName { get; private set; }
		public int Width { get; internal set; }
		public int Height { get; internal set; }
		public float FramesPerSecond { get; internal set; }
		public TimeSpan Duration { get; internal set; }

		/// <summary>Replaces <c>content.Load&lt;Video&gt;(assetName)</c>.</summary>
		public static Video Load(ContentManager content, string assetName)
		{
			string dir = content.RootDirectory ?? "";
			string path = CaseIO.Fix(Path.Combine(dir, assetName.Replace('\\', '/') + ".wmv"));
			if (!File.Exists(path))
				throw new ContentLoadException("Video not found: " + path);

			return FromFile(path);
		}

		public static Video FromFile(string path)
		{
			var v = new Video { FileName = Path.GetFullPath(path) };
			IntPtr h = Native.rv_open(v.FileName);
			if (h == IntPtr.Zero)
				throw new ContentLoadException("Could not decode video: " + path);
			try
			{
				Native.rv_info(h, out int w, out int hh, out double fps, out double dur, out _, out _);
				v.Width = w;
				v.Height = hh;
				v.FramesPerSecond = (float) fps;
				v.Duration = TimeSpan.FromSeconds(dur);
			}
			finally
			{
				Native.rv_close(h);
			}
			return v;
		}
	}

	/// <summary>
	/// Plays a <see cref="Video"/> through librashervideo (minimal FFmpeg), mirroring XNA's
	/// VideoPlayer API. Decoding happens on the calling (main) thread inside GetTexture,
	/// keeping a short audio lead so FAudio never runs dry.
	/// </summary>
	public sealed class VideoPlayer : IDisposable
	{
		const double AudioLead = 0.35;   // seconds of audio kept queued ahead of the clock
		const int MaxQueuedFrames = 24;

		sealed class Frame
		{
			public byte[] Rgba;
			public double Pts;
		}

		IntPtr decoder;
		Video video;
		Texture2D texture;
		DynamicSoundEffectInstance audio;
		int sampleRate, channels;
		float[] audioBuf = new float[1 << 16];

		readonly Stopwatch clock = new Stopwatch();
		double loopOffset;          // seconds of previous loops, so pts stay monotonic
		double audioQueuedUntil;    // presentation time up to which audio is submitted
		double lastVideoPts;
		double newestQueuedPts;
		bool eof;
		readonly Queue<Frame> queue = new Queue<Frame>();
		readonly Stack<Frame> pool = new Stack<Frame>();
		Frame shown;
		bool textureDirty;

		float volume = 1f;
		bool muted;

		public bool IsLooped { get; set; }
		public MediaState State { get; private set; } = MediaState.Stopped;
		public bool IsDisposed { get; private set; }
		public Video Video => video;
		/// <summary>Frames shown so far (diagnostics).</summary>
		public int FramesShown { get; private set; }

		public TimeSpan PlayPosition => TimeSpan.FromSeconds(Math.Max(0, Now - loopOffset));

		public float Volume
		{
			get => volume;
			set
			{
				volume = MathHelper.Clamp(value, 0f, 1f);
				ApplyVolume();
			}
		}

		public bool IsMuted
		{
			get => muted;
			set
			{
				muted = value;
				ApplyVolume();
			}
		}

		double Now => clock.Elapsed.TotalSeconds;

		public void Play(Video v)
		{
			if (v == null)
				throw new ArgumentNullException(nameof(v));
			Stop();
			video = v;
			decoder = Native.rv_open(v.FileName);
			if (decoder == IntPtr.Zero)
			{
				Hooks.Log("video: could not open " + v.FileName);
				return;
			}
			Native.rv_info(decoder, out int w, out int h, out _, out _, out sampleRate, out channels);
			var gd = Hooks.Game?.GraphicsDevice;
			if (texture == null || texture.Width != w || texture.Height != h)
			{
				texture?.Dispose();
				texture = new Texture2D(gd, w, h, false, SurfaceFormat.Color);
			}
			if (sampleRate >= 8000 && sampleRate <= 48000 && channels >= 1)
			{
				audio = new DynamicSoundEffectInstance(sampleRate, channels == 1 ? AudioChannels.Mono : AudioChannels.Stereo);
				// FNA switches a DynamicSoundEffectInstance to float only before Play(); a short
				// silent float buffer fixes the format up front.
				audio.SubmitFloatBufferEXT(new float[channels * 64]);
				ApplyVolume();
			}

			loopOffset = 0;
			audioQueuedUntil = 0;
			lastVideoPts = 0;
			eof = false;

			// Prime: first frame plus the audio lead, then start audio and clock together.
			Decode(0);
			PresentDue(0);
			audio?.Play();
			clock.Restart();
			State = MediaState.Playing;
		}

		public void Pause()
		{
			if (State != MediaState.Playing)
				return;
			clock.Stop();
			audio?.Pause();
			State = MediaState.Paused;
		}

		public void Resume()
		{
			if (State != MediaState.Paused)
				return;
			clock.Start();
			audio?.Resume();
			State = MediaState.Playing;
		}

		public void Stop()
		{
			clock.Reset();
			if (audio != null)
			{
				audio.Stop();
				audio.Dispose();
				audio = null;
			}
			if (decoder != IntPtr.Zero)
			{
				Native.rv_close(decoder);
				decoder = IntPtr.Zero;
			}
			while (queue.Count > 0)
				pool.Push(queue.Dequeue());
			State = MediaState.Stopped;
		}

		public Texture2D GetTexture()
		{
			if (IsDisposed)
				throw new ObjectDisposedException(nameof(VideoPlayer));
			if (State == MediaState.Playing && decoder != IntPtr.Zero)
			{
				double now = Now;
				Decode(now);
				PresentDue(now);
				if (eof && queue.Count == 0 && now >= lastVideoPts + 1.0 / Math.Max(1f, video.FramesPerSecond))
				{
					if (IsLooped && Native.rv_rewind(decoder) == 0)
					{
						loopOffset = lastVideoPts + 1.0 / Math.Max(1f, video.FramesPerSecond);
						audioQueuedUntil = Math.Max(audioQueuedUntil, loopOffset);
						eof = false;
					}
					else
					{
						// XNA keeps the last frame visible once a non-looping video ends.
						State = MediaState.Stopped;
					}
				}
			}
			if (textureDirty && shown != null)
			{
				texture.SetData(shown.Rgba);
				textureDirty = false;
			}
			return texture;
		}

		// Decode until a future video frame is queued and audio is AudioLead ahead of `now`.
		void Decode(double now)
		{
			int budget = 256;
			while (!eof && budget-- > 0)
			{
				bool needVideo = queue.Count == 0 || newestQueuedPts <= now;
				bool needAudio = audio != null && audioQueuedUntil < now + AudioLead;
				if ((!needVideo && !needAudio) || queue.Count >= MaxQueuedFrames)
					break;

				Frame f = pool.Count > 0 ? pool.Pop() : new Frame();
				if (f.Rgba == null || f.Rgba.Length != texture.Width * texture.Height * 4)
					f.Rgba = new byte[texture.Width * texture.Height * 4];

				int kind;
				int frames;
				double pts;
				unsafe
				{
					fixed (byte* rgba = f.Rgba)
					fixed (float* abuf = audioBuf)
						kind = Native.rv_next(decoder, (IntPtr) rgba, (IntPtr) abuf, audioBuf.Length, out frames, out pts);
				}

				if (kind == Native.KindVideo)
				{
					f.Pts = (pts >= 0 ? pts : lastVideoPts + 1.0 / Math.Max(1f, video.FramesPerSecond)) + loopOffset;
					lastVideoPts = f.Pts - loopOffset;
					newestQueuedPts = f.Pts;
					queue.Enqueue(f);
					continue;
				}
				pool.Push(f);
				if (kind == Native.KindAudio)
				{
					if (audio != null && frames > 0)
					{
						audio.SubmitFloatBufferEXT(audioBuf, 0, frames * channels);
						double start = pts >= 0 ? pts + loopOffset : audioQueuedUntil;
						audioQueuedUntil = Math.Max(audioQueuedUntil, start) + frames / (double) sampleRate;
					}
				}
				else
				{
					eof = true;
				}
			}
		}

		// Show the newest frame whose time has come.
		void PresentDue(double now)
		{
			while (queue.Count > 0 && (queue.Peek().Pts <= now || shown == null))
			{
				if (shown != null)
					pool.Push(shown);
				shown = queue.Dequeue();
				textureDirty = true;
				FramesShown++;
			}
		}

		void ApplyVolume()
		{
			if (audio != null)
				audio.Volume = muted ? 0f : volume;
		}

		public void Dispose()
		{
			if (IsDisposed)
				return;
			Stop();
			texture?.Dispose();
			texture = null;
			IsDisposed = true;
		}
	}

	internal static class Native
	{
		public const int KindEof = 0, KindVideo = 1, KindAudio = 2;
		const string Lib = "rashervideo";

		[DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
		public static extern IntPtr rv_open([MarshalAs(UnmanagedType.LPUTF8Str)] string path);

		[DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
		public static extern void rv_info(IntPtr v, out int width, out int height, out double fps,
			out double duration, out int sampleRate, out int channels);

		[DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
		public static extern int rv_next(IntPtr v, IntPtr rgba, IntPtr audio, int audioCap,
			out int audioFrames, out double pts);

		[DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
		public static extern int rv_rewind(IntPtr v);

		[DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
		public static extern void rv_close(IntPtr v);
	}
}
