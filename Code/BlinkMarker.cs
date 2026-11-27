using System;
using Sandbox;

namespace LiminalTeleport;

internal sealed class BlinkMarker
{
	private static Sprite _floorDot;
	private static Sprite _guideSprite;
	private readonly SpriteRenderer _floor;
	private SpriteRenderer _guide;
	private readonly GameObject _object;
	private readonly GameObject _upright;

	internal BlinkMarker( Scene scene )
	{
		_object = scene.CreateObject();
		_object.Name = "Blink destination";
		_object.NetworkMode = NetworkMode.Never;
		_object.Flags |= GameObjectFlags.NotSaved;
		_object.Enabled = false;

		var renderer = _floor = _object.AddComponent<SpriteRenderer>();
		renderer.Sprite = _floorDot ??= CreateSprite();
		renderer.Billboard = SpriteRenderer.BillboardMode.None;
		renderer.AlphaCutoff = 0;
		renderer.Size = new Vector2( 48, 48 );
		renderer.Color = Color.White;

		_upright = new GameObject( _object, true, "Blink arrival dot" );
		_upright.NetworkMode = NetworkMode.Never;
		_upright.Flags |= GameObjectFlags.NotSaved;
		var arrival = _upright.AddComponent<SpriteRenderer>();
		arrival.Sprite = _floorDot;
		arrival.Billboard = SpriteRenderer.BillboardMode.Always;
		arrival.AlphaCutoff = 0;
		arrival.Size = new Vector2( 18, 18 );
		arrival.Color = Color.White;
	}

	private void CreateGuide()
	{
		var guide = new GameObject( _object, true, "Blink drop guide" );
		guide.NetworkMode = NetworkMode.Never;
		guide.Flags |= GameObjectFlags.NotSaved;
		_guide = guide.AddComponent<SpriteRenderer>();
		_guide.Sprite = _guideSprite ??= CreateSprite( guide: true );
		_guide.Billboard = SpriteRenderer.BillboardMode.YOnly;
		_guide.AlphaCutoff = 0;
		_guide.Color = Color.White.WithAlpha( 0.6f );
	}

	internal void Show( Vector3 point, Vector3 normal, bool hasFloor, Vector3 arrival )
	{
		if ( !_guide.IsValid() )
			CreateGuide();

		_floor.Enabled = hasFloor;
		_object.WorldPosition = hasFloor ? point + normal * 1.5f : arrival;
		_object.WorldRotation = hasFloor ? Rotation.LookAt( normal, Vector3.Forward ) : Rotation.Identity;
		_upright.WorldPosition = arrival;
		var floorDot = _object.WorldPosition;
		float height = arrival.z - floorDot.z;
		_guide.Enabled = hasFloor && height > 0.5f;
		if ( _guide.Enabled )
		{
			_guide.WorldPosition = (floorDot + arrival) * 0.5f;
			_guide.WorldRotation = Rotation.Identity;
			_guide.Size = new Vector2( 3f, height );
		}
		_object.Enabled = true;
	}

	internal void Hide()
	{
		if ( _object.IsValid() )
			_object.Enabled = false;
	}

	internal void Destroy()
	{
		if ( _object.IsValid() )
			_object.Destroy();
	}

	private static Sprite CreateSprite( bool guide = false )
	{
		const int size = 128;
		var pixels = new Color32[size * size];
		for ( int y = 0; y < size; y++ )
		{
			for ( int x = 0; x < size; x++ )
			{
				var offset = new Vector2( 2f * (x + 0.5f) / size - 1f, 2f * (y + 0.5f) / size - 1f );
				float edge = guide ? 1f - MathF.Abs( offset.x ) : 1f - offset.Length;
				edge = Math.Clamp( edge, 0, 1 );
				float fade = edge * edge * (3f - 2f * edge);
				if ( guide )
					fade *= 1f - (y / (size - 1f)) * 0.85f;

				pixels[y * size + x] = new Color32( 255, 255, 255, (byte)(255 * fade) );
			}
		}

		var texture = Texture.Create( size, size, ImageFormat.RGBA8888 ).WithDynamicUsage().Finish();
		texture.Update( pixels, 0, 0, size, size );
		return Sprite.FromTexture( texture );
	}
}
