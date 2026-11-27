using System;
using Sandbox;

namespace LiminalTeleport;

[Title( "Blink" ), Category( "Liminal Teleport" )]
public sealed class BlinkWeapon : TeleportWeapon
{
	private const string RightHandIk = "hand_right";
	private const float FlickSeconds = 0.1f;
	private BlinkMarker _marker;
	private SkinnedModelRenderer _posedBody;
	private TimeSince _timeSinceFlash = 1f;

	protected override string TeleportId => "blink";
	protected override float MaxDistance => BlinkSettings.Distance;
	protected override float CooldownSeconds => BlinkSettings.Cooldown;

	protected override void CreateViewModel()
	{
		if ( Application.IsDedicatedServer || Owner is not { IsLocalPlayer: true } || ViewModel.IsValid() )
			return;

		// Local clients can use the stock arms even when the host is running an unpublished addon.
		var arms = new GameObject( GameObject, false, "Blink viewmodel" );
		arms.NetworkMode = NetworkMode.Never;
		arms.Flags |= GameObjectFlags.NotSaved;
		arms.Tags.Add( "firstperson" );

		var renderer = arms.AddComponent<SkinnedModelRenderer>();
		renderer.Model = Model.Load( "weapons/shared/first_person/v_first_person_arms_human.vmdl" );
		renderer.BodyGroups = 21;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		renderer.RenderOptions.Game = false;
		renderer.RenderOptions.Overlay = true;
		renderer.UseAnimGraph = false;

		var hands = arms.AddComponent<BlinkViewModel>();
		hands.Renderer = renderer;
		hands.MovementBob = true;

		ViewModel = arms;
		arms.Enabled = true;
	}

	protected override SceneTraceResult FindGround( Player player, SceneTrace trace, float range )
	{
		var eye = player.EyeTransform;
		return trace.Ray( eye.Position, eye.Position + eye.Forward * range ).Run();
	}

	protected override bool TryFindAlternateLanding( Player player, SceneTrace trace, float range, SceneTraceResult face, out Landing landing )
	{
		landing = default;
		var eye = player.EyeTransform;
		var origin = player.Controller.WorldPosition;
		var hullCenter = Vector3.Up * (player.Controller.CurrentHeight * 0.5f);
		var body = player.Controller.BodyBox( 1, 1 );

		if ( !face.StartedSolid && eye.Forward.z >= -0.08f
			&& TryFindAimedLedge( player, trace, range, body, face, out landing ) )
			return true;

		// If the aim ray ends in open air, the player can arrive at the range limit and fall.
		if ( !face.Hit && !face.StartedSolid )
		{
			var airFeet = origin + eye.Forward * range;
			var eyeEnd = eye.Position + eye.Forward * range;
			var below = trace.Ray( eyeEnd, eyeEnd + Vector3.Down * 2048f ).Run();
			if ( TryFindAirLanding( player, trace, range, body, hullCenter, airFeet, below, out landing ) )
				return true;

			// The eye ray can clear the floor while the player's feet would be
			// underground. Resolve that gap using the floor below the aim endpoint.
			if ( eye.Forward.z < 0 && below.Hit && below.Normal.z >= 0.7071f
				&& below.HitPosition.z >= airFeet.z - 0.5f )
				return TryFindRangeFloor( player, trace, range, below.HitPosition, out landing );

			return false;
		}

		if ( face.Hit && !face.StartedSolid && face.Normal.z >= 0.7071f
			&& face.HitPosition.Distance( origin ) >= range - 1f )
			return TryFindRangeFloor( player, trace, range, face.HitPosition, out landing );

		if ( !face.Hit || face.StartedSolid || MathF.Abs( face.Normal.z ) > 0.25f )
			return false;

		var outward = face.Normal.WithZ( 0 ).Normal;
		float inset = (MathF.Abs( outward.x ) * body.Size.x + MathF.Abs( outward.y ) * body.Size.y) * 0.5f + 4f;
		var exterior = face.HitPosition + outward * (inset + 2f);

		var feet = exterior - hullCenter;
		var floor = trace.Ray( exterior, exterior + Vector3.Down * 2048f ).Run();
		return TryFindAirLanding( player, trace, range, body, hullCenter, feet, floor, out landing );
	}

