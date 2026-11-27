using System;
using Sandbox;

namespace LiminalTeleport;

internal static class TeleportHud
{
	private static Texture _strip;

	internal static void DrawLine( Painter painter, int row, string text )
	{
		const float height = 25f;
		var bounds = painter.Bounds;
		float width = MathF.Min( 370f, bounds.Width );
		var strip = new Rect( bounds.Left, bounds.Top + 24f + row * (height + 4f), width, height );
		painter.Texture( _strip ??= CreateStrip(), strip, Color.White );
		painter.Text( text, new Rect( strip.Left + 12f, strip.Top + 2f, strip.Width - 24f, height - 2f ) );
	}

	private static Texture CreateStrip()
	{
		const int width = 128;
		var pixels = new Color32[width];
		for ( int x = 0; x < width; x++ )
		{
			float fade = Math.Clamp( (1f - x / (width - 1f)) / 0.44f, 0f, 1f );
			pixels[x] = new Color32( 0, 0, 0, (byte)(210f * fade * fade * (3f - 2f * fade)) );
		}

		var texture = Texture.Create( width, 1, ImageFormat.RGBA8888 ).WithDynamicUsage().Finish();
		texture.Update( pixels, 0, 0, width, 1 );
		return texture;
	}
}
