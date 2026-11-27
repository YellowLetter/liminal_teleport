using System;
using Sandbox;

namespace LiminalTeleport;

internal sealed class BlinkMarker
{
	private enum Artwork { Floor, Arrival, Guide }

	private static Sprite _floorReticle;
	private static Sprite _arrivalGlow;
	private static Sprite _taperedGuide;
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
		renderer.Billboard = SpriteRenderer.BillboardMode.None;
		renderer.AlphaCutoff = 0;

		_upright = new GameObject( _object, true, "Blink arrival dot" );
		_upright.NetworkMode = NetworkMode.Never;
		_upright.Flags |= GameObjectFlags.NotSaved;
		var arrival = _upright.AddComponent<SpriteRenderer>();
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
		_guide.Billboard = SpriteRenderer.BillboardMode.YOnly;
		_guide.AlphaCutoff = 0;
		_guide.Color = Color.White.WithAlpha( 0.6f );
	}

	internal void Show( Vector3 point, Vector3 normal, bool hasFloor, Vector3 arrival )
	{
		if ( !_guide.IsValid() )
			CreateGuide();

		var arrivalRenderer = _upright.GetComponent<SpriteRenderer>( true );
		float pulse = 0.5f + 0.5f * MathF.Sin( Time.Now * 4f );
		_floor.Sprite = _floorReticle ??= CreateSprite( Artwork.Floor );
		_floor.Size = new Vector2( 42f + 3f * pulse, 42f + 3f * pulse );
		arrivalRenderer.Sprite = _arrivalGlow ??= CreateSprite( Artwork.Arrival );
		arrivalRenderer.Size = new Vector2( 20f + 3f * pulse, 20f + 3f * pulse );
		arrivalRenderer.Color = Color.White.WithAlpha( 0.86f + 0.14f * pulse );

		_floor.Enabled = hasFloor;
		_object.WorldPosition = hasFloor ? point + normal * 1.5f : arrival;
		_object.WorldRotation = hasFloor ? Rotation.LookAt( normal, Vector3.Forward ) : Rotation.Identity;
		if ( hasFloor )
			_object.WorldRotation = Rotation.FromAxis( normal, (Time.Now * 25f) % 360f ) * _object.WorldRotation;
		_upright.WorldPosition = arrival;
		var floorDot = _object.WorldPosition;
		float height = arrival.z - floorDot.z;
		_guide.Enabled = hasFloor && height > 0.5f;
		if ( _guide.Enabled )
		{
			_guide.Sprite = _taperedGuide ??= CreateSprite( Artwork.Guide );
			_guide.WorldPosition = (floorDot + arrival) * 0.5f;
			_guide.WorldRotation = Rotation.Identity;
			_guide.Size = new Vector2( 5f, height );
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

	private static Sprite CreateSprite( Artwork artwork )
	{
		const int size = 128;
		var pixels = new Color32[size * size];
		for ( int y = 0; y < size; y++ )
		{
			for ( int x = 0; x < size; x++ )
			{
				var offset = new Vector2( 2f * (x + 0.5f) / size - 1f, 2f * (y + 0.5f) / size - 1f );
				float alpha = GetAlpha( artwork, offset );
				pixels[y * size + x] = new Color32( 255, 255, 255, (byte)(255 * Math.Clamp( alpha, 0, 1 )) );
			}
		}

		var texture = Texture.Create( size, size, ImageFormat.RGBA8888 ).WithDynamicUsage().Finish();
		texture.Update( pixels, 0, 0, size, size );
		return Sprite.FromTexture( texture );
	}

	private static float GetAlpha( Artwork artwork, Vector2 offset )
	{
		float radius = offset.Length;
		if ( artwork == Artwork.Floor )
		{
			float angle = MathF.Atan2( offset.y, offset.x );
			float segments = SoftEdge( (MathF.Cos( angle * 4f ) + 0.55f) * 2f );
			float ring = SoftEdge( 1f - MathF.Abs( radius - 0.72f ) / 0.09f );
			return 0.8f * SoftEdge( 1f - radius / 0.38f ) + 0.22f * SoftEdge( 1f - radius )
				+ ring * (0.2f + 0.46f * segments);
		}
		if ( artwork == Artwork.Arrival )
		{
			float diamond = MathF.Abs( offset.x ) + MathF.Abs( offset.y );
			return 0.93f * SoftEdge( 1f - diamond / 0.46f ) + 0.55f * SoftEdge( 1f - radius );
		}

		float upward = (1f - offset.y) * 0.5f;
		float width = 0.38f + 0.62f * upward;
		return SoftEdge( 1f - MathF.Abs( offset.x ) / width ) * (0.24f + 0.76f * upward);
	}

	private static float SoftEdge( float value )
	{
		value = Math.Clamp( value, 0, 1 );
		return value * value * (3f - 2f * value);
	}
}