	private bool TryFindAimedLedge( Player player, SceneTrace trace, float range, BBox body, SceneTraceResult face, out Landing landing )
	{
		if ( TryFindLedgeAtFace( player, trace, range, body, face, out landing ) )
			return true;

		var eye = player.EyeTransform;
		var forward = eye.Forward;
		var lower = -eye.Rotation.Up * 0.035f;
		var side = eye.Rotation.Right * 0.025f;
		// Probe just below and beside the crosshair for a lip the center ray skimmed.
		Span<Vector3> offsets = stackalloc Vector3[] { lower, side, -side, lower + side, lower - side };
		float furthest = face.Hit ? MathF.Min( range, face.Distance + 24f ) : range;

		foreach ( var offset in offsets )
		{
			var direction = (forward + offset).Normal;
			var hint = trace.Ray( eye.Position, eye.Position + direction * furthest ).Run();
			if ( !hint.Hit || hint.StartedSolid || hint.HitPosition.z < player.Controller.WorldPosition.z + 16f )
				continue;

			if ( TryValidateLanding( player, trace, range, hint, null, out landing )
				|| TryFindLedgeAtFace( player, trace, range, body, hint, out landing ) )
				return true;
		}

		return false;
	}

	private bool TryFindLedgeAtFace( Player player, SceneTrace trace, float range, BBox body, SceneTraceResult face, out Landing landing )
	{
		landing = default;
		if ( !face.Hit || face.StartedSolid || MathF.Abs( face.Normal.z ) > 0.25f
			|| face.HitPosition.z < player.Controller.WorldPosition.z + 8f )
			return false;

		var outward = face.Normal.WithZ( 0 ).Normal;
		float inset = (MathF.Abs( outward.x ) * body.Size.x + MathF.Abs( outward.y ) * body.Size.y) * 0.5f + 4f;
		var exterior = face.HitPosition + outward * (inset + 2f);
		return TryFindLedge( player, trace, range, body, exterior, outward * (2f * inset + 2f), out landing );
	}

	private bool TryFindRangeFloor( Player player, SceneTrace trace, float range, Vector3 floorPoint, out Landing landing )
	{
		var origin = player.Controller.WorldPosition;
		var towardFloor = floorPoint - origin;
		var atLimit = origin + towardFloor.Normal * MathF.Min( towardFloor.Length, range - 0.25f );
		var floor = trace.Ray( atLimit + Vector3.Up * 8f, atLimit + Vector3.Down * 8f ).Run();
		return TryValidateLanding( player, trace, range, floor, null, out landing );
	}

	private static bool TryFindAirLanding( Player player, SceneTrace trace, float range, BBox body, Vector3 hullCenter, Vector3 feet,
		SceneTraceResult floor, out Landing landing )
	{
		landing = default;
		if ( (feet - player.Controller.WorldPosition).Length > range + 0.001f )
			return false;
		var sight = trace.Ray( player.EyeTransform.Position, feet + hullCenter ).Run();
		var clearance = trace.Box( body, feet, feet + Vector3.Up * 0.125f ).Run();
		if ( sight.Hit || sight.StartedSolid || clearance.Hit || clearance.StartedSolid )
			return false;

		landing = new( floor.HitPosition, floor.Normal, feet, floor.Hit && !floor.StartedSolid && floor.Normal.z >= 0.7071f );
		return true;
	}

	private bool TryFindLedge( Player player, SceneTrace trace, float range, BBox body, Vector3 exterior, Vector3 acrossLip, out Landing landing )
	{
		for ( float rise = 4f; rise <= 100f; rise += 4f )
		{
			var entry = exterior + Vector3.Up * rise;
			var inside = entry - acrossLip;
			var crossing = trace.Box( body, entry, inside ).Run();
			if ( crossing.Hit || crossing.StartedSolid )
				continue;

			var top = trace.Ray( inside + Vector3.Up * 0.5f, inside + Vector3.Down * 8f ).Run();
			if ( !TryValidateLanding( player, trace, range, top, entry, out landing ) )
				continue;

			// The body must fit as it settles from the lip onto the roof as well.
			var settle = trace.Box( body, inside, landing.Feet ).Run();
			if ( !settle.Hit && !settle.StartedSolid )
				return true;
		}

		landing = default;
		return false;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Application.IsDedicatedServer )
			return;

