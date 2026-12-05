using System;
using System.IO;
using System.Linq;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;

namespace Rasher
{
	/// <summary>
	/// Pulls the icon out of the player's own BloodandBacon.exe (Win32 RT_GROUP_ICON resource),
	/// so Rasher never ships the game's artwork. Used as the window icon.
	/// </summary>
	static class GameIcon
	{
		const int RT_ICON = 3, RT_GROUP_ICON = 14;

		public sealed class Image
		{
			public int Width, Height;
			public byte[] Rgba;
		}

		// ---- Extraction ----

		public static Image Extract(string exePath)
		{
			byte[] file = File.ReadAllBytes(exePath);
			using var pe = new PEReader(new MemoryStream(file));
			var dir = pe.PEHeaders.PEHeader.ResourceTableDirectory;
			if (dir.Size == 0)
				return null;
			var sec = pe.PEHeaders.SectionHeaders.First(s =>
				dir.RelativeVirtualAddress >= s.VirtualAddress &&
				dir.RelativeVirtualAddress < s.VirtualAddress + Math.Max(s.VirtualSize, s.SizeOfRawData));
			int RvaToOffset(int rva) => rva - sec.VirtualAddress + sec.PointerToRawData;
			int root = RvaToOffset(dir.RelativeVirtualAddress);

			byte[] group = FirstResource(file, root, RT_GROUP_ICON, null, RvaToOffset);
			if (group == null)
				return null;

			// GRPICONDIR: pick the largest, deepest entry.
			int count = BitConverter.ToUInt16(group, 4);
			int bestId = -1, bestScore = -1;
			for (int i = 0; i < count; i++)
			{
				int e = 6 + i * 14;
				int w = group[e] == 0 ? 256 : group[e];
				int bpp = BitConverter.ToUInt16(group, e + 6);
				int score = w * 64 + bpp;
				if (score > bestScore)
				{
					bestScore = score;
					bestId = BitConverter.ToUInt16(group, e + 12);
				}
			}
			byte[] icon = FirstResource(file, root, RT_ICON, bestId, RvaToOffset);
			return icon == null ? null : Decode(icon);
		}

		// Walks type -> id -> language and returns the first matching data blob.
		static byte[] FirstResource(byte[] f, int root, int type, int? id, Func<int, int> rvaToOffset)
		{
			int typeDir = FindEntry(f, root, root, type);
			if (typeDir < 0)
				return null;
			int nameDir = FindEntry(f, root, typeDir, id);
			if (nameDir < 0)
				return null;
			int langDir = FindEntry(f, root, nameDir, null);
			if (langDir < 0)
				return null;
			int rva = BitConverter.ToInt32(f, langDir);
			int size = BitConverter.ToInt32(f, langDir + 4);
			int off = rvaToOffset(rva);
			return f.AsSpan(off, size).ToArray();
		}

		// Returns the absolute offset of the matching entry's target (subdirectory or data entry), or -1.
		static int FindEntry(byte[] f, int root, int dirOff, int? id)
		{
			int named = BitConverter.ToUInt16(f, dirOff + 12);
			int ids = BitConverter.ToUInt16(f, dirOff + 14);
			for (int i = 0; i < named + ids; i++)
			{
				int e = dirOff + 16 + i * 8;
				uint name = BitConverter.ToUInt32(f, e);
				uint target = BitConverter.ToUInt32(f, e + 4);
				bool isId = (name & 0x80000000) == 0;
				if (id == null || (isId && name == id.Value))
					return root + (int)(target & 0x7FFFFFFF);
			}
			return -1;
		}

		// RT_ICON data is either a PNG (Vista-style) or a headerless DIB with an AND mask.
		static Image Decode(byte[] d)
		{
			if (d.Length > 8 && d[0] == 0x89 && d[1] == 'P' && d[2] == 'N' && d[3] == 'G')
				return null; // Not needed for this game; its icon is a DIB.

			int hdr = BitConverter.ToInt32(d, 0);
			int w = BitConverter.ToInt32(d, 4);
			int h = BitConverter.ToInt32(d, 8) / 2; // XOR + AND masks
			int bpp = BitConverter.ToUInt16(d, 14);
			int colors = BitConverter.ToInt32(d, 32);
			if (bpp <= 8 && colors == 0)
				colors = 1 << bpp;
			int palOff = hdr;
			int xorOff = palOff + (bpp <= 8 ? colors * 4 : 0);
			int xorStride = ((w * bpp + 31) / 32) * 4;
			int andOff = xorOff + xorStride * h;
			int andStride = ((w + 31) / 32) * 4;

			var rgba = new byte[w * h * 4];
			bool anyAlpha = false;
			for (int y = 0; y < h; y++)
			{
				int src = xorOff + (h - 1 - y) * xorStride; // bottom-up
				for (int x = 0; x < w; x++)
				{
					int o = (y * w + x) * 4;
					byte r, g, b, a = 255;
					switch (bpp)
					{
						case 32:
							b = d[src + x * 4]; g = d[src + x * 4 + 1]; r = d[src + x * 4 + 2]; a = d[src + x * 4 + 3];
							anyAlpha |= a != 0;
							break;
						case 24:
							b = d[src + x * 3]; g = d[src + x * 3 + 1]; r = d[src + x * 3 + 2];
							break;
						default:
						{
							int bit = x * bpp;
							int idx = (d[src + bit / 8] >> (8 - bpp - bit % 8)) & ((1 << bpp) - 1);
							int p = palOff + idx * 4;
							b = d[p]; g = d[p + 1]; r = d[p + 2];
							break;
						}
					}
					rgba[o] = r; rgba[o + 1] = g; rgba[o + 2] = b; rgba[o + 3] = a;
				}
			}

			// Without real alpha, transparency comes from the 1-bit AND mask.
			if (!anyAlpha && andOff + andStride * h <= d.Length)
			{
				for (int y = 0; y < h; y++)
				{
					int src = andOff + (h - 1 - y) * andStride;
					for (int x = 0; x < w; x++)
					{
						bool transparent = ((d[src + x / 8] >> (7 - x % 8)) & 1) != 0;
						rgba[(y * w + x) * 4 + 3] = transparent ? (byte)0 : (byte)255;
					}
				}
			}
			return new Image { Width = w, Height = h, Rgba = rgba };
		}

		// ---- Window icon ----

		const uint SDL_PIXELFORMAT_ABGR8888 = 0x16762004; // RGBA byte order on little-endian

		[DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)]
		static extern IntPtr SDL_CreateSurfaceFrom(int width, int height, uint format, IntPtr pixels, int pitch);

		[DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)]
		[return: MarshalAs(UnmanagedType.U1)]
		static extern bool SDL_SetWindowIcon(IntPtr window, IntPtr icon);

		[DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)]
		static extern void SDL_DestroySurface(IntPtr surface);

		public static void ApplyToWindow(Game game, Image img)
		{
			if (img == null || game?.Window == null)
				return;
			try
			{
				var pin = GCHandle.Alloc(img.Rgba, GCHandleType.Pinned);
				try
				{
					IntPtr surface = SDL_CreateSurfaceFrom(img.Width, img.Height, SDL_PIXELFORMAT_ABGR8888,
						pin.AddrOfPinnedObject(), img.Width * 4);
					if (surface == IntPtr.Zero)
						return;
					SDL_SetWindowIcon(game.Window.Handle, surface); // SDL copies the pixels
					SDL_DestroySurface(surface);
				}
				finally
				{
					pin.Free();
				}
			}
			catch (Exception ex)
			{
				Hooks.Log("could not set window icon: " + ex.Message);
			}
		}
	}
}