		var player = Owner;
		if ( !IsEquippedBy( player ) )
		{
			ClearPresentation();
			return;
		}

		var cooldown = GetCooldown( player );
		float remaining = cooldown?.Remaining ?? 0;
		float flip = GetFlip( cooldown?.Duration ?? 0, remaining );
		PosePlayerHand( player, flip );
		ViewModel?.GetComponent<BlinkViewModel>()?.Pose( flip );

		if ( player.IsLocalPlayer && remaining <= 0 && !SpawnMenuHost.IsOpen && TryFindLanding( player, out var landing ) )
		{
			_marker ??= new BlinkMarker( Scene );
			_marker.Show( landing.Point, landing.Normal, landing.HasFloor,
				landing.Feet + Vector3.Up * (player.Controller.CurrentHeight * 0.5f) );
		}
		else
		{
			_marker?.Hide();
		}
	}

	protected override void OnTeleported() => _timeSinceFlash = 0;

	protected override void OnTeleportAccepted( Vector3 departure, Vector3 destination ) => PlayTeleportSounds( departure, destination );

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable )]
	private static void PlayTeleportSounds( Vector3 departure, Vector3 destination )
	{
		if ( Application.IsDedicatedServer )
			return;

		const string sound = "weapons/blink/blink_teleport.sound";
		Sound.Play( sound, departure );
		Sound.Play( sound, destination );
	}

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		base.DrawHud( painter, crosshair );
		float fade = 1f - Math.Clamp( (float)_timeSinceFlash / 0.18f, 0, 1 );
		if ( fade > 0 )
			painter.Texture( Texture.White, painter.Bounds, Color.White.WithAlpha( 0.36f * fade * fade ) );
	}

	private static float GetFlip( float duration, float remaining )
	{
		if ( remaining <= 0 )
			return 0;

		float elapsed = MathF.Max( 0, duration - remaining );
		float phase = elapsed < FlickSeconds
			? elapsed / FlickSeconds
			: remaining / MathF.Max( 0.01f, duration - FlickSeconds );
		phase = Math.Clamp( phase, 0, 1 );
		return phase * phase * (3 - 2 * phase);
	}

	private void PosePlayerHand( Player player, float flip )
	{
		var body = player.Body?.GetComponent<SkinnedModelRenderer>();
		if ( _posedBody != body )
			ClearBodyPose();
		if ( !body.IsValid() || !BlinkViewModel.TryFindPalmRotation( body.Model, out var palmToHand ) )
			return;

		var facing = Rotation.FromYaw( body.WorldRotation.Yaw() );
		var forward = facing * new Vector3( 0.94f, -0.20f, 0.12f ).Normal;
		var palm = Rotation.FromAxis( forward, -180 * flip ) * Vector3.Up;
		var handRotation = Rotation.LookAt( forward, palm ) * palmToHand;
		var offset = new Vector3( 16f + 4f * flip, -13f, player.Controller.CurrentHeight * 0.68f - 3f * flip );
		var handPosition = player.Controller.WorldPosition + facing * offset;
		var target = body.WorldTransform.ToLocal( new Transform( handPosition, handRotation ) );

		// The Human animation graph uses this same model-space target for vehicle hands.
		body.Animation.Parameters.TrySet( $"ik.{RightHandIk}", target );
		body.Animation.Parameters.TrySet( $"ik.{RightHandIk}.enabled", true );
		_posedBody = body;
	}

	private void ClearBodyPose()
	{
		if ( _posedBody.IsValid() )
			_posedBody.Animation.Parameters.TrySet( $"ik.{RightHandIk}.enabled", false );
		_posedBody = null;
	}

	private void ClearPresentation()
	{
		ClearBodyPose();
		_marker?.Hide();
	}

	protected override void OnDisabled()
	{
		ClearPresentation();
		base.OnDisabled();
	}

	protected override void OnDestroy()
	{
		ClearBodyPose();
		_marker?.Destroy();
		base.OnDestroy();
	}
}
